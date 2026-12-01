using FlowProxy.Core.Models;
using Microsoft.Playwright;

namespace FlowProxy.Core.Runner;

/// <summary>
/// Isolated browser session bound to a single proxy and deterministic identity profile.
/// </summary>
public interface IBrowserSession : IAsyncDisposable
{
    /// <summary>Isolated Playwright browser context.</summary>
    IBrowserContext Context { get; }
}

/// <summary>
/// Provides isolated browser sessions and manages browser recycling.
/// </summary>
public interface IBrowserProvider : IAsyncDisposable
{
    /// <summary>Creates a new isolated browser session for a proxy and profile.</summary>
    Task<IBrowserSession> CreateSessionAsync(
        ProxyEntry? proxy,
        Profile profile,
        EngineKind engine,
        bool headless,
        CancellationToken ct = default);

    /// <summary>Opens an interactive Chromium window for picking an element selector.</summary>
    Task<string?> PickSelectorAsync(string url, CancellationToken ct = default);

    /// <summary>Signals that a run completed so the provider can recycle the browser every N runs.</summary>
    Task NotifyRunCompletedAsync(CancellationToken ct = default);
}
