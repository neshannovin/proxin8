using System.Text.Json;
using System.Text.Json.Serialization;

namespace FlowProxy.Core.Flow;

/// <summary>Shared JSON serialization options for flow templates.</summary>
public static class FlowJson
{
    /// <summary>CamelCase JSON options.</summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}

/// <summary>Root flow template definition.</summary>
public sealed class FlowTemplate
{
    /// <summary>Schema version (currently 1).</summary>
    public int Version { get; set; } = 1;

    /// <summary>Template name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Browser engine ("A" or "B").</summary>
    public string Engine { get; set; } = "B";

    /// <summary>Ordered list of stages executed in a single browser context.</summary>
    public List<FlowStage> Stages { get; set; } = [];

    /// <summary>Validates the flow template and returns a list of errors (empty if valid).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Version < 1)
        {
            errors.Add("Flow version must be >= 1.");
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            errors.Add("Flow name is required.");
        }

        if (Engine is not ("A" or "B"))
        {
            errors.Add("Engine must be 'A' or 'B'.");
        }

        if (Stages.Count == 0 || Stages.All(s => !s.Enabled))
        {
            errors.Add("Flow must contain at least one enabled stage.");
        }

        var validTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "click", "type", "hover", "wait", "waitFor", "waitGone", "scroll", "extract", "assert"
        };
        var validOnFail = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "abort", "skipStage", "continue"
        };

        for (int i = 0; i < Stages.Count; i++)
        {
            FlowStage stage = Stages[i];
            if (!stage.Enabled)
            {
                continue;
            }

            if (i == 0 && string.IsNullOrWhiteSpace(stage.Url))
            {
                errors.Add("Stage 1 must specify a target URL.");
            }

            if (stage.TimeoutMs <= 0)
            {
                errors.Add($"Stage {i + 1} timeoutMs must be > 0.");
            }

            if (stage.MaxWaitMs < stage.MinWaitMs)
            {
                errors.Add($"Stage {i + 1} maxWaitMs must be >= minWaitMs.");
            }

            if (!validOnFail.Contains(stage.OnFail))
            {
                errors.Add($"Stage {i + 1} has invalid onFail '{stage.OnFail}'.");
            }

            for (int j = 0; j < stage.Steps.Count; j++)
            {
                FlowStep step = stage.Steps[j];
                if (!validTypes.Contains(step.Type))
                {
                    errors.Add($"Stage {i + 1} step {j + 1} has invalid type '{step.Type}'.");
                }

                if (step.Type.Equals("click", StringComparison.OrdinalIgnoreCase) ||
                    step.Type.Equals("type", StringComparison.OrdinalIgnoreCase) ||
                    step.Type.Equals("waitFor", StringComparison.OrdinalIgnoreCase))
                {
                    if (step.Selectors.Count == 0 || step.Selectors.All(string.IsNullOrWhiteSpace))
                    {
                        errors.Add($"Stage {i + 1} step {j + 1} ('{step.Type}') requires at least one selector.");
                    }
                }
            }
        }

        return errors;
    }
}

/// <summary>Single stage inside a flow template.</summary>
public sealed class FlowStage
{
    /// <summary>Target URL or relative path.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Whether <see cref="Url"/> is resolved relative to the previous stage's URL.</summary>
    public bool RelativeToPrevious { get; set; }

    /// <summary>Minimum floor wait in milliseconds.</summary>
    public int MinWaitMs { get; set; } = 1000;

    /// <summary>Maximum wait in milliseconds.</summary>
    public int MaxWaitMs { get; set; } = 3000;

    /// <summary>Stage timeout in milliseconds.</summary>
    public int TimeoutMs { get; set; } = 30_000;

    /// <summary>Optional pre-step human scroll configuration.</summary>
    public PreScrollConfig PreScroll { get; set; } = new();

    /// <summary>Ordered steps to execute in this stage.</summary>
    public List<FlowStep> Steps { get; set; } = [];

    /// <summary>Failure policy: abort, skipStage, or continue.</summary>
    public string OnFail { get; set; } = "abort";

    /// <summary>Whether this stage is enabled.</summary>
    public bool Enabled { get; set; } = true;
}

/// <summary>Pre-scroll configuration for a stage.</summary>
public sealed class PreScrollConfig
{
    /// <summary>Whether pre-scroll is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Minimum scroll bursts.</summary>
    public int MinMoves { get; set; } = 1;

    /// <summary>Maximum scroll bursts.</summary>
    public int MaxMoves { get; set; } = 3;
}

/// <summary>Single step inside a stage.</summary>
public sealed class FlowStep
{
    /// <summary>Step action type: click|type|hover|wait|waitFor|waitGone|scroll|extract|assert.</summary>
    public string Type { get; set; } = "click";

    /// <summary>Cascading fallback selectors.</summary>
    public List<string> Selectors { get; set; } = [];

    /// <summary>Text payload for type/assert steps.</summary>
    public string? Text { get; set; }

    /// <summary>Optional attribute or extra value.</summary>
    public string? Value { get; set; }

    /// <summary>Optional step-specific timeout override in milliseconds.</summary>
    public int? TimeoutMs { get; set; }

    /// <summary>Whether failure of this step is non-fatal.</summary>
    public bool Optional { get; set; }
}
