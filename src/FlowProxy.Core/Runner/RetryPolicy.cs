using FlowProxy.Core.Config;
using FlowProxy.Core.Models;

namespace FlowProxy.Core.Runner;

/// <summary>
/// Retry and proxy-action decisions based on classified <see cref="ErrorClass"/>.
/// </summary>
public static class RetryPolicy
{
    /// <summary>Returns true if the error belongs to the network retry class (up to 3 retries on a fresh proxy).</summary>
    public static bool IsNetworkClass(ErrorClass errorClass) =>
        errorClass is ErrorClass.NetTimeout or ErrorClass.NetReset or ErrorClass.DnsFail or ErrorClass.ProxyAuth or ErrorClass.NavTimeout;

    /// <summary>Returns true if the error belongs to the selector retry class (1 retry on the same proxy).</summary>
    public static bool IsSelectorClass(ErrorClass errorClass) =>
        errorClass is ErrorClass.SelectorNotFound or ErrorClass.ClickIntercepted;

    /// <summary>Returns true if the error belongs to the block/challenge class.</summary>
    public static bool IsBlockClass(ErrorClass errorClass) =>
        errorClass is ErrorClass.BlockPage or ErrorClass.Challenge;

    /// <summary>Determines the next retry action given the current attempt counts and error class.</summary>
    public static RetryDecision Evaluate(ErrorClass errorClass, int networkRetriesUsed, int selectorRetriesUsed, AppSettings settings)
    {
        if (IsBlockClass(errorClass))
        {
            return new RetryDecision(ShouldRetry: false, UseFreshProxy: false, BurnProxy: true);
        }

        if (IsSelectorClass(errorClass) && selectorRetriesUsed < settings.MaxSelectorRetries)
        {
            return new RetryDecision(ShouldRetry: true, UseFreshProxy: false, BurnProxy: false);
        }

        if (IsNetworkClass(errorClass) && networkRetriesUsed < settings.MaxNetworkRetries)
        {
            return new RetryDecision(ShouldRetry: true, UseFreshProxy: true, BurnProxy: false);
        }

        return new RetryDecision(ShouldRetry: false, UseFreshProxy: false, BurnProxy: false);
    }
}

/// <summary>Outcome of evaluating <see cref="RetryPolicy"/>.</summary>
public sealed record RetryDecision(bool ShouldRetry, bool UseFreshProxy, bool BurnProxy);
