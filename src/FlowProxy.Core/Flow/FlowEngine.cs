using FlowProxy.Core.Behaviour;
using FlowProxy.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;

namespace FlowProxy.Core.Flow;

/// <summary>
/// Outcome of executing a multi-stage flow in one browser context.
/// </summary>
public sealed class FlowExecutionResult
{
    /// <summary>Whether the final enabled stage completed successfully.</summary>
    public bool Succeeded { get; set; }

    /// <summary>1-based index of the highest stage reached.</summary>
    public int StageReached { get; set; }

    /// <summary>Classified error if failed.</summary>
    public ErrorClass ErrorClass { get; set; } = ErrorClass.None;

    /// <summary>Error detail message.</summary>
    public string? ErrorMessage { get; set; }

    /// <summary>Extracted values keyed by step value/selector.</summary>
    public Dictionary<string, string> Extracted { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Captured screenshot paths.</summary>
    public List<string> Screenshots { get; } = [];
}

/// <summary>
/// Executes multi-stage flows sequentially inside one isolated browser context.
/// </summary>
public sealed class FlowEngine
{
    private static readonly string[] BlockKeywords =
    [
        "access denied",
        "attention required",
        "you have been blocked",
        "just a moment...",
        "verify you are human",
        "ddos protection",
        "too many requests"
    ];

    private readonly ILogger<FlowEngine> _logger;

    /// <summary>Initializes a new <see cref="FlowEngine"/>.</summary>
    public FlowEngine(ILogger<FlowEngine> logger)
    {
        _logger = logger;
    }

    /// <summary>Executes all enabled stages of <paramref name="template"/> sequentially.</summary>
    public async Task<FlowExecutionResult> ExecuteAsync(
        IBrowserContext context,
        FlowTemplate template,
        Profile profile,
        double behaviourIntensity,
        Func<IPage, int, CancellationToken, Task<string?>>? captureScreenshotAsync,
        CancellationToken ct = default)
    {
        var result = new FlowExecutionResult();
        var humanizer = new Humanizer(profile.Seed, behaviourIntensity);
        var rng = new Random(profile.Seed ^ 0x5A17);

        List<FlowStage> enabledStages = template.Stages.Where(s => s.Enabled).ToList();
        if (enabledStages.Count == 0)
        {
            result.ErrorClass = ErrorClass.StageAbort;
            result.ErrorMessage = "No enabled stages in flow.";
            return result;
        }

        IPage page = context.Pages.Count > 0 ? context.Pages[0] : await context.NewPageAsync().ConfigureAwait(false);

        for (int i = 0; i < enabledStages.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            FlowStage stage = enabledStages[i];
            int stageNum = i + 1;
            result.StageReached = stageNum;

            try
            {
                // Navigate if URL is specified
                if (!string.IsNullOrWhiteSpace(stage.Url))
                {
                    string targetUrl = stage.Url;
                    if (stage.RelativeToPrevious && Uri.TryCreate(page.Url, UriKind.Absolute, out Uri? baseUri) &&
                        Uri.TryCreate(baseUri, stage.Url, out Uri? resolved))
                    {
                        targetUrl = resolved.ToString();
                    }

                    IResponse? navResponse = await page.GotoAsync(targetUrl, new PageGotoOptions
                    {
                        WaitUntil = WaitUntilState.DOMContentLoaded,
                        Timeout = stage.TimeoutMs
                    }).ConfigureAwait(false);

                    if (navResponse is not null && navResponse.Status is 403 or 429 or 503)
                    {
                        throw new FlowBlockedException(ErrorClass.BlockPage, $"HTTP {navResponse.Status} block status on stage {stageNum}.");
                    }
                }

                // Wait floor + dwell
                int floorWait = rng.Next(Math.Max(0, stage.MinWaitMs), Math.Max(stage.MinWaitMs, stage.MaxWaitMs) + 1);
                if (floorWait > 0)
                {
                    await Task.Delay(floorWait, ct).ConfigureAwait(false);
                }

                await CheckForBlockOrChallengeAsync(page).ConfigureAwait(false);

                if (stage.PreScroll.Enabled && stage.PreScroll.MaxMoves > 0)
                {
                    int moves = rng.Next(stage.PreScroll.MinMoves, stage.PreScroll.MaxMoves + 1);
                    await humanizer.ScrollAsync(page, moves, ct).ConfigureAwait(false);
                }

                await humanizer.HoverLinkAsync(page, ct).ConfigureAwait(false);
                await humanizer.DwellAsync(page, ct).ConfigureAwait(false);

                // Execute steps
                foreach (FlowStep step in stage.Steps)
                {
                    ct.ThrowIfCancellationRequested();
                    int pageCountBefore = context.Pages.Count;

                    try
                    {
                        await ExecuteStepAsync(page, step, humanizer, stage.TimeoutMs, result.Extracted, ct).ConfigureAwait(false);
                    }
                    catch when (step.Optional)
                    {
                        _logger.LogDebug("Optional step {Type} skipped on stage {Stage}", step.Type, stageNum);
                    }

                    // Attach to newest page if a click opened a new tab/window
                    if (context.Pages.Count > pageCountBefore)
                    {
                        page = context.Pages[^1];
                        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded, new PageWaitForLoadStateOptions { Timeout = stage.TimeoutMs }).ConfigureAwait(false);
                    }

                    await humanizer.MicroIdleAsync(ct).ConfigureAwait(false);
                }

                await CheckForBlockOrChallengeAsync(page).ConfigureAwait(false);

                if (captureScreenshotAsync is not null)
                {
                    string? shot = await captureScreenshotAsync(page, stageNum, ct).ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(shot))
                    {
                        result.Screenshots.Add(shot);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ErrorClass cls = ClassifyException(ex);
                _logger.LogWarning(ex, "Stage {Stage} failed with {ErrorClass}", stageNum, cls);

                if (stage.OnFail.Equals("skipStage", StringComparison.OrdinalIgnoreCase) && i < enabledStages.Count - 1)
                {
                    continue;
                }

                if (stage.OnFail.Equals("continue", StringComparison.OrdinalIgnoreCase))
                {
                    if (i == enabledStages.Count - 1)
                    {
                        result.Succeeded = true;
                        return result;
                    }
                    continue;
                }

                result.Succeeded = false;
                result.ErrorClass = cls;
                result.ErrorMessage = ex.Message;
                return result;
            }
        }

        result.Succeeded = true;
        return result;
    }

