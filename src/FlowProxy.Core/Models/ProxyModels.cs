namespace FlowProxy.Core.Models;

/// <summary>
/// Represents a configured proxy source endpoint or local file.
/// </summary>
public sealed class Source
{
    /// <summary>Database primary key.</summary>
    public long Id { get; set; }

    /// <summary>Display name of the source.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>HTTP/HTTPS URL or local file path.</summary>
    public string UrlOrPath { get; set; } = string.Empty;

    /// <summary>Default scheme if lines omit a scheme.</summary>
    public ProxyScheme DefaultScheme { get; set; } = ProxyScheme.Http;

    /// <summary>Fetch interval in minutes.</summary>
    public int IntervalMinutes { get; set; } = 30;

    /// <summary>Whether automatic fetching is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>UTC timestamp of the last fetch attempt.</summary>
    public DateTimeOffset? LastFetchAt { get; set; }

    /// <summary>Consecutive error count.</summary>
    public int ErrorCount { get; set; }

    /// <summary>Whether the source is currently marked stale after repeated failures.</summary>
    public bool IsStale { get; set; }

    /// <summary>Number of proxies ingested in the last fetch.</summary>
    public int LastIngestedCount { get; set; }
}

/// <summary>
/// Normalized raw proxy parsed from a source before validation.
/// </summary>
/// <param name="Scheme">Normalized protocol scheme.</param>
/// <param name="Host">Hostname or IP address.</param>
/// <param name="Port">Port number (1-65535).</param>
/// <param name="SourceId">Originating source identifier, if any.</param>
public sealed record RawProxy(
    ProxyScheme Scheme,
    string Host,
    int Port,
    long? SourceId = null)
{
    /// <summary>Normalized URI representation (scheme://host:port).</summary>
    public string Uri => $"{Scheme.ToString().ToLowerInvariant()}://{Host}:{Port}";
}

/// <summary>
/// Summary of a source fetch operation including rejection reasons.
/// </summary>
public sealed class FetchSummary
{
    /// <summary>Total lines or items inspected.</summary>
    public int TotalInspected { get; set; }

    /// <summary>Unique valid proxies accepted.</summary>
    public IReadOnlyList<RawProxy> Accepted { get; init; } = Array.Empty<RawProxy>();

    /// <summary>Counts of rejected entries grouped by reason.</summary>
    public Dictionary<string, int> RejectedReasons { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Records a rejection reason.</summary>
    public void AddRejection(string reason)
    {
        RejectedReasons.TryGetValue(reason, out int count);
        RejectedReasons[reason] = count + 1;
    }
}

/// <summary>
/// GeoIP metadata resolved for a proxy exit IP.
/// </summary>
public sealed class GeoInfo
{
    /// <summary>Two-letter ISO country code.</summary>
    public string CountryCode { get; set; } = "US";

    /// <summary>City name.</summary>
    public string City { get; set; } = string.Empty;

    /// <summary>IANA timezone identifier.</summary>
    public string Timezone { get; set; } = "America/New_York";

    /// <summary>Autonomous System Number or organization.</summary>
    public string Asn { get; set; } = string.Empty;

    /// <summary>Classified ASN network type.</summary>
    public AsnType AsnType { get; set; } = AsnType.Unknown;

    /// <summary>Resolved public exit IP address.</summary>
    public string? ExitIp { get; set; }
}

/// <summary>
/// Full persisted proxy entity with validation metrics, score, and lifecycle state.
/// </summary>
public sealed class ProxyEntry
{
    /// <summary>Database primary key.</summary>
    public long Id { get; set; }

    /// <summary>Protocol scheme.</summary>
    public ProxyScheme Scheme { get; set; }

    /// <summary>Host or IP address.</summary>
    public string Host { get; set; } = string.Empty;

    /// <summary>Port number.</summary>
    public int Port { get; set; }

    /// <summary>ISO country code.</summary>
    public string Country { get; set; } = "US";

    /// <summary>City name.</summary>
    public string City { get; set; } = string.Empty;

    /// <summary>IANA timezone.</summary>
    public string Timezone { get; set; } = "America/New_York";

    /// <summary>ASN string.</summary>
    public string Asn { get; set; } = string.Empty;

    /// <summary>ASN classification.</summary>
    public AsnType AsnType { get; set; } = AsnType.Unknown;

    /// <summary>Median latency in milliseconds.</summary>
    public int LatencyMs { get; set; }

    /// <summary>Detected anonymity level.</summary>
    public AnonymityLevel Anonymity { get; set; } = AnonymityLevel.Unknown;

    /// <summary>Computed quality score (0..100).</summary>
    public int Score { get; set; }

    /// <summary>Current lifecycle state.</summary>
    public ProxyState State { get; set; } = ProxyState.New;

    /// <summary>Total successful runs.</summary>
    public int SuccessCount { get; set; }

    /// <summary>Total failed runs.</summary>
    public int FailCount { get; set; }

    /// <summary>Total block/challenge ban events.</summary>
    public int BanCount { get; set; }

    /// <summary>UTC timestamp of last validation.</summary>
    public DateTimeOffset? LastCheckedAt { get; set; }

    /// <summary>UTC timestamp until which the proxy is cooling down.</summary>
    public DateTimeOffset? CooldownUntil { get; set; }

    /// <summary>Recent outcome history ('S' = success, 'B' = block, 'F' = fail) for burn window.</summary>
    public string RecentOutcomes { get; set; } = string.Empty;

    /// <summary>Normalized proxy URI.</summary>
    public string Uri => $"{Scheme.ToString().ToLowerInvariant()}://{Host}:{Port}";

    /// <summary>Computes success rate over recorded runs.</summary>
    public double SuccessRate
    {
        get
        {
            int total = SuccessCount + FailCount + BanCount;
            return total == 0 ? 0.5 : (double)SuccessCount / total;
        }
    }

    /// <summary>Computes ban rate over recorded runs.</summary>
    public double BanRate
    {
        get
        {
            int total = SuccessCount + FailCount + BanCount;
            return total == 0 ? 0.0 : (double)BanCount / total;
        }
    }
}

/// <summary>
/// Result of running the 6-gate validation pipeline on a proxy.
/// </summary>
public sealed class ValidationReport
{
    /// <summary>Whether all gates passed.</summary>
    public bool Passed { get; set; }

    /// <summary>Gate at which validation failed, if any.</summary>
    public string? FailedGate { get; set; }

    /// <summary>Human-readable failure reason.</summary>
    public string? FailureReason { get; set; }

    /// <summary>Whether TCP connect succeeded.</summary>
    public bool TcpOk { get; set; }

    /// <summary>Whether HTTP echo majority succeeded.</summary>
    public bool HttpEchoOk { get; set; }

    /// <summary>Whether HTTPS CONNECT tunneling succeeded.</summary>
    public bool ConnectSslOk { get; set; }

    /// <summary>Detected anonymity level.</summary>
    public AnonymityLevel Anonymity { get; set; } = AnonymityLevel.Unknown;

    /// <summary>Resolved GeoIP information.</summary>
    public GeoInfo Geo { get; set; } = new();

    /// <summary>Median latency across probes in milliseconds.</summary>
    public int LatencyMs { get; set; }

    /// <summary>Historical success rate (0..1) carried into scoring.</summary>
    public double SuccessRate { get; set; } = 0.5;

    /// <summary>Historical ban rate (0..1) carried into scoring.</summary>
    public double BanRate { get; set; }
}
