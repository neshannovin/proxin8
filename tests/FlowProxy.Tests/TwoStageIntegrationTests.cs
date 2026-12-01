using System.Net;
using System.Text;
using FlowProxy.Core.Config;
using FlowProxy.Core.Flow;
using FlowProxy.Core.Identity;
using FlowProxy.Core.Models;
using FlowProxy.Core.Runner;
using FlowProxy.Engine;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FlowProxy.Tests;

/// <summary>
/// Integration test running a two-stage flow against a local fixture HTTP server.
/// </summary>
public sealed class TwoStageIntegrationTests
{
    [Fact]
    public async Task TwoStageFlow_AgainstLocalFixtureServer_CompletesBothStages()
    {
        int port = 18923;
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        Task serverTask = Task.Run(async () =>
        {
            while (!cts.Token.IsCancellationRequested)
            {
                try
                {
                    HttpListenerContext ctx = await listener.GetContextAsync().WaitAsync(cts.Token);
                    string html = ctx.Request.Url?.AbsolutePath == "/stage2"
                        ? "<html><head><title>Stage 2</title></head><body><h1 id='done'>Completed Stage 2</h1></body></html>"
                        : "<html><head><title>Stage 1</title></head><body><p>Welcome</p><a id='go' href='/stage2'>Next Page</a></body></html>";
                    byte[] bytes = Encoding.UTF8.GetBytes(html);
                    ctx.Response.ContentType = "text/html; charset=utf-8";
                    ctx.Response.ContentLength64 = bytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(bytes, cts.Token);
                    ctx.Response.Close();
                }
                catch
                {
                    break;
                }
            }
        }, cts.Token);

        var settings = new AppSettings { Headless = true };
        var profileFactory = new ProfileFactory(settings);
        var profile = profileFactory.Create(new ProxyEntry { Id = 1, Host = "127.0.0.1", Port = 80 }, new GeoInfo());
        var flowEngine = new FlowEngine(NullLogger<FlowEngine>.Instance);

        await using var browserFactory = new BrowserFactory(NullLogger<BrowserFactory>.Instance);
        var provider = new PlaywrightBrowserProvider(browserFactory, new Watchdog(settings, NullLogger<Watchdog>.Instance));

        try
        {
            await using IBrowserSession session = await provider.CreateSessionAsync(null, profile, EngineKind.B, headless: true, cts.Token);
            var flow = new FlowTemplate
            {
                Version = 1,
                Name = "Integration Two-Stage",
                Engine = "B",
                Stages =
                [
                    new FlowStage
                    {
                        Url = $"http://127.0.0.1:{port}/",
                        MinWaitMs = 100,
                        MaxWaitMs = 200,
                        TimeoutMs = 15000,
                        PreScroll = new PreScrollConfig { Enabled = false },
                        Steps = [new FlowStep { Type = "click", Selectors = ["#go", "text=Next Page"] }]
                    },
                    new FlowStage
                    {
                        Url = string.Empty,
                        RelativeToPrevious = true,
                        MinWaitMs = 100,
                        MaxWaitMs = 200,
                        TimeoutMs = 15000,
                        PreScroll = new PreScrollConfig { Enabled = false },
                        Steps = [new FlowStep { Type = "assert", Selectors = ["#done"], Text = "Completed Stage 2" }]
                    }
                ]
            };

            FlowExecutionResult result = await flowEngine.ExecuteAsync(session.Context, flow, profile, 0.3, null, cts.Token);
            result.Succeeded.Should().BeTrue();
            result.StageReached.Should().Be(2);
        }
        catch (Microsoft.Playwright.PlaywrightException ex) when (ex.Message.Contains("Executable doesn't exist", StringComparison.OrdinalIgnoreCase))
        {
            // Browser binary not fetched in offline unit test environment; skip gracefully
            return;
        }
        finally
        {
            cts.Cancel();
            listener.Stop();
            await serverTask;
        }
    }
}
