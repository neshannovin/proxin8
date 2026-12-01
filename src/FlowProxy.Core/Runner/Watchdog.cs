using System.Diagnostics;
using FlowProxy.Core.Config;
using Microsoft.Extensions.Logging;

namespace FlowProxy.Core.Runner;

/// <summary>
/// Monitors worker duration ceilings, process memory caps, and browser recycle intervals.
/// </summary>
public sealed class Watchdog
{
    private readonly AppSettings _settings;
    private readonly ILogger<Watchdog> _logger;
    private int _runsSinceRecycle;

    /// <summary>Initializes a new <see cref="Watchdog"/>.</summary>
    public Watchdog(AppSettings settings, ILogger<Watchdog> logger)
    {
        _settings = settings;
        _logger = logger;
    }

    /// <summary>Creates a cancellation token source bounded by the total stage timeout ceiling.</summary>
    public CancellationTokenSource CreateRunCeilingToken(TimeSpan ceiling, CancellationToken parentCt)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(parentCt);
        cts.CancelAfter(ceiling);
        return cts;
    }

    /// <summary>Checks whether the current process working set exceeds the configured memory cap.</summary>
    public bool IsMemoryCapExceeded()
    {
        using Process proc = Process.GetCurrentProcess();
        long workingSetMb = proc.WorkingSet64 / (1024 * 1024);
        if (workingSetMb > _settings.WorkerMemoryCapMb * 2L)
        {
            _logger.LogWarning("Process working set {WorkingSetMb} MB exceeded watchdog threshold.", workingSetMb);
            return true;
        }
        return false;
    }

    /// <summary>Increments the run counter and returns true if the browser should be recycled.</summary>
    public bool ShouldRecycleBrowser()
    {
        int count = Interlocked.Increment(ref _runsSinceRecycle);
        if (count >= _settings.BrowserRecycleAfterRuns)
        {
            Interlocked.Exchange(ref _runsSinceRecycle, 0);
            return true;
        }
        return false;
    }
}
