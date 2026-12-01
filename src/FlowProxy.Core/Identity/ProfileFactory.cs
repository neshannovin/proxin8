using System.Security.Cryptography;
using System.Text;
using FlowProxy.Core.Config;
using FlowProxy.Core.Identity.Matrix;
using FlowProxy.Core.Models;

namespace FlowProxy.Core.Identity;

/// <summary>
/// Creates deterministic, geo-coherent browser identity profiles seeded by SHA256(proxyId + salt).
/// </summary>
public sealed class ProfileFactory
{
    private readonly AppSettings _settings;

    /// <summary>Initializes a new <see cref="ProfileFactory"/>.</summary>
    public ProfileFactory(AppSettings settings)
    {
        _settings = settings;
    }

    /// <summary>Creates a deterministic <see cref="Profile"/> for the given proxy and GeoIP metadata.</summary>
    public Profile Create(ProxyEntry proxy, GeoInfo geo)
    {
        string key = $"{proxy.Id}:{proxy.Uri}:{_settings.ProfileSalt}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        int seed = BitConverter.ToInt32(hash, 0);
        string profileId = Convert.ToHexString(hash[..8]).ToLowerInvariant();
        string dirPath = Path.Combine(AppSettings.ProfilesDirectory, profileId);
        Directory.CreateDirectory(dirPath);

        var rng = new Random(seed);
        LocaleMatrix.LocaleEntry locale = LocaleMatrix.Resolve(geo.CountryCode);
        DeviceMatrix.ResolutionEntry res = PickWeightedResolution(rng);
        DeviceMatrix.GpuEntry gpu = DeviceMatrix.WindowsGpus[rng.Next(DeviceMatrix.WindowsGpus.Length)];

        int viewportInsetH = rng.Next(70, 115); // typical browser chrome height
        int viewportW = res.Width;
        int viewportH = Math.Max(600, res.Height - viewportInsetH);

        int hwConcurrency = DeviceMatrix.HardwareConcurrencyPool[rng.Next(DeviceMatrix.HardwareConcurrencyPool.Length)];
        int deviceMem = DeviceMatrix.DeviceMemoryPool[rng.Next(DeviceMatrix.DeviceMemoryPool.Length)];
        int maxTouch = rng.NextDouble() < 0.12 ? 10 : 0; // mostly desktop non-touch, occasional 2-in-1
        int localLastOctet = rng.Next(10, 240);

        return new Profile
        {
            ProfileId = profileId,
            DirectoryPath = dirPath,
            Seed = seed,
            UserAgent = DeviceMatrix.BuildUserAgent(),
            SecChUa = DeviceMatrix.BuildSecChUa(),
            Platform = "Win32",
            SecChUaPlatform = "\"Windows\"",
            Timezone = string.IsNullOrWhiteSpace(geo.Timezone) ? locale.DefaultTimezone : geo.Timezone,
            Locale = locale.Locale,
            AcceptLanguage = locale.AcceptLanguage,
            Languages = locale.Languages,
            ViewportWidth = viewportW,
            ViewportHeight = viewportH,
            ScreenWidth = res.Width,
            ScreenHeight = res.Height,
            DevicePixelRatio = res.Dpr,
            HardwareConcurrency = hwConcurrency,
            DeviceMemory = deviceMem,
            MaxTouchPoints = maxTouch,
            WebGlVendor = gpu.Vendor,
            WebGlRenderer = gpu.Renderer,
            CanvasNoiseSeed = rng.NextDouble(),
            AudioNoiseSeed = rng.NextDouble(),
            FontNoiseSeed = rng.NextDouble(),
            Fonts = DeviceMatrix.WindowsFonts,
            WebRtcLocalIp = $"{locale.LocalSubnetPrefix}.{localLastOctet}"
        };
    }

    private static DeviceMatrix.ResolutionEntry PickWeightedResolution(Random rng)
    {
        int totalWeight = DeviceMatrix.Top20Resolutions.Sum(r => r.Weight);
        int roll = rng.Next(totalWeight);
        int cumulative = 0;
        foreach (DeviceMatrix.ResolutionEntry entry in DeviceMatrix.Top20Resolutions)
        {
            cumulative += entry.Weight;
            if (roll < cumulative)
            {
                return entry;
            }
        }
        return DeviceMatrix.Top20Resolutions[0];
    }
}
