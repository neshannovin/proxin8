using System.Diagnostics;
using FlowProxy.Core.Config;
using FlowProxy.Core.Flow;
using FlowProxy.Core.Identity;
using FlowProxy.Core.Models;
using FlowProxy.Core.Report;
using Microsoft.Extensions.Logging;

namespace FlowProxy.Core.Runner;

/// <summary>
/// Executes a single isolated flow run for a specific proxy.
/// </summary>
public sealed class Worker
{
    private readonly AppSettings _settings;
    private readonly ProfileFactory _profileFactory;
    private readonly FlowEngine _flowEngine;
    private readonly IBrowserProvider _browserProvider;
    private readonly ScreenshotStore _screenshotStore;
    private readonly Watchdog _watchdog;
    private readonly ILogger<Worker> _logger;

    /// <summary>Initializes a new <see cref="Worker"/>.</summary>
    public Worker(
        AppSettings settings,
        ProfileFactory profileFactory,
        FlowEngine flowEngine,
        IBrowserProvider browserProvider,
        ScreenshotStore screenshotStore,
        Watchdog watchdog,
        ILogger<Worker> logger)
    {
        _settings = settings;
        _profileFactory = profileFactory;
        _flowEngine = flowEngine;
        _browserProvider = browserProvider;
        _screenshotStore = screenshotStore;
        _watchdog = watchdog;
        _logger = logger;
    }

    /// <summary>Runs the flow once using the provided proxy and returns the <see cref="RunResult"/>.</summary>
    public async Task<RunResult> ExecuteAsync(
        long runId,
        ProxyEntry proxy,
        FlowTemplate flow,
        EngineKind engine,
        double behaviourIntensity,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var geo = new GeoInfo
        {
            CountryCode = proxy.Country,
            City = proxy.City,
            Timezone = proxy.Timezone,
            Asn = proxy.Asn,
            AsnType = proxy.AsnType
        };

        Profile profile = _profileFactory.Create(proxy, geo);
        int totalCeilingMs = flow.Stages.Where(s => s.Enabled).Sum(s => s.TimeoutMs + s.MaxWaitMs) + 30_000;
        using CancellationTokenSource ceilingCts = _watchdog.CreateRunCeilingToken(TimeSpan.FromMilliseconds(totalCeilingMs), ct);

        var runResult = new RunResult
        {
            RunId = runId,
            ProxyId = proxy.Id,
            ProxyUri = proxy.Uri,
            Country = proxy.Country,
            AsnType = proxy.AsnType,
            LatencyMs = proxy.LatencyMs,
            Engine = engine,
            Timestamp = DateTimeOffset.UtcNow
        };

        try
        {
            await using IBrowserSession session = await _browserProvider
                .CreateSessionAsync(proxy, profile, engine, _settings.Headless, ceilingCts.Token)
                .ConfigureAwait(false);

            FlowExecutionResult execResult = await _flowEngine.ExecuteAsync(
                session.Context,
                flow,
                profile,
                behaviourIntensity,
                _settings.CaptureScreenshots
                    ? (page, stageNum, token) => _screenshotStore.CaptureAsync(page, runId, proxy.Id, stageNum, token)
                    : null,
                ceilingCts.Token).ConfigureAwait(false);

            sw.Stop();
            runResult.StageReached = execResult.StageReached;
            runResult.Status = execResult.Succeeded ? RunStatus.Succeeded : RunStatus.Failed;
            runResult.ErrorClass = execResult.ErrorClass;
            runResult.ErrorMessage = execResult.ErrorMessage;
            runResult.DurationMs = sw.ElapsedMilliseconds;
            runResult.Screenshots = string.Join(';', execResult.Screenshots);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            sw.Stop();
            runResult.Status = RunStatus.Cancelled;
            runResult.ErrorClass = ErrorClass.None;
            runResult.ErrorMessage = "Run cancelled.";
            runResult.DurationMs = sw.ElapsedMilliseconds;
        }
        catch (Exception ex)
        {
            sw.Stop();
            runResult.Status = RunStatus.Failed;
            runResult.ErrorClass = FlowEngine.ClassifyException(ex);
            runResult.ErrorMessage = ex.Message;
            runResult.DurationMs = sw.ElapsedMilliseconds;
            _logger.LogWarning(ex, "Worker failed for proxy {Proxy}", proxy.Uri);
        }
        finally
        {
            await _browserProvider.NotifyRunCompletedAsync(CancellationToken.None).ConfigureAwait(false);
        }

        return runResult;
    }
}
