using FlowProxy.Core.Config;
using FlowProxy.Core.Flow;
using FlowProxy.Core.Models;
using FlowProxy.Core.Runner;
using FluentAssertions;
using Xunit;

namespace FlowProxy.Tests;

/// <summary>Unit tests for FlowTemplate validation and RetryPolicy decisions.</summary>
public sealed class FlowValidationTests
{
    [Fact]
    public void FlowTemplate_ValidTwoStage_PassesValidation()
    {
        var flow = new FlowTemplate
        {
            Version = 1,
            Name = "Valid Flow",
            Engine = "B",
            Stages =
            [
                new FlowStage
                {
                    Url = "https://example.com",
                    TimeoutMs = 20000,
                    Steps = [new FlowStep { Type = "click", Selectors = ["a.next"] }]
                },
                new FlowStage
                {
                    Url = "/next",
                    RelativeToPrevious = true,
                    TimeoutMs = 20000,
                    Steps = [new FlowStep { Type = "assert", Selectors = ["h1"], Text = "Done" }]
                }
            ]
        };

        flow.Validate().Should().BeEmpty();
    }

    [Fact]
    public void RetryPolicy_NetworkError_RetriesUpToThreeTimesOnFreshProxy()
    {
        var settings = new AppSettings { MaxNetworkRetries = 3, MaxSelectorRetries = 1 };

        RetryDecision d1 = RetryPolicy.Evaluate(ErrorClass.NetTimeout, 0, 0, settings);
        d1.ShouldRetry.Should().BeTrue();
        d1.UseFreshProxy.Should().BeTrue();

        RetryDecision d4 = RetryPolicy.Evaluate(ErrorClass.NetTimeout, 3, 0, settings);
        d4.ShouldRetry.Should().BeFalse();
    }

    [Fact]
    public void RetryPolicy_SelectorError_RetriesOnceOnSameProxy()
    {
        var settings = new AppSettings { MaxNetworkRetries = 3, MaxSelectorRetries = 1 };

        RetryDecision d1 = RetryPolicy.Evaluate(ErrorClass.SelectorNotFound, 0, 0, settings);
        d1.ShouldRetry.Should().BeTrue();
        d1.UseFreshProxy.Should().BeFalse();

        RetryDecision d2 = RetryPolicy.Evaluate(ErrorClass.SelectorNotFound, 0, 1, settings);
        d2.ShouldRetry.Should().BeFalse();
    }

    [Fact]
    public void RetryPolicy_BlockPage_DoesNotRetryAndBurnsProxy()
    {
        var settings = new AppSettings();
        RetryDecision d = RetryPolicy.Evaluate(ErrorClass.BlockPage, 0, 0, settings);
        d.ShouldRetry.Should().BeFalse();
        d.BurnProxy.Should().BeTrue();
    }
}