    private static async Task ExecuteStepAsync(
        IPage page,
        FlowStep step,
        Humanizer humanizer,
        int stageTimeoutMs,
        Dictionary<string, string> extracted,
        CancellationToken ct)
    {
        int timeout = step.TimeoutMs ?? stageTimeoutMs;
        string type = step.Type.ToLowerInvariant();

        switch (type)
        {
            case "click":
            {
                ILocator loc = await SelectorResolver.ResolveVisibleEnabledAsync(page, step.Selectors, timeout, ct).ConfigureAwait(false);
                LocatorBoundingBoxResult? box = await loc.BoundingBoxAsync().ConfigureAwait(false);
                if (box is not null)
                {
                    await humanizer.MoveMouseAsync(page, box.X + box.Width / 2.0, box.Y + box.Height / 2.0, ct).ConfigureAwait(false);
                }
                await loc.ClickAsync(new LocatorClickOptions { Timeout = timeout }).ConfigureAwait(false);
                break;
            }
            case "type":
            {
                ILocator loc = await SelectorResolver.ResolveVisibleEnabledAsync(page, step.Selectors, timeout, ct).ConfigureAwait(false);
                await humanizer.TypeAsync(loc, step.Text ?? string.Empty, ct).ConfigureAwait(false);
                break;
            }
            case "hover":
            {
                ILocator loc = await SelectorResolver.ResolveVisibleEnabledAsync(page, step.Selectors, timeout, ct).ConfigureAwait(false);
                LocatorBoundingBoxResult? box = await loc.BoundingBoxAsync().ConfigureAwait(false);
                if (box is not null)
                {
                    await humanizer.MoveMouseAsync(page, box.X + box.Width / 2.0, box.Y + box.Height / 2.0, ct).ConfigureAwait(false);
                }
                await loc.HoverAsync(new LocatorHoverOptions { Timeout = timeout }).ConfigureAwait(false);
                break;
            }
            case "wait":
            {
                int ms = step.TimeoutMs ?? 1000;
                await Task.Delay(ms, ct).ConfigureAwait(false);
                break;
            }
            case "waitfor":
            {
                await SelectorResolver.ResolveVisibleEnabledAsync(page, step.Selectors, timeout, ct).ConfigureAwait(false);
                break;
            }
            case "waitgone":
            {
                await SelectorResolver.WaitGoneAsync(page, step.Selectors, timeout, ct).ConfigureAwait(false);
                break;
            }
            case "scroll":
            {
                int moves = int.TryParse(step.Value, out int parsed) ? Math.Clamp(parsed, 1, 10) : 2;
                await humanizer.ScrollAsync(page, moves, ct).ConfigureAwait(false);
                break;
            }
            case "extract":
            {
                ILocator loc = await SelectorResolver.ResolveVisibleEnabledAsync(page, step.Selectors, timeout, ct).ConfigureAwait(false);
                string val = string.IsNullOrWhiteSpace(step.Value)
                    ? await loc.InnerTextAsync(new LocatorInnerTextOptions { Timeout = timeout }).ConfigureAwait(false)
                    : (await loc.GetAttributeAsync(step.Value, new LocatorGetAttributeOptions { Timeout = timeout }).ConfigureAwait(false)) ?? string.Empty;
                extracted[step.Text ?? step.Selectors[0]] = val;
                break;
            }
            case "assert":
            {
                ILocator loc = await SelectorResolver.ResolveVisibleEnabledAsync(page, step.Selectors, timeout, ct).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(step.Text))
                {
                    string actual = await loc.InnerTextAsync(new LocatorInnerTextOptions { Timeout = timeout }).ConfigureAwait(false);
                    if (!actual.Contains(step.Text, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new FlowAssertionException($"Expected text '{step.Text}' not found in '{actual}'.");
                    }
                }
                break;
            }
        }
    }

