using System.Collections.Concurrent;
using FlowProxy.Core.Behaviour;
using FlowProxy.Core.Config;
using FlowProxy.Core.Data;
using FlowProxy.Core.Events;
using FlowProxy.Core.Flow;
using FlowProxy.Core.Models;
using FlowProxy.Core.Pool;
using Microsoft.Extensions.Logging;

namespace FlowProxy.Core.Runner;

/// <summary>
/// Coordinates concurrent flow execution with per-host semaphores, proxy leasing, retry policies, pause/resume, and reporting.
/// </summary>
public sealed class Orchestrator
{
    private readonly Db _db;
    private readonly AppSettings _settings;
    private readonly Lifecycle _lifecycle;
    private readonly Worker _worker;
    private readonly EventBus _eventBus;
    private readonly ILogger<Orchestrator> _logger;

    private readonly SemaphoreSlim _leaseLock = new(1, 1);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _hostSemaphores = new(StringComparer.OrdinalIgnoreCase);
    private readonly ManualResetEventSlim _pauseGate = new(initialState: true);

    /// <summary>Initializes a new <see cref="Orchestrator"/>.</summary>
    public Orchestrator(
        Db db,
        AppSettings settings,
        Lifecycle lifecycle,
        Worker worker,
        EventBus eventBus,
        ILogger<Orchestrator> logger)
    {
        _db = db;
        _settings = settings;
        _lifecycle = lifecycle;
        _worker = worker;
        _eventBus = eventBus;
        _logger = logger;
    }

    /// <summary>Pauses dispatching new workers.</summary>
    public void Pause() => _pauseGate.Reset();

    /// <summary>Resumes dispatching workers.</summary>
    public void Resume() => _pauseGate.Set();

    /// <summary>Whether the orchestrator is currently paused.</summary>
    public bool IsPaused => !_pauseGate.IsSet;

    /// <summary>Executes a batch of <paramref name="requestedRuns"/> against <paramref name="flow"/>.</summary>
    public async Task<RunSession> RunBatchAsync(
        FlowTemplate flow,
        int requestedRuns,
        int concurrency,
        EngineKind engine,
        double behaviourIntensity,
        CancellationToken ct = default)
    {
        IReadOnlyList<string> validationErrors = flow.Validate();
        if (validationErrors.Count > 0)
        {
            throw new InvalidOperationException("Flow validation failed: " + string.Join("; ", validationErrors));
        }

        int effectiveConcurrency = Math.Clamp(concurrency, 1, Math.Max(1, _settings.GlobalConcurrency));
        var session = new RunSession
        {
            FlowName = flow.Name,
            Engine = engine,
            RequestedCount = requestedRuns,
            StartedAt = DateTimeOffset.UtcNow,
            Status = RunStatus.Running
        };
        await _db.CreateRunAsync(session, ct).ConfigureAwait(false);

        using var globalSem = new SemaphoreSlim(effectiveConcurrency, effectiveConcurrency);
        string targetHost = ExtractHost(flow.Stages.First(s => s.Enabled).Url);
        SemaphoreSlim hostSem = _hostSemaphores.GetOrAdd(
            targetHost,
            _ => new SemaphoreSlim(_settings.PerHostConcurrency, _settings.PerHostConcurrency));

        int completed = 0;
        int succeeded = 0;
        int failed = 0;
        int active = 0;
        var rng = new Random(Environment.TickCount);

        var tasks = new List<Task>();
        for (int i = 0; i < requestedRuns; i++)
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            // Wait if paused
            while (!_pauseGate.IsSet)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(150, ct).ConfigureAwait(false);
            }

            // Poisson pacing between dispatches
            if (i > 0)
            {
                int delayMs = Pacing.NextPoissonDelayMs(350, rng);
                await Task.Delay(delayMs, ct).ConfigureAwait(false);
            }

            await globalSem.WaitAsync(ct).ConfigureAwait(false);
            await hostSem.WaitAsync(ct).ConfigureAwait(false);

