using System.Text.Json;
using FlowProxy.Core;
using FlowProxy.Core.Config;
using FlowProxy.Core.Data;
using FlowProxy.Core.Flow;
using FlowProxy.Core.Models;
using FlowProxy.Core.Pool;
using FlowProxy.Core.Report;
using FlowProxy.Core.Runner;
using FlowProxy.Engine;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace FlowProxy.Cli;

/// <summary>
/// Headless CLI entry point for FlowProxy automation and CI/CD execution.
/// </summary>
public static class Program
{
    /// <summary>Main entry point.</summary>
    public static async Task<int> Main(string[] args)
    {
        AppSettings.EnsureDirectories();
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                Path.Combine(AppSettings.LogsDirectory, "cli-.log"),
                rollingInterval: RollingInterval.Day,
                fileSizeLimitBytes: 20 * 1024 * 1024,
                retainedFileCountLimit: 5)
            .CreateLogger();

        using IHost host = Host.CreateDefaultBuilder(args)
            .UseSerilog()
            .ConfigureServices((_, services) =>
            {
                services.AddFlowProxyCore();
                services.AddSingleton<BrowserFactory>();
                services.AddSingleton<IBrowserProvider, PlaywrightBrowserProvider>();
            })
            .Build();

        Db db = host.Services.GetRequiredService<Db>();
        await db.MigrateAsync().ConfigureAwait(false);
        await SeedData.EnsureSeededAsync(db).ConfigureAwait(false);

        if (args.Length == 0)
        {
            Console.WriteLine("FlowProxy CLI - Commands: fetch | validate | run <flow.json> [count] [concurrency] | export <out.csv|out.json>");
            return 0;
        }

        string cmd = args[0].ToLowerInvariant();
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

        switch (cmd)
        {
            case "fetch":
            {
                SourceFetcher fetcher = host.Services.GetRequiredService<SourceFetcher>();
                List<Source> sources = await db.GetSourcesAsync(cts.Token).ConfigureAwait(false);
                int total = 0;
                foreach (Source s in sources.Where(x => x.Enabled))
                {
                    try
                    {
                        IReadOnlyList<RawProxy> raw = await fetcher.FetchAsync(s, cts.Token).ConfigureAwait(false);
                        int inserted = await db.InsertRawProxiesAsync(raw, cts.Token).ConfigureAwait(false);
                        await db.UpsertSourceAsync(s, cts.Token).ConfigureAwait(false);
                        total += inserted;
                        Console.WriteLine($"[{s.Name}] fetched={raw.Count}, inserted={inserted}");
                    }
                    catch (Exception ex)
                    {
                        await db.UpsertSourceAsync(s, cts.Token).ConfigureAwait(false);
                        Console.Error.WriteLine($"[{s.Name}] error: {ex.Message}");
                    }
                }
                Console.WriteLine($"Total new proxies inserted: {total}");
                return 0;
            }
            case "validate":
            {
                Validator validator = host.Services.GetRequiredService<Validator>();
                Lifecycle lifecycle = host.Services.GetRequiredService<Lifecycle>();
                List<ProxyEntry> proxies = await db.GetProxiesAsync(null, 500, cts.Token).ConfigureAwait(false);
                int ready = 0;
                await Parallel.ForEachAsync(proxies, new ParallelOptions { MaxDegreeOfParallelism = 20, CancellationToken = cts.Token }, async (proxy, token) =>
                {
                    ValidationReport report = await validator.ValidateAsync(proxy, token).ConfigureAwait(false);
                    lifecycle.ApplyValidation(proxy, report);
                    await db.UpdateProxyAsync(proxy, token).ConfigureAwait(false);
                    if (proxy.State == ProxyState.Ready)
                    {
                        Interlocked.Increment(ref ready);
                    }
                }).ConfigureAwait(false);
                Console.WriteLine($"Validated {proxies.Count} proxies. Ready: {ready}");
                return 0;
            }
            case "run":
            {
                if (args.Length < 2 || !File.Exists(args[1]))
                {
                    Console.Error.WriteLine("Usage: run <flow.json> [count] [concurrency]");
                    return 1;
                }

                string json = await File.ReadAllTextAsync(args[1], cts.Token).ConfigureAwait(false);
                FlowTemplate flow = JsonSerializer.Deserialize<FlowTemplate>(json, FlowJson.Options)
                    ?? throw new InvalidOperationException("Invalid flow JSON.");
                int count = args.Length >= 3 && int.TryParse(args[2], out int c) ? c : 5;
                int concurrency = args.Length >= 4 && int.TryParse(args[3], out int cc) ? cc : 3;

                Orchestrator orchestrator = host.Services.GetRequiredService<Orchestrator>();
                EngineKind eng = flow.Engine.Equals("A", StringComparison.OrdinalIgnoreCase) ? EngineKind.A : EngineKind.B;
                RunSession session = await orchestrator.RunBatchAsync(flow, count, concurrency, eng, 1.0, cts.Token).ConfigureAwait(false);
                Console.WriteLine($"Run {session.Id} completed with status {session.Status}");
                return session.Status == RunStatus.Succeeded ? 0 : 2;
            }
            case "export":
            {
                string outPath = args.Length >= 2 ? args[1] : Path.Combine(AppSettings.DataDirectory, "export.csv");
                List<RunResult> results = await db.GetResultsAsync(null, 5000, cts.Token).ConfigureAwait(false);
                if (outPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    await Exporter.ExportJsonAsync(results, outPath, cts.Token).ConfigureAwait(false);
                }
                else
                {
                    await Exporter.ExportCsvAsync(results, outPath, cts.Token).ConfigureAwait(false);
                }
                Console.WriteLine($"Exported {results.Count} results to {outPath}");
                return 0;
            }
            default:
                Console.Error.WriteLine($"Unknown command: {cmd}");
                return 1;
        }
    }
}
