using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using FlowProxy.Core.Config;
using FlowProxy.Core.Models;
using MaxMind.GeoIP2;
using MaxMind.GeoIP2.Responses;
using Microsoft.Extensions.Logging;

namespace FlowProxy.Core.Pool;

/// <summary>
/// Validates proxies through a fast 6-gate ordered pipeline with high-throughput echo endpoints.
/// </summary>
public sealed class Validator : IDisposable
{
    private static readonly string[] DefaultEchoEndpoints =
    [
        "http://api.ipify.org?format=json",
        "http://icanhazip.com",
        "http://checkip.amazonaws.com"
    ]; //DEFAULT

    private readonly AppSettings _settings;
    private readonly ILogger<Validator> _logger;
    private readonly IReadOnlyList<string> _echoEndpoints;
    private readonly DatabaseReader? _cityReader;
    private readonly DatabaseReader? _asnReader;

    /// <summary>Initializes a new <see cref="Validator"/>.</summary>
    public Validator(AppSettings settings, ILogger<Validator> logger, IReadOnlyList<string>? echoEndpoints = null)
    {
        _settings = settings;
        _logger = logger;
        _echoEndpoints = echoEndpoints is { Count: >= 3 } ? echoEndpoints : DefaultEchoEndpoints;

        string cityPath = settings.GeoIpDatabasePath ?? Path.Combine(AppSettings.DataDirectory, "GeoLite2-City.mmdb");
        if (!File.Exists(cityPath))
        {
            string bundled = Path.Combine(AppContext.BaseDirectory, "resources", "GeoLite2-City.mmdb");
            if (File.Exists(bundled))
            {
                cityPath = bundled;
            }
        }
        if (File.Exists(cityPath))
        {
            try { _cityReader = new DatabaseReader(cityPath); } catch { /* fallback */ }
        }

        string asnPath = settings.GeoIpAsnDatabasePath ?? Path.Combine(AppSettings.DataDirectory, "GeoLite2-ASN.mmdb");
        if (!File.Exists(asnPath))
        {
            string bundledAsn = Path.Combine(AppContext.BaseDirectory, "resources", "GeoLite2-ASN.mmdb");
            if (File.Exists(bundledAsn))
            {
                asnPath = bundledAsn;
            }
        }
        if (File.Exists(asnPath))
        {
            try { _asnReader = new DatabaseReader(asnPath); } catch { /* fallback */ }
        }
    }

    /// <summary>Executes all 6 validation gates in order, short-circuiting on the first failure.</summary>
    public async Task<ValidationReport> ValidateAsync(ProxyEntry proxy, CancellationToken ct = default)
    {
        var report = new ValidationReport
        {
            SuccessRate = proxy.SuccessRate,
            BanRate = proxy.BanRate
        };

        // Gate 1: Fast TcpConnect (3.5s)
        if (!await CheckTcpConnectAsync(proxy.Host, proxy.Port, ct).ConfigureAwait(false))
        {
            report.FailedGate = "TcpConnect";
            report.FailureReason = "TCP connection failed or timed out.";
            return report;
        }
        report.TcpOk = true;

        // Gate 2: Parallel HttpEcho against 3 reliable endpoints
        var echoResults = await RunHttpEchoAsync(proxy, ct).ConfigureAwait(false);
        if (echoResults.AgreedExitIp is null)
        {
            report.FailedGate = "HttpEcho";
            report.FailureReason = "HTTP echo endpoints failed to return exit IP.";
            return report;
        }
        report.HttpEchoOk = true;

        // Gate 3: Anonymity classification
        report.Anonymity = ClassifyAnonymity(echoResults.Headers, echoResults.AgreedExitIp, proxy.Host);
        if (report.Anonymity == AnonymityLevel.Transparent)
        {
            report.FailedGate = "Anonymity";
            report.FailureReason = "Proxy is transparent.";
            return report;
        }

        // Gate 4: ConnectSsl via CONNECT (6s)
        if (!await CheckConnectSslAsync(proxy, ct).ConfigureAwait(false))
        {
            report.FailedGate = "ConnectSsl";
            report.FailureReason = "HTTPS CONNECT tunnel failed or timed out.";
            return report;
        }
        report.ConnectSslOk = true;

        // Gate 5: GeoIP lookup
        report.Geo = ResolveGeoIp(echoResults.AgreedExitIp, echoResults.CountryHint);

        // Gate 6: Median latency
        report.LatencyMs = ComputeMedian(echoResults.LatenciesMs);
        if (report.LatencyMs > 3000)
        {
            report.FailedGate = "Latency";
            report.FailureReason = $"Median latency {report.LatencyMs}ms exceeds 3000ms limit.";
            return report;
        }

        report.Passed = true;
        _logger.LogDebug("Validated proxy {Uri}: country={Country}, asnType={AsnType}, anon={Anon}, latency={Latency}ms",
            proxy.Uri, report.Geo.CountryCode, report.Geo.AsnType, report.Anonymity, report.LatencyMs);
        return report;
    }

