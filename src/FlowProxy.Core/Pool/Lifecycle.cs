using FlowProxy.Core.Config;
using FlowProxy.Core.Models;

namespace FlowProxy.Core.Pool;

/// <summary>
/// Manages proxy lifecycle transitions, cooldowns, revalidation scheduling, and burn rules.
/// </summary>
public sealed class Lifecycle
{
    private readonly AppSettings _settings;

    /// <summary>Initializes a new <see cref="Lifecycle"/>.</summary>
    public Lifecycle(AppSettings settings)
    {
        _settings = settings;
    }

    /// <summary>Applies a validation report to a proxy and updates its score and state.</summary>
    public void ApplyValidation(ProxyEntry proxy, ValidationReport report)
    {
        proxy.LastCheckedAt = DateTimeOffset.UtcNow;
        if (!report.Passed)
        {
            proxy.Score = 0;
            if (proxy.State != ProxyState.Burned)
            {
                proxy.State = ProxyState.Dead;
            }
            return;
        }

        proxy.Anonymity = report.Anonymity;
        proxy.Country = report.Geo.CountryCode;
        proxy.City = report.Geo.City;
        proxy.Timezone = report.Geo.Timezone;
        proxy.Asn = report.Geo.Asn;
        proxy.AsnType = report.Geo.AsnType;
        proxy.LatencyMs = report.LatencyMs;

        report.SuccessRate = proxy.SuccessRate;
        report.BanRate = proxy.BanRate;
        proxy.Score = Scorer.Score(report);

        if (proxy.State == ProxyState.Burned)
        {
            return;
        }

        proxy.State = proxy.Score >= _settings.ReadyScoreThreshold
            ? ProxyState.Ready
            : ProxyState.Dead;
    }

    /// <summary>Places a proxy into cooldown for the configured duration upon leasing.</summary>
    public void MarkLeased(ProxyEntry proxy)
    {
        proxy.State = ProxyState.Cooling;
        proxy.CooldownUntil = DateTimeOffset.UtcNow.AddSeconds(_settings.ProxyCooldownSeconds);
    }

    /// <summary>Records a run outcome and burns the proxy if 2 block events occur within 5 runs.</summary>
    public void RecordOutcome(ProxyEntry proxy, RunStatus status, ErrorClass errorClass)
    {
        char marker;
        if (status == RunStatus.Succeeded)
        {
            proxy.SuccessCount++;
            marker = 'S';
        }
        else if (errorClass is ErrorClass.BlockPage or ErrorClass.Challenge)
        {
            proxy.BanCount++;
            marker = 'B';
        }
        else
        {
            proxy.FailCount++;
            marker = 'F';
        }

        string updated = proxy.RecentOutcomes + marker;
        if (updated.Length > 5)
        {
            updated = updated[^5..];
        }
        proxy.RecentOutcomes = updated;

        int recentBlocks = updated.Count(c => c == 'B');
        if (recentBlocks >= 2)
        {
            proxy.State = ProxyState.Burned;
            return;
        }

        // Recalculate score with updated success/ban rates
        var report = new ValidationReport
        {
            Passed = true,
            Anonymity = proxy.Anonymity,
            LatencyMs = proxy.LatencyMs,
            Geo = new GeoInfo
            {
                CountryCode = proxy.Country,
                City = proxy.City,
                Timezone = proxy.Timezone,
                Asn = proxy.Asn,
                AsnType = proxy.AsnType
            },
            SuccessRate = proxy.SuccessRate,
            BanRate = proxy.BanRate
        };
        proxy.Score = Scorer.Score(report);

        if (proxy.CooldownUntil.HasValue && proxy.CooldownUntil.Value > DateTimeOffset.UtcNow)
        {
            proxy.State = ProxyState.Cooling;
        }
        else
        {
            proxy.State = proxy.Score >= _settings.ReadyScoreThreshold ? ProxyState.Ready : ProxyState.Dead;
        }
    }

    /// <summary>Releases proxies whose cooldown has expired back to Ready if they meet the score threshold.</summary>
    public bool TryReleaseCooldown(ProxyEntry proxy)
    {
        if (proxy.State == ProxyState.Cooling &&
            (!proxy.CooldownUntil.HasValue || proxy.CooldownUntil.Value <= DateTimeOffset.UtcNow))
        {
            proxy.State = proxy.Score >= _settings.ReadyScoreThreshold ? ProxyState.Ready : ProxyState.Dead;
            proxy.CooldownUntil = null;
            return true;
        }
        return false;
    }

    /// <summary>Returns true if the proxy is due for periodic revalidation.</summary>
    public bool NeedsRevalidation(ProxyEntry proxy)
    {
        if (proxy.State is ProxyState.Burned or ProxyState.Testing)
        {
            return false;
        }

        if (!proxy.LastCheckedAt.HasValue)
        {
            return true;
        }

        return DateTimeOffset.UtcNow - proxy.LastCheckedAt.Value >= TimeSpan.FromMinutes(_settings.RevalidateIntervalMinutes);
    }
}
