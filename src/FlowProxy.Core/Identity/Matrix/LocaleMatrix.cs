namespace FlowProxy.Core.Identity.Matrix;

/// <summary>
/// Country-keyed locale, language, timezone, and WebRTC subnet tables.
/// </summary>
public static class LocaleMatrix
{
    /// <summary>Locale entry for a country code.</summary>
    public sealed record LocaleEntry(
        string Locale,
        string AcceptLanguage,
        string[] Languages,
        string DefaultTimezone,
        string LocalSubnetPrefix);

    private static readonly Dictionary<string, LocaleEntry> ByCountry = new(StringComparer.OrdinalIgnoreCase)
    {
        ["US"] = new("en-US", "en-US,en;q=0.9", ["en-US", "en"], "America/New_York", "192.168.1"),
        ["GB"] = new("en-GB", "en-GB,en;q=0.9", ["en-GB", "en"], "Europe/London", "192.168.0"),
        ["DE"] = new("de-DE", "de-DE,de;q=0.9,en;q=0.8", ["de-DE", "de", "en"], "Europe/Berlin", "192.168.178"),
        ["FR"] = new("fr-FR", "fr-FR,fr;q=0.9,en;q=0.8", ["fr-FR", "fr", "en"], "Europe/Paris", "192.168.1"),
        ["NL"] = new("nl-NL", "nl-NL,nl;q=0.9,en;q=0.8", ["nl-NL", "nl", "en"], "Europe/Amsterdam", "192.168.178"),
        ["CA"] = new("en-CA", "en-CA,en;q=0.9,fr-CA;q=0.8", ["en-CA", "en", "fr-CA"], "America/Toronto", "192.168.2"),
        ["AU"] = new("en-AU", "en-AU,en;q=0.9", ["en-AU", "en"], "Australia/Sydney", "192.168.1"),
        ["JP"] = new("ja-JP", "ja-JP,ja;q=0.9,en;q=0.8", ["ja-JP", "ja", "en"], "Asia/Tokyo", "192.168.11"),
        ["SG"] = new("en-SG", "en-SG,en;q=0.9", ["en-SG", "en"], "Asia/Singapore", "192.168.1"),
        ["BR"] = new("pt-BR", "pt-BR,pt;q=0.9,en;q=0.8", ["pt-BR", "pt", "en"], "America/Sao_Paulo", "192.168.15"),
        ["ES"] = new("es-ES", "es-ES,es;q=0.9,en;q=0.8", ["es-ES", "es", "en"], "Europe/Madrid", "192.168.1"),
        ["IT"] = new("it-IT", "it-IT,it;q=0.9,en;q=0.8", ["it-IT", "it", "en"], "Europe/Rome", "192.168.1"),
        ["PL"] = new("pl-PL", "pl-PL,pl;q=0.9,en;q=0.8", ["pl-PL", "pl", "en"], "Europe/Warsaw", "192.168.0"),
        ["TR"] = new("tr-TR", "tr-TR,tr;q=0.9,en;q=0.8", ["tr-TR", "tr", "en"], "Europe/Istanbul", "192.168.1"),
        ["IN"] = new("en-IN", "en-IN,en;q=0.9,hi;q=0.8", ["en-IN", "en", "hi"], "Asia/Kolkata", "192.168.1")
    };

    /// <summary>Resolves a coherent locale entry for the given ISO country code.</summary>
    public static LocaleEntry Resolve(string? countryCode)
    {
        if (!string.IsNullOrWhiteSpace(countryCode) && ByCountry.TryGetValue(countryCode.Trim(), out LocaleEntry? entry))
        {
            return entry;
        }
        return ByCountry["US"];
    }
}
