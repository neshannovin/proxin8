using FlowProxy.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;

namespace FlowProxy.Engine;

/// <summary>
/// Manages Playwright initialization and Chromium browser lifecycle with offline bundled browser path resolution.
/// </summary>
public sealed class BrowserFactory : IAsyncDisposable
{
    private readonly ILogger<BrowserFactory> _logger;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private IPlaywright? _playwright;
    private IBrowser? _headlessBrowser;
    private IBrowser? _headfulBrowser;
    private int _disposed;

    /// <summary>Initializes a new <see cref="BrowserFactory"/>.</summary>
    public BrowserFactory(ILogger<BrowserFactory> logger)
    {
        _logger = logger;
        EnsureOfflineBrowserPath();
    }

    /// <summary>Resolves PLAYWRIGHT_BROWSERS_PATH to the bundled browsers directory if present.</summary>
    public static void EnsureOfflineBrowserPath()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PLAYWRIGHT_BROWSERS_PATH")))
        {
            return;
        }

        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        [
            Path.Combine(baseDir, "browsers"),
            Path.Combine(baseDir, "resources", "browsers")
        ];

        foreach (string dir in candidates)
        {
            if (Directory.Exists(dir))
            {
                Environment.SetEnvironmentVariable("PLAYWRIGHT_BROWSERS_PATH", dir);
                return;
            }
        }
    }

    /// <summary>Gets or launches a shared Chromium browser instance for isolated contexts.</summary>
    public async Task<IBrowser> GetBrowserAsync(EngineKind engine, bool headless, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        await _initLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _playwright ??= await Microsoft.Playwright.Playwright.CreateAsync().ConfigureAwait(false);

            IBrowser? current = headless ? _headlessBrowser : _headfulBrowser;
            if (current is { IsConnected: true })
            {
                return current;
            }

            var args = new List<string>
            {
                "--disable-blink-features=AutomationControlled",
                "--no-first-run",
                "--no-default-browser-check"
            };

            if (engine == EngineKind.B)
            {
                args.Add("--disable-background-timer-throttling");
                args.Add("--disable-renderer-backgrounding");
            }

            IBrowser launched = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Headless = headless,
                Args = args
            }).ConfigureAwait(false);

            if (headless)
            {
                _headlessBrowser = launched;
            }
            else
            {
                _headfulBrowser = launched;
            }

            _logger.LogInformation("Launched Chromium browser (headless={Headless}, engine={Engine})", headless, engine);
            return launched;
        }
        finally
        {
            _initLock.Release();
        }
    }

    /// <summary>Recycles active browser instances to prevent memory growth.</summary>
    public async Task RecycleAsync(CancellationToken ct = default)
    {
        if (_disposed != 0)
        {
            return;
        }

        await _initLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await CloseBrowsersCoreAsync().ConfigureAwait(false);
            _logger.LogInformation("Recycled Chromium browser instances.");
        }
        finally
        {
            _initLock.Release();
        }
    }

    private async Task CloseBrowsersCoreAsync()
    {
        if (_headlessBrowser is not null)
        {
            await _headlessBrowser.CloseAsync().ConfigureAwait(false);
            _headlessBrowser = null;
        }
        if (_headfulBrowser is not null)
        {
            await _headfulBrowser.CloseAsync().ConfigureAwait(false);
            _headfulBrowser = null;
        }
    }

    /// <summary>Disposes browser instances and Playwright idempotently.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _initLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await CloseBrowsersCoreAsync().ConfigureAwait(false);
            _playwright?.Dispose();
        }
        finally
        {
            _initLock.Release();
            _initLock.Dispose();
        }
    }
}
