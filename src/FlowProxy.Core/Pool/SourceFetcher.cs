using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FlowProxy.Core.Models;
using Microsoft.Extensions.Logging;
using Polly;
using Polly.Retry;

namespace FlowProxy.Core.Pool;

/// <summary>
/// Fetches and parses proxy lists from HTTP endpoints and local files with content sniffing, parallel fetching, and Polly retries.
/// </summary>
public sealed partial class SourceFetcher
{
    private const int MaxProxiesPerFetch = 50_000;
    private const string BrowserUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36";

    private readonly HttpClient _httpClient;
    private readonly ILogger<SourceFetcher> _logger;
    private readonly ResiliencePipeline<string> _retryPipeline;

    [GeneratedRegex(@"^(?:(?<scheme>https?|socks4|socks5)://)?(?<host>[a-zA-Z0-9\.\-\[\]:]+):(?<port>\d{1,5})$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ProxyLineRegex();

    /// <summary>Initializes a new <see cref="SourceFetcher"/>.</summary>
    public SourceFetcher(HttpClient httpClient, ILogger<SourceFetcher> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
        _retryPipeline = new ResiliencePipelineBuilder<string>()
            .AddRetry(new RetryStrategyOptions<string>
            {
                MaxRetryAttempts = 3,
                BackoffType = DelayBackoffType.Exponential,
                Delay = TimeSpan.FromMilliseconds(700),
                ShouldHandle = new PredicateBuilder<string>().Handle<HttpRequestException>().Handle<TaskCanceledException>(ex => !ex.CancellationToken.IsCancellationRequested),
                OnRetry = args =>
                {
                    _logger.LogWarning("Source fetch retry attempt {Attempt} after {Delay}ms", args.AttemptNumber + 1, args.RetryDelay.TotalMilliseconds);
                    return ValueTask.CompletedTask;
                }
            })
            .Build();
    }

    /// <summary>Fetches multiple sources concurrently and deduplicates the combined proxy pool.</summary>
    public async Task<IReadOnlyList<RawProxy>> FetchManyParallelAsync(
        IEnumerable<Source> sources,
        int maxConcurrency = 10,
        Action<Source, int, Exception?>? onSourceCompleted = null,
        CancellationToken ct = default)
    {
        var seen = new ConcurrentDictionary<(ProxyScheme, string, int), byte>();
        var results = new ConcurrentBag<RawProxy>();

        await Parallel.ForEachAsync(sources, new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Clamp(maxConcurrency, 1, 20),
            CancellationToken = ct
        }, async (src, token) =>
        {
            try
            {
                IReadOnlyList<RawProxy> fetched = await FetchAsync(src, token).ConfigureAwait(false);
                int uniqueAdded = 0;
                foreach (RawProxy p in fetched)
                {
                    if (seen.TryAdd((p.Scheme, p.Host, p.Port), 0))
                    {
                        results.Add(p);
                        uniqueAdded++;
                    }
                }
                onSourceCompleted?.Invoke(src, uniqueAdded, null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                onSourceCompleted?.Invoke(src, 0, ex);
            }
        }).ConfigureAwait(false);

        return results.ToList();
    }

    /// <summary>Fetches proxies from a configured source and returns accepted raw proxies.</summary>
    public async Task<IReadOnlyList<RawProxy>> FetchAsync(Source source, CancellationToken ct = default)
    {
        FetchSummary summary = await FetchWithSummaryAsync(source, ct).ConfigureAwait(false);
        return summary.Accepted;
    }

    /// <summary>Fetches proxies from a configured source and returns a full summary with rejection counts.</summary>
    public async Task<FetchSummary> FetchWithSummaryAsync(Source source, CancellationToken ct = default)
    {
        string content;
        try
        {
            if (Uri.TryCreate(source.UrlOrPath, UriKind.Absolute, out Uri? uri) &&
                (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) || uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)))
            {
                content = await _retryPipeline.ExecuteAsync(async token =>
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, uri);
                    req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
                    req.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
                    using HttpResponseMessage resp = await _httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                    resp.EnsureSuccessStatusCode();
                    return await resp.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                }, ct).ConfigureAwait(false);
            }
            else if (File.Exists(source.UrlOrPath))
            {
                content = await File.ReadAllTextAsync(source.UrlOrPath, ct).ConfigureAwait(false);
            }
            else
            {
                throw new FileNotFoundException($"Source path not found: {source.UrlOrPath}");
            }

