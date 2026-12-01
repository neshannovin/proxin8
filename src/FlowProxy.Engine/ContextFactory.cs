using System.Reflection;
using System.Text.Json;
using FlowProxy.Core.Models;
using Microsoft.Playwright;

namespace FlowProxy.Engine;

/// <summary>
/// Creates isolated Playwright <see cref="IBrowserContext"/> instances configured with a proxy and deterministic fingerprint.
/// </summary>
public static class ContextFactory
{
    private static readonly Lazy<string> InjectScript = new(LoadInjectScript);

    /// <summary>Creates a new isolated browser context for a proxy and profile.</summary>
    public static async Task<IBrowserContext> CreateContextAsync(
        IBrowser browser,
        ProxyEntry? proxy,
        Profile profile,
        EngineKind engine)
    {
        var options = new BrowserNewContextOptions
        {
            UserAgent = profile.UserAgent,
            Locale = profile.Locale,
            TimezoneId = profile.Timezone,
            ViewportSize = new ViewportSize
            {
                Width = profile.ViewportWidth,
                Height = profile.ViewportHeight
            },
            DeviceScaleFactor = (float)profile.DevicePixelRatio,
            IgnoreHTTPSErrors = true,
            ExtraHTTPHeaders = new Dictionary<string, string>
            {
                ["Accept-Language"] = profile.AcceptLanguage,
                ["Sec-CH-UA"] = profile.SecChUa,
                ["Sec-CH-UA-Platform"] = profile.SecChUaPlatform,
                ["Sec-CH-UA-Mobile"] = "?0"
            }
        };

        if (proxy is not null)
        {
            options.Proxy = new Proxy
            {
                Server = proxy.Uri
            };
        }

        IBrowserContext context = await browser.NewContextAsync(options).ConfigureAwait(false);

        if (engine == EngineKind.B)
        {
            string profileJson = JsonSerializer.Serialize(profile);
            string initScript = $"window.__FP_PROFILE__ = {profileJson};\n{InjectScript.Value}";
            await context.AddInitScriptAsync(initScript).ConfigureAwait(false);
        }

        return context;
    }

    private static string LoadInjectScript()
    {
        Assembly coreAsm = typeof(Profile).Assembly;
        string? resName = coreAsm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("inject.js", StringComparison.OrdinalIgnoreCase));

        if (resName is null)
        {
            throw new InvalidOperationException("Embedded resource inject.js not found in FlowProxy.Core.");
        }

        using Stream stream = coreAsm.GetManifestResourceStream(resName)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