    private static async Task<bool> CheckTcpConnectAsync(string host, int port, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMilliseconds(3500));
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
            return client.Connected;
        }
        catch
        {
            return false;
        }
    }

    private async Task<(string? AgreedExitIp, Dictionary<string, string> Headers, List<int> LatenciesMs, string? CountryHint)> RunHttpEchoAsync(
        ProxyEntry proxy, CancellationToken ct)
    {
        var handler = new SocketsHttpHandler
        {
            Proxy = new WebProxy(proxy.Uri),
            UseProxy = true,
            ConnectTimeout = TimeSpan.FromSeconds(4),
            PooledConnectionLifetime = TimeSpan.Zero
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };

        Task<(string? Ip, Dictionary<string, string> Headers, int LatencyMs, string? Country)>[] tasks =
            _echoEndpoints.Take(3).Select(url => ProbeEchoAsync(client, url, ct)).ToArray();

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);

        var ips = results.Where(r => !string.IsNullOrEmpty(r.Ip)).Select(r => r.Ip!).ToList();
        string? agreedIp = ips
            .GroupBy(ip => ip, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault();

        var mergedHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in results)
        {
            foreach (var kv in r.Headers)
            {
                mergedHeaders[kv.Key] = kv.Value;
            }
        }

        List<int> latencies = results.Where(r => r.LatencyMs > 0).Select(r => r.LatencyMs).ToList();
        string? countryHint = results.Select(r => r.Country).FirstOrDefault(c => !string.IsNullOrEmpty(c));
        return (agreedIp, mergedHeaders, latencies, countryHint);
    }

    private static async Task<(string? Ip, Dictionary<string, string> Headers, int LatencyMs, string? Country)> ProbeEchoAsync(
        HttpClient client, string url, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using HttpResponseMessage resp = await client.GetAsync(url, ct).ConfigureAwait(false);
            sw.Stop();
            if (!resp.IsSuccessStatusCode)
            {
                return (null, new Dictionary<string, string>(), 0, null);
            }

            string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return ParseEchoPayload(body, (int)sw.ElapsedMilliseconds);
        }
        catch
        {
            return (null, new Dictionary<string, string>(), 0, null);
        }
    }

    private static (string? Ip, Dictionary<string, string> Headers, int LatencyMs, string? Country) ParseEchoPayload(string body, int latencyMs)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? ip = null;
        string? country = null;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            if (root.TryGetProperty("origin", out JsonElement orig))
            {
                ip = orig.GetString()?.Split(',')[0].Trim();
            }
            else if (root.TryGetProperty("query", out JsonElement qry))
            {
                ip = qry.GetString()?.Trim();
            }
            else if (root.TryGetProperty("ip_addr", out JsonElement ipAddr))
            {
                ip = ipAddr.GetString()?.Trim();
            }
            else if (root.TryGetProperty("ip", out JsonElement ipProp))
            {
                ip = ipProp.GetString()?.Trim();
            }

            if (root.TryGetProperty("countryCode", out JsonElement cc))
            {
                country = cc.GetString();
            }

            if (root.TryGetProperty("headers", out JsonElement hdrs) && hdrs.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty p in hdrs.EnumerateObject())
                {
                    headers[p.Name] = p.Value.GetString() ?? string.Empty;
                }
            }
        }
        catch
        {
            string trimmed = body.Trim();
            if (IPAddress.TryParse(trimmed, out _))
            {
                ip = trimmed;
            }
        }

        return (ip, headers, latencyMs, country);
    }

    /// <summary>Classifies proxy anonymity from echoed request headers and exit IP.</summary>
    public static AnonymityLevel ClassifyAnonymity(
        IReadOnlyDictionary<string, string> headers,
        string exitIp,
        string proxyHost)
    {
        bool hasProxyHeader =
            headers.ContainsKey("Via") ||
            headers.ContainsKey("X-Forwarded-For") ||
            headers.ContainsKey("Forwarded") ||
            headers.ContainsKey("Proxy-Connection");

        if (headers.TryGetValue("X-Forwarded-For", out string? xff) && !string.IsNullOrWhiteSpace(xff))
        {
            string firstIp = xff.Split(',')[0].Trim();
            if (!firstIp.Equals(exitIp, StringComparison.OrdinalIgnoreCase) &&
                !firstIp.Equals(proxyHost, StringComparison.OrdinalIgnoreCase))
            {
                return AnonymityLevel.Transparent;
            }
        }

        if (headers.TryGetValue("Forwarded", out string? fwd) &&
            fwd.Contains("for=", StringComparison.OrdinalIgnoreCase) &&
            !fwd.Contains(exitIp, StringComparison.OrdinalIgnoreCase))
        {
            return AnonymityLevel.Transparent;
        }

        return hasProxyHeader ? AnonymityLevel.Anonymous : AnonymityLevel.Elite;
    }

    private static async Task<bool> CheckConnectSslAsync(ProxyEntry proxy, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(6));

        if (proxy.Scheme is ProxyScheme.Socks4 or ProxyScheme.Socks5)
        {
            try
            {
                var handler = new SocketsHttpHandler
                {
                    Proxy = new WebProxy(proxy.Uri),
                    UseProxy = true,
                    ConnectTimeout = TimeSpan.FromSeconds(6)
                };
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(6) };
                using HttpResponseMessage resp = await client.GetAsync("https://1.1.1.1", HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
                return (int)resp.StatusCode < 500;
            }
            catch
            {
                return false;
            }
        }

        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(proxy.Host, proxy.Port, cts.Token).ConfigureAwait(false);
            NetworkStream stream = tcp.GetStream();

            string connectReq = "CONNECT example.com:443 HTTP/1.1\r\nHost: example.com:443\r\n\r\n";
            byte[] reqBytes = Encoding.ASCII.GetBytes(connectReq);
            await stream.WriteAsync(reqBytes, cts.Token).ConfigureAwait(false);

            byte[] buffer = new byte[1024];
            int read = await stream.ReadAsync(buffer, cts.Token).ConfigureAwait(false);
            if (read <= 0)
            {
                return false;
            }

            string response = Encoding.ASCII.GetString(buffer, 0, read);
            if (!response.Contains("200", StringComparison.Ordinal))
            {
                return false;
            }

            using var ssl = new SslStream(stream, leaveInnerStreamOpen: false);
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "example.com" }, cts.Token).ConfigureAwait(false);
            return ssl.IsAuthenticated;
        }
        catch
        {
            return false;
        }
    }

    private GeoInfo ResolveGeoIp(string exitIp, string? countryHint)
    {
        var geo = new GeoInfo { ExitIp = exitIp };

        if (IPAddress.TryParse(exitIp, out IPAddress? ip))
        {
            if (_cityReader is not null && _cityReader.TryCity(ip, out CityResponse? city) && city is not null)
            {
                geo.CountryCode = city.Country.IsoCode ?? countryHint ?? "US";
                geo.City = city.City.Name ?? string.Empty;
                geo.Timezone = city.Location.TimeZone ?? "America/New_York";
            }
            else if (!string.IsNullOrEmpty(countryHint))
            {
                geo.CountryCode = countryHint;
                geo.Timezone = DefaultTimezoneForCountry(countryHint);
            }

            if (_asnReader is not null && _asnReader.TryAsn(ip, out AsnResponse? asn) && asn is not null)
            {
                geo.Asn = $"AS{asn.AutonomousSystemNumber} {asn.AutonomousSystemOrganization}".Trim();
                geo.AsnType = ClassifyAsnOrg(asn.AutonomousSystemOrganization ?? string.Empty);
            }
        }

        return geo;
    }

    private static AsnType ClassifyAsnOrg(string org)
    {
        string lower = org.ToLowerInvariant();
        if (lower.Contains("mobile") || lower.Contains("wireless") || lower.Contains("cellular") ||
            lower.Contains("t-mobile") || lower.Contains("verizon wireless") || lower.Contains("vodafone"))
        {
            return AsnType.Mobile;
        }

        if (lower.Contains("amazon") || lower.Contains("aws") || lower.Contains("google") ||
            lower.Contains("microsoft") || lower.Contains("digitalocean") || lower.Contains("hetzner") ||
            lower.Contains("ovh") || lower.Contains("linode") || lower.Contains("vultr") ||
            lower.Contains("hosting") || lower.Contains("cloud") || lower.Contains("datacenter"))
        {
            return AsnType.Datacenter;
        }

        return string.IsNullOrWhiteSpace(org) ? AsnType.Unknown : AsnType.Isp;
    }

    private static string DefaultTimezoneForCountry(string cc) => cc.ToUpperInvariant() switch
    {
        "DE" => "Europe/Berlin",
        "GB" => "Europe/London",
        "FR" => "Europe/Paris",
        "NL" => "Europe/Amsterdam",
        "CA" => "America/Toronto",
        "JP" => "Asia/Tokyo",
        "SG" => "Asia/Singapore",
        "AU" => "Australia/Sydney",
        "BR" => "America/Sao_Paulo",
        _ => "America/New_York"
    };

    private static int ComputeMedian(List<int> values)
    {
        if (values.Count == 0)
        {
            return 3001;
        }
        values.Sort();
        int mid = values.Count / 2;
        return values.Count % 2 == 0 ? (values[mid - 1] + values[mid]) / 2 : values[mid];
    }

    /// <summary>Disposes GeoIP readers.</summary>
    public void Dispose()
    {
        _cityReader?.Dispose();
        _asnReader?.Dispose();
    }
}