            source.LastFetchAt = DateTimeOffset.UtcNow;
            source.ErrorCount = 0;
            source.IsStale = false;
            FetchSummary summary = ParseContent(content, source.DefaultScheme, source.Id);
            source.LastIngestedCount = summary.Accepted.Count;
            _logger.LogInformation("Fetched {Count} proxies from source {Source}", summary.Accepted.Count, source.Name);
            return summary;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            source.LastFetchAt = DateTimeOffset.UtcNow;
            source.ErrorCount++;
            source.IsStale = true;
            _logger.LogError(ex, "Failed to fetch source {Source} (errors={ErrorCount})", source.Name, source.ErrorCount);
            throw;
        }
    }

    /// <summary>Parses raw text content by sniffing JSON, base64, CSV, or plain lines.</summary>
    public FetchSummary ParseContent(string rawContent, ProxyScheme defaultScheme = ProxyScheme.Http, long? sourceId = null)
    {
        var summary = new FetchSummary();
        if (string.IsNullOrWhiteSpace(rawContent))
        {
            return summary;
        }

        string trimmed = rawContent.Trim();
        string decoded = TryDecodeBase64IfBlob(trimmed);

        var dedupe = new HashSet<(ProxyScheme Scheme, string Host, int Port)>();
        var accepted = new List<RawProxy>();

        if (decoded.StartsWith('[') || decoded.StartsWith('{'))
        {
            ParseJson(decoded, defaultScheme, sourceId, dedupe, accepted, summary);
        }
        else if (LooksLikeCsv(decoded))
        {
            ParseCsv(decoded, defaultScheme, sourceId, dedupe, accepted, summary);
        }
        else
        {
            ParsePlainLines(decoded, defaultScheme, sourceId, dedupe, accepted, summary);
        }

        return new FetchSummary
        {
            TotalInspected = summary.TotalInspected,
            Accepted = accepted
        }.AlsoCopyRejections(summary);
    }

    private static string TryDecodeBase64IfBlob(string trimmed)
    {
        if (trimmed.Contains('\n') || trimmed.Contains(':') || trimmed.Contains('{') || trimmed.Contains(','))
        {
            return trimmed;
        }

        if (trimmed.Length < 12 || trimmed.Length % 4 != 0)
        {
            return trimmed;
        }

        try
        {
            Span<byte> buffer = new byte[trimmed.Length];
            if (Convert.TryFromBase64String(trimmed, buffer, out int bytesWritten))
            {
                string candidate = Encoding.UTF8.GetString(buffer[..bytesWritten]);
                if (candidate.Contains(':') || candidate.Contains('{') || candidate.Contains(','))
                {
                    return candidate.Trim();
                }
            }
        }
        catch
        {
            // Not base64
        }
        return trimmed;
    }

    private static bool LooksLikeCsv(string text)
    {
        using var reader = new StringReader(text);
        int commaLines = 0;
        for (int i = 0; i < 5; i++)
        {
            string? line = reader.ReadLine();
            if (line is null)
            {
                break;
            }
            if (line.Contains(','))
            {
                commaLines++;
            }
        }
        return commaLines >= 1 && !text.TrimStart().StartsWith('{');
    }

    private static void ParseJson(
        string json,
        ProxyScheme defaultScheme,
        long? sourceId,
        HashSet<(ProxyScheme, string, int)> dedupe,
        List<RawProxy> accepted,
        FetchSummary summary)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                foreach (string prop in new[] { "proxies", "data", "items", "list" })
                {
                    if (root.TryGetProperty(prop, out JsonElement inner) && inner.ValueKind == JsonValueKind.Array)
                    {
                        root = inner;
                        break;
                    }
                }
            }

            if (root.ValueKind != JsonValueKind.Array)
            {
                summary.AddRejection("InvalidJsonRoot");
                return;
            }

            foreach (JsonElement item in root.EnumerateArray())
            {
                if (accepted.Count >= MaxProxiesPerFetch)
                {
                    summary.AddRejection("CapReached");
                    break;
                }

                summary.TotalInspected++;
                if (item.ValueKind == JsonValueKind.String)
                {
                    TryAddLine(item.GetString() ?? string.Empty, defaultScheme, sourceId, dedupe, accepted, summary);
                }
                else if (item.ValueKind == JsonValueKind.Object)
                {
                    string? urlProp = GetStringProp(item, "url", "proxy");
                    if (!string.IsNullOrWhiteSpace(urlProp) && urlProp.Contains(':'))
                    {
                        TryAddLine(urlProp, defaultScheme, sourceId, dedupe, accepted, summary);
                        continue;
                    }

                    string? host = GetStringProp(item, "host", "ip", "address");
                    int port = GetIntProp(item, "port");
                    string? schemeStr = GetStringProp(item, "scheme", "protocol", "type") ?? GetFirstArrayStringProp(item, "protocols");
                    ProxyScheme scheme = ParseScheme(schemeStr, defaultScheme, out bool validScheme);
                    if (!validScheme)
                    {
                        summary.AddRejection("UnsupportedScheme");
                        continue;
                    }
                    TryAddNormalized(scheme, host ?? string.Empty, port, sourceId, dedupe, accepted, summary);
                }
                else
                {
                    summary.AddRejection("InvalidJsonItem");
                }
            }
        }
        catch (JsonException)
        {
            summary.AddRejection("MalformedJson");
        }
    }

    private static void ParseCsv(
        string csv,
        ProxyScheme defaultScheme,
        long? sourceId,
        HashSet<(ProxyScheme, string, int)> dedupe,
        List<RawProxy> accepted,
        FetchSummary summary)
    {
        using var reader = new StringReader(csv);
        string? line;
        bool first = true;
        while ((line = reader.ReadLine()) is not null)
        {
            if (accepted.Count >= MaxProxiesPerFetch)
            {
                summary.AddRejection("CapReached");
                break;
            }

            string trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#'))
            {
                continue;
            }

            string[] parts = trimmed.Split(',', StringSplitOptions.TrimEntries);
            if (first && parts.Length >= 2 && (parts[0].Equals("host", StringComparison.OrdinalIgnoreCase) || parts[0].Equals("ip", StringComparison.OrdinalIgnoreCase)))
            {
                first = false;
                continue;
            }
            first = false;

            summary.TotalInspected++;
            if (parts.Length < 2)
            {
                summary.AddRejection("MalformedCsv");
                continue;
            }

            if (!int.TryParse(parts[1], out int port))
            {
                summary.AddRejection("InvalidPort");
                continue;
            }

            ProxyScheme scheme = parts.Length >= 3
                ? ParseScheme(parts[2], defaultScheme, out _)
                : defaultScheme;
            if (parts.Length >= 3 && !ParseSchemeCheck(parts[2]))
            {
                summary.AddRejection("UnsupportedScheme");
                continue;
            }

            TryAddNormalized(scheme, parts[0], port, sourceId, dedupe, accepted, summary);
        }
    }

    private static void ParsePlainLines(
        string text,
        ProxyScheme defaultScheme,
        long? sourceId,
        HashSet<(ProxyScheme, string, int)> dedupe,
        List<RawProxy> accepted,
        FetchSummary summary)
    {
        using var reader = new StringReader(text);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (accepted.Count >= MaxProxiesPerFetch)
            {
                summary.AddRejection("CapReached");
                break;
            }

            string trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#'))
            {
                continue;
            }

            summary.TotalInspected++;
            TryAddLine(trimmed, defaultScheme, sourceId, dedupe, accepted, summary);
        }
    }

    private static void TryAddLine(
        string line,
        ProxyScheme defaultScheme,
        long? sourceId,
        HashSet<(ProxyScheme, string, int)> dedupe,
        List<RawProxy> accepted,
        FetchSummary summary)
    {
        Match m = ProxyLineRegex().Match(line.Trim());
        if (!m.Success)
        {
            summary.AddRejection("InvalidFormat");
            return;
        }

        string schemeGroup = m.Groups["scheme"].Value;
        ProxyScheme scheme = string.IsNullOrEmpty(schemeGroup)
            ? defaultScheme
            : ParseScheme(schemeGroup, defaultScheme, out _);

        if (!string.IsNullOrEmpty(schemeGroup) && !ParseSchemeCheck(schemeGroup))
        {
            summary.AddRejection("UnsupportedScheme");
            return;
        }

        if (!int.TryParse(m.Groups["port"].Value, out int port))
        {
            summary.AddRejection("InvalidPort");
            return;
        }

        TryAddNormalized(scheme, m.Groups["host"].Value, port, sourceId, dedupe, accepted, summary);
    }

    private static void TryAddNormalized(
        ProxyScheme scheme,
        string host,
        int port,
        long? sourceId,
        HashSet<(ProxyScheme, string, int)> dedupe,
        List<RawProxy> accepted,
        FetchSummary summary)
    {
        string normalizedHost = host.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalizedHost) || (!IPAddress.TryParse(normalizedHost, out _) && !normalizedHost.Contains('.')))
        {
            summary.AddRejection("InvalidHost");
            return;
        }

        if (port is < 1 or > 65535)
        {
            summary.AddRejection("InvalidPort");
            return;
        }

        if (!dedupe.Add((scheme, normalizedHost, port)))
        {
            summary.AddRejection("Duplicate");
            return;
        }

        accepted.Add(new RawProxy(scheme, normalizedHost, port, sourceId));
    }

    private static ProxyScheme ParseScheme(string? raw, ProxyScheme fallback, out bool valid)
    {
        valid = true;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        return raw.Trim().ToLowerInvariant() switch
        {
            "http" => ProxyScheme.Http,
            "https" => ProxyScheme.Https,
            "socks4" => ProxyScheme.Socks4,
            "socks5" => ProxyScheme.Socks5,
            _ => MarkInvalid(fallback, out valid)
        };
    }

    private static bool ParseSchemeCheck(string raw) =>
        raw.Trim().ToLowerInvariant() is "http" or "https" or "socks4" or "socks5";

    private static ProxyScheme MarkInvalid(ProxyScheme fallback, out bool valid)
    {
        valid = false;
        return fallback;
    }

    private static string? GetStringProp(JsonElement obj, params string[] names)
    {
        foreach (string n in names)
        {
            if (obj.TryGetProperty(n, out JsonElement el) && el.ValueKind == JsonValueKind.String)
            {
                return el.GetString();
            }
        }
        return null;
    }

    private static string? GetFirstArrayStringProp(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out JsonElement el) && el.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in el.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    return item.GetString();
                }
            }
        }
        return null;
    }

    private static int GetIntProp(JsonElement obj, params string[] names)
    {
        foreach (string n in names)
        {
            if (obj.TryGetProperty(n, out JsonElement el))
            {
                if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int v))
                {
                    return v;
                }
                if (el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString(), out int sv))
                {
                    return sv;
                }
            }
        }
        return 0;
    }
}

internal static class FetchSummaryExtensions
{
    public static FetchSummary AlsoCopyRejections(this FetchSummary target, FetchSummary source)
    {
        foreach (var kvp in source.RejectedReasons)
        {
            target.RejectedReasons[kvp.Key] = kvp.Value;
        }
        return target;
    }
}