            tasks.Add(Task.Run(async () =>
            {
                Interlocked.Increment(ref active);
                try
                {
                    RunResult? finalResult = await ExecuteWithRetryAsync(session.Id, flow, engine, behaviourIntensity, ct).ConfigureAwait(false);
                    if (finalResult is not null)
                    {
                        await _db.InsertResultAsync(finalResult, CancellationToken.None).ConfigureAwait(false);
                        _eventBus.Publish(new RunResultRecordedEvent(finalResult));
                        if (finalResult.Status == RunStatus.Succeeded)
                        {
                            Interlocked.Increment(ref succeeded);
                        }
                        else
                        {
                            Interlocked.Increment(ref failed);
                        }
                    }
                    else
                    {
                        Interlocked.Increment(ref failed);
                    }
                }
                finally
                {
                    int comp = Interlocked.Increment(ref completed);
                    int act = Interlocked.Decrement(ref active);
                    hostSem.Release();
                    globalSem.Release();
                    _eventBus.Publish(new RunProgressEvent(session.Id, comp, requestedRuns, succeeded, failed, act));
                }
            }, CancellationToken.None));
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);

        session.Status = ct.IsCancellationRequested ? RunStatus.Cancelled : RunStatus.Succeeded;
        session.CompletedAt = DateTimeOffset.UtcNow;
        await _db.CompleteRunAsync(session.Id, session.Status, CancellationToken.None).ConfigureAwait(false);
        _eventBus.Publish(new RunCompletedEvent(session.Id, succeeded, failed));
        _logger.LogInformation("Run {RunId} finished: succeeded={Succeeded}, failed={Failed}", session.Id, succeeded, failed);
        return session;
    }

    private async Task<RunResult?> ExecuteWithRetryAsync(
        long runId,
        FlowTemplate flow,
        EngineKind engine,
        double behaviourIntensity,
        CancellationToken ct)
    {
        int networkRetries = 0;
        int selectorRetries = 0;
        ProxyEntry? currentProxy = await LeaseBestReadyProxyAsync(ct).ConfigureAwait(false);
        if (currentProxy is null)
        {
            return new RunResult
            {
                RunId = runId,
                ProxyUri = "none",
                Engine = engine,
                Status = RunStatus.Failed,
                ErrorClass = ErrorClass.NetTimeout,
                ErrorMessage = "No ready proxies available in pool.",
                Timestamp = DateTimeOffset.UtcNow
            };
        }

        while (true)
        {
            RunResult result = await _worker.ExecuteAsync(runId, currentProxy, flow, engine, behaviourIntensity, ct).ConfigureAwait(false);

            _lifecycle.RecordOutcome(currentProxy, result.Status, result.ErrorClass);
            await _db.UpdateProxyAsync(currentProxy, CancellationToken.None).ConfigureAwait(false);

            if (result.Status is RunStatus.Succeeded or RunStatus.Cancelled)
            {
                return result;
            }

            RetryDecision decision = RetryPolicy.Evaluate(result.ErrorClass, networkRetries, selectorRetries, _settings);
            if (!decision.ShouldRetry || ct.IsCancellationRequested)
            {
                return result;
            }

            if (decision.UseFreshProxy)
            {
                networkRetries++;
                ProxyEntry? nextProxy = await LeaseBestReadyProxyAsync(ct).ConfigureAwait(false);
                if (nextProxy is null)
                {
                    return result;
                }
                currentProxy = nextProxy;
            }
            else
            {
                selectorRetries++;
            }
        }
    }

    private async Task<ProxyEntry?> LeaseBestReadyProxyAsync(CancellationToken ct)
    {
        await _leaseLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Release expired cooldowns first
            List<ProxyEntry> cooling = await _db.GetProxiesAsync(ProxyState.Cooling, 5000, ct).ConfigureAwait(false);
            foreach (ProxyEntry c in cooling)
            {
                if (_lifecycle.TryReleaseCooldown(c))
                {
                    await _db.UpdateProxyAsync(c, ct).ConfigureAwait(false);
                }
            }

            List<ProxyEntry> ready = await _db.GetProxiesAsync(ProxyState.Ready, 5000, ct).ConfigureAwait(false);
            if (ready.Count < _settings.PoolCollapseThreshold)
            {
                _eventBus.Publish(new PoolCollapsedEvent(ready.Count, _settings.PoolCollapseThreshold));
            }

            ProxyEntry? best = ready.FirstOrDefault();
            if (best is null)
            {
                return null;
            }

            _lifecycle.MarkLeased(best);
            await _db.UpdateProxyAsync(best, ct).ConfigureAwait(false);
            return best;
        }
        finally
        {
            _leaseLock.Release();
        }
    }

    private static string ExtractHost(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && !string.IsNullOrEmpty(uri.Host))
        {
            return uri.Host;
        }
        return "default";
    }
}
