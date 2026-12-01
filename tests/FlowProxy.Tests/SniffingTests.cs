using System.Text;
using FlowProxy.Core.Models;
using FlowProxy.Core.Pool;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FlowProxy.Tests;

/// <summary>Unit tests for SourceFetcher content sniffing, normalization, and deduplication.</summary>
public sealed class SniffingTests
{
    private readonly SourceFetcher _fetcher = new(new HttpClient(), NullLogger<SourceFetcher>.Instance);

    [Fact]
    public void ParseContent_PlainLines_NormalizesAndDedupes()
    {
        string raw = """
            # comment
            198.51.100.10:8080
            http://198.51.100.10:8080
            socks5://203.0.113.5:1080
            invalid-host:99999
            """;

        FetchSummary summary = _fetcher.ParseContent(raw, ProxyScheme.Http);

        summary.Accepted.Should().HaveCount(2);
        summary.Accepted.Select(p => p.Uri).Should().Contain(["http://198.51.100.10:8080", "socks5://203.0.113.5:1080"]);
        summary.RejectedReasons.Should().ContainKey("Duplicate");
    }

    [Fact]
    public void ParseContent_JsonObjects_ParsesCorrectly()
    {
        string json = """
            [
              { "ip": "192.0.2.1", "port": 3128, "protocol": "http" },
              { "host": "192.0.2.2", "port": 1080, "scheme": "socks4" }
            ]
            """;

        FetchSummary summary = _fetcher.ParseContent(json);

        summary.Accepted.Should().HaveCount(2);
        summary.Accepted[0].Scheme.Should().Be(ProxyScheme.Http);
        summary.Accepted[1].Scheme.Should().Be(ProxyScheme.Socks4);
    }

    [Fact]
    public void ParseContent_CsvWithHeader_ParsesCorrectly()
    {
        string csv = """
            host,port,scheme
            198.51.100.20,8080,https
            198.51.100.21,1080,socks5
            """;

        FetchSummary summary = _fetcher.ParseContent(csv);

        summary.Accepted.Should().HaveCount(2);
        summary.Accepted[0].Uri.Should().Be("https://198.51.100.20:8080");
        summary.Accepted[1].Uri.Should().Be("socks5://198.51.100.21:1080");
    }

    [Fact]
    public void ParseContent_Base64Blob_DecodesAndParses()
    {
        string plain = "198.51.100.30:8080\nsocks5://198.51.100.31:1080";
        string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(plain));

        FetchSummary summary = _fetcher.ParseContent(b64, ProxyScheme.Http);

        summary.Accepted.Should().HaveCount(2);
        summary.Accepted[0].Uri.Should().Be("http://198.51.100.30:8080");
        summary.Accepted[1].Uri.Should().Be("socks5://198.51.100.31:1080");
    }
}
