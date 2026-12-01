using FlowProxy.Core.Config;
using FlowProxy.Core.Models;
using FlowProxy.Core.Pool;
using FluentAssertions;
using Xunit;

namespace FlowProxy.Tests;

/// <summary>Unit tests for Scorer math and Lifecycle burn/cooldown rules.</summary>
public sealed class ScorerAndLifecycleTests
{
    [Fact]
    public void Score_EliteMobileLowLatencyPerfectHistory_ComputesExpectedScore()
    {
        var report = new ValidationReport
        {
            Passed = true,
            Anonymity = AnonymityLevel.Elite,
            LatencyMs = 150,
            Geo = new GeoInfo { AsnType = AsnType.Mobile },
            SuccessRate = 1.0,
            BanRate = 0.0
        };

        // 40 + 15 (elite) + 12 (mobile) + 10 (<300ms) + 20 (successRate=1) = 97
        Scorer.Score(report).Should().Be(97);
    }

    [Fact]
    public void Score_HighLatencyAndBans_ClampsAtZero()
    {
        var report = new ValidationReport
        {
            Passed = true,
            Anonymity = AnonymityLevel.Anonymous,
            LatencyMs = 2500,
            Geo = new GeoInfo { AsnType = AsnType.Datacenter },
            SuccessRate = 0.0,
            BanRate = 1.0
        };

        // 40 - 25 (>=1500ms) - 25 (banRate=1) = -10 -> clamped to 0
        Scorer.Score(report).Should().Be(0);
    }

    [Fact]
    public void Lifecycle_TwoBlockEventsWithinFiveRuns_BurnsProxy()
    {
        var settings = new AppSettings { ReadyScoreThreshold = 40 };
        var lifecycle = new Lifecycle(settings);
        var proxy = new ProxyEntry
        {
            Scheme = ProxyScheme.Http,
            Host = "198.51.100.1",
            Port = 8080,
            Anonymity = AnonymityLevel.Elite,
            AsnType = AsnType.Isp,
            LatencyMs = 200,
            State = ProxyState.Ready
        };

        lifecycle.RecordOutcome(proxy, RunStatus.Failed, ErrorClass.BlockPage);
        proxy.State.Should().NotBe(ProxyState.Burned);

        lifecycle.RecordOutcome(proxy, RunStatus.Succeeded, ErrorClass.None);
        proxy.State.Should().NotBe(ProxyState.Burned);

        lifecycle.RecordOutcome(proxy, RunStatus.Failed, ErrorClass.Challenge);
        proxy.State.Should().Be(ProxyState.Burned);
    }
}
