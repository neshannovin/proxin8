namespace FlowProxy.Core.Models;

/// <summary>
/// Deterministic, geographically coherent browser identity profile for a proxy.
/// </summary>
public sealed class Profile
{
    /// <summary>Stable profile identifier.</summary>
    public string ProfileId { get; set; } = string.Empty;

    /// <summary>Unique persistent directory under %LOCALAPPDATA%\FlowProxy\profiles.</summary>
    public string DirectoryPath { get; set; } = string.Empty;

    /// <summary>Deterministic 32-bit seed derived from SHA256(proxyId + salt).</summary>
    public int Seed { get; set; }

    /// <summary>User-Agent string pinned to the bundled Chromium build.</summary>
    public string UserAgent { get; set; } = string.Empty;

    /// <summary>Consistent Sec-CH-UA header value.</summary>
    public string SecChUa { get; set; } = string.Empty;

    /// <summary>Platform string (e.g. Win32).</summary>
    public string Platform { get; set; } = "Win32";

    /// <summary>Sec-CH-UA-Platform value (e.g. "Windows").</summary>
    public string SecChUaPlatform { get; set; } = "\"Windows\"";

    /// <summary>IANA timezone matching proxy geo.</summary>
    public string Timezone { get; set; } = "America/New_York";

    /// <summary>Primary locale (e.g. en-US).</summary>
    public string Locale { get; set; } = "en-US";

    /// <summary>Accept-Language HTTP header.</summary>
    public string AcceptLanguage { get; set; } = "en-US,en;q=0.9";

    /// <summary>Navigator.languages list.</summary>
    public string[] Languages { get; set; } = ["en-US", "en"];

    /// <summary>Viewport width in CSS pixels.</summary>
    public int ViewportWidth { get; set; } = 1920;

    /// <summary>Viewport height in CSS pixels.</summary>
    public int ViewportHeight { get; set; } = 1080;

    /// <summary>Screen width.</summary>
    public int ScreenWidth { get; set; } = 1920;

    /// <summary>Screen height.</summary>
    public int ScreenHeight { get; set; } = 1080;

    /// <summary>Device pixel ratio (1 or 2).</summary>
    public double DevicePixelRatio { get; set; } = 1;

    /// <summary>Navigator hardwareConcurrency.</summary>
    public int HardwareConcurrency { get; set; } = 8;

    /// <summary>Navigator deviceMemory in GB.</summary>
    public int DeviceMemory { get; set; } = 8;

    /// <summary>Navigator maxTouchPoints.</summary>
    public int MaxTouchPoints { get; set; }

    /// <summary>WebGL unmasked vendor string.</summary>
    public string WebGlVendor { get; set; } = string.Empty;

    /// <summary>WebGL unmasked renderer string.</summary>
    public string WebGlRenderer { get; set; } = string.Empty;

    /// <summary>Seeded noise factor for canvas, audio, and font metrics.</summary>
    public double CanvasNoiseSeed { get; set; }

    /// <summary>Seeded audio context noise offset.</summary>
    public double AudioNoiseSeed { get; set; }

    /// <summary>Seeded font metric noise offset.</summary>
    public double FontNoiseSeed { get; set; }

    /// <summary>Platform font list exposed consistently.</summary>
    public string[] Fonts { get; set; } = Array.Empty<string>();

    /// <summary>Spoofed WebRTC local IP address coherent with geo region.</summary>
    public string WebRtcLocalIp { get; set; } = "192.168.1.42";
}

/// <summary>
/// Represents a batch execution session of a flow.
/// </summary>
public sealed class RunSession
{
    /// <summary>Unique run batch identifier.</summary>
    public long Id { get; set; }

    /// <summary>Flow template name.</summary>
    public string FlowName { get; set; } = string.Empty;

    /// <summary>Engine kind used for this batch.</summary>
    public EngineKind Engine { get; set; } = EngineKind.B;

    /// <summary>Requested number of proxy runs.</summary>
    public int RequestedCount { get; set; }

    /// <summary>UTC start timestamp.</summary>
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>UTC completion timestamp.</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>Overall session status.</summary>
    public RunStatus Status { get; set; } = RunStatus.Running;
}

/// <summary>
/// Per-proxy run result row for reporting and export.
/// </summary>
public sealed class RunResult
{
    /// <summary>Database primary key.</summary>
    public long Id { get; set; }

    /// <summary>Parent run batch identifier.</summary>
    public long RunId { get; set; }

    /// <summary>Proxy identifier.</summary>
    public long ProxyId { get; set; }

    /// <summary>Proxy URI.</summary>
    public string ProxyUri { get; set; } = string.Empty;

    /// <summary>Proxy country code.</summary>
    public string Country { get; set; } = string.Empty;

    /// <summary>Proxy ASN type.</summary>
    public AsnType AsnType { get; set; }

    /// <summary>Proxy latency in milliseconds.</summary>
    public int LatencyMs { get; set; }

    /// <summary>Engine used.</summary>
    public EngineKind Engine { get; set; }

    /// <summary>Highest stage index reached (1-based).</summary>
    public int StageReached { get; set; }

    /// <summary>Final run status.</summary>
    public RunStatus Status { get; set; }

    /// <summary>Classified error, if failed.</summary>
    public ErrorClass ErrorClass { get; set; } = ErrorClass.None;

    /// <summary>Optional error detail message.</summary>
    public string? ErrorMessage { get; set; }

    /// <summary>Total run duration in milliseconds.</summary>
    public long DurationMs { get; set; }

    /// <summary>Semicolon-separated screenshot file paths.</summary>
    public string Screenshots { get; set; } = string.Empty;

    /// <summary>UTC timestamp of completion.</summary>
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
}
