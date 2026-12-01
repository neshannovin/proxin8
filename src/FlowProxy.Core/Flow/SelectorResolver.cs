using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace FlowProxy.Core.Flow;

/// <summary>
/// Resolves cascading selectors (CSS, XPath, role+name, text, nth-of-type) by polling until visible and enabled.
/// </summary>
public static partial class SelectorResolver
{
    [GeneratedRegex(@"^role=(?<role>[a-zA-Z]+)(?:\[name=[""'](?<name>.+?)[""']\])?$", RegexOptions.Compiled)]
    private static partial Regex RoleRegex();

    /// <summary>
    /// Converts a selector expression into a Playwright <see cref="ILocator"/>.
    /// Supports CSS, XPath (// or xpath=), role+name (role=button[name="..."]), text=..., and nth-of-type.
    /// </summary>
    public static ILocator BuildLocator(IPage page, string selector)
    {
        string s = selector.Trim();

        if (s.StartsWith("//", StringComparison.Ordinal) || s.StartsWith("(", StringComparison.Ordinal) && s.Contains("//", StringComparison.Ordinal))
        {
            return page.Locator($"xpath={s}").First;
        }

        if (s.StartsWith("xpath=", StringComparison.OrdinalIgnoreCase))
        {
            return page.Locator(s).First;
        }

        Match roleMatch = RoleRegex().Match(s);
        if (roleMatch.Success && Enum.TryParse<AriaRole>(roleMatch.Groups["role"].Value, true, out AriaRole ariaRole))
        {
            string name = roleMatch.Groups["name"].Value;
            return string.IsNullOrEmpty(name)
                ? page.GetByRole(ariaRole).First
                : page.GetByRole(ariaRole, new PageGetByRoleOptions { Name = name }).First;
        }

        if (s.StartsWith("text=", StringComparison.OrdinalIgnoreCase))
        {
            string textVal = s["text=".Length..].Trim('"', '\'');
            return page.GetByText(textVal).First;
        }

        return page.Locator(s).First;
    }

    /// <summary>
    /// Polls the cascade of selectors until one is visible and enabled, or throws <see cref="TimeoutException"/>.
    /// </summary>
    public static async Task<ILocator> ResolveVisibleEnabledAsync(
        IPage page,
        IReadOnlyList<string> selectors,
        int timeoutMs,
        CancellationToken ct = default)
    {
        if (selectors.Count == 0)
        {
            throw new ArgumentException("At least one selector is required.", nameof(selectors));
        }

        DateTime deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(200, timeoutMs));
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();

            foreach (string raw in selectors)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                try
                {
                    ILocator loc = BuildLocator(page, raw);
                    if (await loc.CountAsync().ConfigureAwait(false) > 0 &&
                        await loc.IsVisibleAsync().ConfigureAwait(false) &&
                        await loc.IsEnabledAsync().ConfigureAwait(false))
                    {
                        return loc;
                    }
                }
                catch
                {
                    // Continue polling cascade
                }
            }

            await Task.Delay(75, ct).ConfigureAwait(false);
        }

        throw new TimeoutException($"Selector cascade timed out after {timeoutMs}ms: [{string.Join(", ", selectors)}]");
    }

    /// <summary>
    /// Polls until all selectors in the list are hidden or detached.
    /// </summary>
    public static async Task WaitGoneAsync(
        IPage page,
        IReadOnlyList<string> selectors,
        int timeoutMs,
        CancellationToken ct = default)
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(200, timeoutMs));
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            bool anyVisible = false;
            foreach (string raw in selectors)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                try
                {
                    ILocator loc = BuildLocator(page, raw);
                    if (await loc.CountAsync().ConfigureAwait(false) > 0 &&
                        await loc.IsVisibleAsync().ConfigureAwait(false))
                    {
                        anyVisible = true;
                        break;
                    }
                }
                catch
                {
                    // Detached
                }
            }

            if (!anyVisible)
            {
                return;
            }

            await Task.Delay(75, ct).ConfigureAwait(false);
        }

        throw new TimeoutException($"Element did not disappear within {timeoutMs}ms.");
    }
}