    private static async Task CheckForBlockOrChallengeAsync(IPage page)
    {
        try
        {
            string title = (await page.TitleAsync().ConfigureAwait(false)).ToLowerInvariant();
            string snippet = (await page.EvaluateAsync<string>("() => (document.body && document.body.innerText) ? document.body.innerText.slice(0, 1500) : ''")
                .ConfigureAwait(false)).ToLowerInvariant();

            foreach (string kw in BlockKeywords)
            {
                if (title.Contains(kw, StringComparison.Ordinal) || snippet.Contains(kw, StringComparison.Ordinal))
                {
                    ErrorClass cls = kw.Contains("moment", StringComparison.Ordinal) || kw.Contains("human", StringComparison.Ordinal)
                        ? ErrorClass.Challenge
                        : ErrorClass.BlockPage;
                    throw new FlowBlockedException(cls, $"Detected {cls} via keyword '{kw}'.");
                }
            }

            int challengeFrames = await page.Locator("iframe[src*='captcha'], iframe[src*='challenges.cloudflare'], iframe[src*='turnstile']").CountAsync().ConfigureAwait(false);
            if (challengeFrames > 0)
            {
                throw new FlowBlockedException(ErrorClass.Challenge, "Challenge iframe detected.");
            }
        }
        catch (FlowBlockedException)
        {
            throw;
        }
        catch
        {
            // Ignore evaluation errors during navigation transitions
        }
    }

    /// <summary>Classifies Playwright/network exceptions into <see cref="ErrorClass"/>.</summary>
    public static ErrorClass ClassifyException(Exception ex)
    {
        if (ex is FlowBlockedException fbe)
        {
            return fbe.ErrorClass;
        }

        if (ex is FlowAssertionException)
        {
            return ErrorClass.StageAbort;
        }

        string msg = ex.Message.ToLowerInvariant();
        if (msg.Contains("err_proxy_auth") || msg.Contains("407"))
        {
            return ErrorClass.ProxyAuth;
        }
        if (msg.Contains("err_name_not_resolved") || msg.Contains("dns"))
        {
            return ErrorClass.DnsFail;
        }
        if (msg.Contains("err_connection_reset") || msg.Contains("err_connection_closed") || msg.Contains("socket"))
        {
            return ErrorClass.NetReset;
        }
        if (msg.Contains("err_timed_out") || msg.Contains("err_proxy_connection_failed"))
        {
            return ErrorClass.NetTimeout;
        }
        if (msg.Contains("intercepts pointer events"))
        {
            return ErrorClass.ClickIntercepted;
        }
        if (msg.Contains("selector cascade timed out") || msg.Contains("waiting for locator"))
        {
            return ErrorClass.SelectorNotFound;
        }
        if (ex is TimeoutException || msg.Contains("timeout"))
        {
            return ErrorClass.NavTimeout;
        }
        if (msg.Contains("target closed") || msg.Contains("browser has been closed") || msg.Contains("crash"))
        {
            return ErrorClass.Crash;
        }
        return ErrorClass.StageAbort;
    }
}

/// <summary>Exception thrown when a block page or bot challenge is detected.</summary>
public sealed class FlowBlockedException(ErrorClass errorClass, string message) : Exception(message)
{
    /// <summary>Classified block error.</summary>
    public ErrorClass ErrorClass { get; } = errorClass;
}

/// <summary>Exception thrown when an assert step fails.</summary>
public sealed class FlowAssertionException(string message) : Exception(message);
