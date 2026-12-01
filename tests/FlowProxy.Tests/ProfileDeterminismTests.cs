using FlowProxy.Core.Config;
using FlowProxy.Core.Identity;
using FlowProxy.Core.Models;
using FluentAssertions;
using Xunit;

namespace FlowProxy.Tests;

/// <summary>Unit tests for deterministic ProfileFactory seeding, geo coherence, and AppSettings persistence.</summary>
public sealed class ProfileDeterminismTests
{
    [Fact]
    public void Create_SameProxyAndSalt_ProducesIdenticalProfile()
    {
        var factory = new ProfileFactory(new AppSettings { ProfileSalt = "test-salt" });
        var proxy = new ProxyEntry { Id = 42, Scheme = ProxyScheme.Http, Host = "198.51.100.5", Port = 8080 };
        var geo = new GeoInfo { CountryCode = "DE", Timezone = "Europe/Berlin" };

        Profile p1 = factory.Create(proxy, geo);
        Profile p2 = factory.Create(proxy, geo);

        p1.Seed.Should().Be(p2.Seed);
        p1.UserAgent.Should().Be(p2.UserAgent);
        p1.WebGlRenderer.Should().Be(p2.WebGlRenderer);
        p1.Locale.Should().Be("de-DE");
        p1.Timezone.Should().Be("Europe/Berlin");
        p1.WebRtcLocalIp.Should().StartWith("192.168.178.");
    }

    [Fact]
    public void AppSettings_LoadAndSave_DoesNotThrowOnDefaultGeometry()
    {
        AppSettings loaded = AppSettings.Load();
        loaded.Should().NotBeNull();
        loaded.Save();
    }
}
