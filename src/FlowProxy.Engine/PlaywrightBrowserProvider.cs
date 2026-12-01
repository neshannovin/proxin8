using FlowProxy.Core.Models;
using FlowProxy.Core.Runner;
using Microsoft.Playwright;

namespace FlowProxy.Engine;

/// <summary>
/// Implements <see cref="IBrowserProvider"/> using <see cref="BrowserFactory"/> and <see cref="ContextFactory"/>.
/// </summary>
public sealed class PlaywrightBrowserProvider : IBrowserProvider
{
    private readonly BrowserFactory _browserFactory;
    private readonly Watchdog _watchdog;

    /// <summary>Initializes a new <see cref="PlaywrightBrowserProvider"/>.</summary>
    public PlaywrightBrowserProvider(BrowserFactory browserFactory, Watchdog watchdog)
    {
        _browserFactory = browserFactory;
        _watchdog = watchdog;
    }

    /// <inheritdoc />
    public async Task<IBrowserSession> CreateSessionAsync(
        ProxyEntry? proxy,
        Profile profile,
        EngineKind engine,
        bool headless,
        CancellationToken ct = default)
    {
        IBrowser browser = await _browserFactory.GetBrowserAsync(engine, headless, ct).ConfigureAwait(false);
        IBrowserContext context = await ContextFactory.CreateContextAsync(browser, proxy, profile, engine).ConfigureAwait(false);
        return new PlaywrightBrowserSession(context);
    }

    /// <inheritdoc />
    public async Task<string?> PickSelectorAsync(string url, CancellationToken ct = default)
    {
        IBrowser browser = await _browserFactory.GetBrowserAsync(EngineKind.A, headless: false, ct).ConfigureAwait(false);
        IBrowserContext context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            IgnoreHTTPSErrors = true
        }).ConfigureAwait(false);

        try
        {
            IPage page = await context.NewPageAsync().ConfigureAwait(false);
            var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            using CancellationTokenRegistration reg = ct.Register(() => tcs.TrySetCanceled(ct));
            page.Close += (_, _) => tcs.TrySetResult(null);

            await page.ExposeFunctionAsync("__fpPickedSelector", (string selector) =>
            {
                tcs.TrySetResult(selector);
            }).ConfigureAwait(false);

            await page.AddInitScriptAsync("""
                (() => {
                    window.addEventListener('DOMContentLoaded', () => {
                        const banner = document.createElement('div');
                        banner.id = '__fp_picker_banner';
                        banner.dir = 'rtl';
                        banner.style.cssText = 'position:fixed;top:12px;left:50%;transform:translateX(-50%);z-index:2147483647;background:#0f172a;color:#f8fafc;padding:10px 20px;border-radius:10px;font-family:Tahoma,Segoe UI,sans-serif;font-size:13px;box-shadow:0 10px 25px rgba(0,0,0,0.35);border:1px solid #3b82f6;pointer-events:none;';
                        banner.textContent = 'حالت انتخابگر فعال است — موس را روی دکمه یا لینک مورد نظر ببرید و کلیک کنید';
                        document.body.appendChild(banner);

                        let lastEl = null;
                        document.addEventListener('mouseover', (e) => {
                            if (e.target && e.target.id === '__fp_picker_banner') return;
                            if (lastEl) lastEl.style.outline = '';
                            lastEl = e.target;
                            if (lastEl && lastEl.style) lastEl.style.outline = '3px solid #3b82f6';
                        }, true);

                        document.addEventListener('click', (e) => {
                            if (e.target && e.target.id === '__fp_picker_banner') return;
                            e.preventDefault();
                            e.stopPropagation();
                            const el = e.target;
                            let sel = '';
                            if (el.id) {
                                sel = '#' + CSS.escape(el.id);
                            } else if (el.getAttribute && el.getAttribute('data-testid')) {
                                sel = `[data-testid="${el.getAttribute('data-testid')}"]`;
                            } else {
                                const parts = [];
                                let cur = el;
                                while (cur && cur.nodeType === 1 && cur.tagName.toLowerCase() !== 'html' && parts.length < 5) {
                                    let part = cur.tagName.toLowerCase();
                                    if (cur.parentElement) {
                                        const siblings = Array.from(cur.parentElement.children).filter(c => c.tagName === cur.tagName);
                                        if (siblings.length > 1) {
                                            part += `:nth-of-type(${siblings.indexOf(cur) + 1})`;
                                        }
                                    }
                                    parts.unshift(part);
                                    cur = cur.parentElement;
                                }
                                sel = parts.join(' > ');
                            }
                            window.__fpPickedSelector(sel);
                        }, true);
                    });
                })();
                """).ConfigureAwait(false);

            await page.GotoAsync(url, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded }).ConfigureAwait(false);
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            await context.CloseAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task NotifyRunCompletedAsync(CancellationToken ct = default)
    {
        if (_watchdog.ShouldRecycleBrowser())
        {
            await _browserFactory.RecycleAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _browserFactory.DisposeAsync();

    private sealed class PlaywrightBrowserSession(IBrowserContext context) : IBrowserSession
    {
        public IBrowserContext Context { get; } = context;

        public ValueTask DisposeAsync() => Context.CloseAsync().AsValueTask();
    }
}

internal static class TaskExtensions
{
    public static ValueTask AsValueTask(this Task task) => new(task);
}
