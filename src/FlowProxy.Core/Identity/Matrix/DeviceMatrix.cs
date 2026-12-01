namespace FlowProxy.Core.Identity.Matrix;

/// <summary>
/// Realistic hardware, screen resolution, GPU, and User-Agent distribution tables.
/// </summary>
public static class DeviceMatrix
{
    /// <summary>Pinned Chromium version matching Microsoft.Playwright 1.48.0 (Chromium 130).</summary>
    public const string ChromiumMajor = "130";
    /// <summary>Pinned full Chromium build version.</summary>
    public const string ChromiumFullVersion = "130.0.6723.31";

    /// <summary>Screen and viewport resolution entry with relative weight.</summary>
    public sealed record ResolutionEntry(int Width, int Height, double Dpr, int Weight);

    /// <summary>WebGL vendor and renderer pair.</summary>
    public sealed record GpuEntry(string Vendor, string Renderer);

    /// <summary>Top-20 desktop resolution distribution.</summary>
    public static readonly ResolutionEntry[] Top20Resolutions =
    [
        new(1920, 1080, 1, 28),
        new(1366, 768, 1, 14),
        new(1536, 864, 1, 10),
        new(1440, 900, 1, 7),
        new(1280, 720, 1, 6),
        new(1600, 900, 1, 5),
        new(2560, 1440, 1, 6),
        new(1280, 800, 1, 3),
        new(1680, 1050, 1, 3),
        new(1280, 1024, 1, 3),
        new(1920, 1200, 1, 2),
        new(2560, 1080, 1, 2),
        new(3840, 2160, 2, 3),
        new(1360, 768, 1, 2),
        new(1024, 768, 1, 1),
        new(2560, 1600, 2, 1),
        new(3440, 1440, 1, 1),
        new(1440, 1080, 1, 1),
        new(1792, 1120, 2, 1),
        new(2048, 1152, 1, 1)
    ];

    /// <summary>Realistic Windows desktop GPU vendor/renderer pairs.</summary>
    public static readonly GpuEntry[] WindowsGpus =
    [
        new("Google Inc. (NVIDIA)", "ANGLE (NVIDIA, NVIDIA GeForce RTX 3060 (0x00002504) Direct3D11 vs_5_0 ps_5_0, D3D11)"),
        new("Google Inc. (NVIDIA)", "ANGLE (NVIDIA, NVIDIA GeForce GTX 1660 SUPER (0x000021C4) Direct3D11 vs_5_0 ps_5_0, D3D11)"),
        new("Google Inc. (NVIDIA)", "ANGLE (NVIDIA, NVIDIA GeForce RTX 4070 (0x00002786) Direct3D11 vs_5_0 ps_5_0, D3D11)"),
        new("Google Inc. (Intel)", "ANGLE (Intel, Intel(R) UHD Graphics 630 (0x00003E92) Direct3D11 vs_5_0 ps_5_0, D3D11)"),
        new("Google Inc. (Intel)", "ANGLE (Intel, Intel(R) Iris(R) Xe Graphics (0x00009A49) Direct3D11 vs_5_0 ps_5_0, D3D11)"),
        new("Google Inc. (AMD)", "ANGLE (AMD, AMD Radeon RX 6600 (0x000073FF) Direct3D11 vs_5_0 ps_5_0, D3D11)"),
        new("Google Inc. (AMD)", "ANGLE (AMD, AMD Radeon(TM) Graphics (0x00001638) Direct3D11 vs_5_0 ps_5_0, D3D11)")
    ];

    /// <summary>Realistic hardwareConcurrency values.</summary>
    public static readonly int[] HardwareConcurrencyPool = [4, 6, 8, 8, 12, 16];

    /// <summary>Realistic deviceMemory values in GB.</summary>
    public static readonly int[] DeviceMemoryPool = [4, 8, 8, 16, 16, 32];

    /// <summary>Standard Windows 10/11 font set.</summary>
    public static readonly string[] WindowsFonts =
    [
        "Arial", "Calibri", "Cambria", "Consolas", "Courier New", "Georgia",
        "Impact", "Lucida Console", "Segoe UI", "Tahoma", "Times New Roman",
        "Trebuchet MS", "Verdana"
    ];

    /// <summary>Builds a pinned Windows Chrome User-Agent string.</summary>
    public static string BuildUserAgent() =>
        $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/{ChromiumFullVersion} Safari/537.36";

    /// <summary>Builds a consistent Sec-CH-UA header matching <see cref="BuildUserAgent"/>.</summary>
    public static string BuildSecChUa() =>
        $"\"Chromium\";v=\"{ChromiumMajor}\", \"Google Chrome\";v=\"{ChromiumMajor}\", \"Not?A_Brand\";v=\"99\"";
}
