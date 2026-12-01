using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlowProxy.Core.Data;
using FlowProxy.Core.Flow;
using FlowProxy.Core.Runner;
using Microsoft.Win32;

namespace FlowProxy.App.ViewModels;

/// <summary>
/// Intuitive Visual 2-Stage Scenario Designer ViewModel with one-click browser picker, behavior presets, and optional advanced step editor.
/// </summary>
public sealed partial class FlowEditorViewModel : ObservableObject
{
    private readonly Db _db;
    private readonly IBrowserProvider _browserProvider;

    [ObservableProperty]
    private FlowTemplate _currentFlow = CreateDefaultFlow();

    [ObservableProperty]
    private string _flowName = "سناریوی جدید";

    [ObservableProperty]
    private string _selectedEngine = "B";

    [ObservableProperty]
    private string _selectedPreset = "طبیعی (پیشنهادی)";

    // Stage 1 (Simple Visual Fields)
    [ObservableProperty]
    private string _stage1Url = "https://example.com";

    [ObservableProperty]
    private string _stage1ClickTarget = string.Empty;

    [ObservableProperty]
    private string _stage1TypeText = string.Empty;

    // Stage 2 (Optional Chained Page)
    [ObservableProperty]
    private bool _enableStage2 = true;

    [ObservableProperty]
    private string _stage2Url = string.Empty;

    [ObservableProperty]
    private string _stage2ClickTarget = string.Empty;

    // Advanced mode bindings
    [ObservableProperty]
    private FlowStage? _selectedStage;

    [ObservableProperty]
    private FlowStep? _selectedStep;

    [ObservableProperty]
    private string _selectedStepPrimarySelector = string.Empty;

    [ObservableProperty]
    private string _statusMessage = "آدرس صفحه هدف را وارد کنید و دکمه ذخیره را بزنید";

    /// <summary>Saved flows.</summary>
    public ObservableCollection<FlowTemplate> SavedFlows { get; } = [];

    /// <summary>Stages of the active flow (for advanced expander).</summary>
    public ObservableCollection<FlowStage> Stages { get; } = [];

    /// <summary>Steps of the selected stage (for advanced expander).</summary>
    public ObservableCollection<FlowStep> Steps { get; } = [];

    /// <summary>Behavior presets replacing raw millisecond fields.</summary>
    public IReadOnlyList<string> BehaviorPresets { get; } = ["سریع", "طبیعی (پیشنهادی)", "عمیق و انسانی"];

    /// <summary>Available step types.</summary>
    public IReadOnlyList<string> StepTypes { get; } =
        ["click", "type", "hover", "wait", "waitFor", "waitGone", "scroll", "extract", "assert"];

    /// <summary>Available onFail actions.</summary>
    public IReadOnlyList<string> OnFailActions { get; } = ["abort", "skipStage", "continue"];

    /// <summary>Available engines.</summary>
    public IReadOnlyList<string> Engines { get; } = ["A", "B"];

    /// <summary>Initializes a new <see cref="FlowEditorViewModel"/>.</summary>
    public FlowEditorViewModel(Db db, IBrowserProvider browserProvider)
    {
        _db = db;
        _browserProvider = browserProvider;
        SyncVisualFieldsFromFlow(CurrentFlow);
    }

    partial void OnCurrentFlowChanged(FlowTemplate value)
    {
        SyncVisualFieldsFromFlow(value);
    }

    partial void OnSelectedStageChanged(FlowStage? value)
    {
        Steps.Clear();
        if (value is not null)
        {
            foreach (FlowStep st in value.Steps)
            {
                Steps.Add(st);
            }
            SelectedStep = Steps.FirstOrDefault();
        }
    }

    partial void OnSelectedStepChanged(FlowStep? value)
    {
        SelectedStepPrimarySelector = value?.Selectors.FirstOrDefault() ?? string.Empty;
    }

    partial void OnSelectedStepPrimarySelectorChanged(string value)
    {
        if (SelectedStep is null)
        {
            return;
        }
        if (SelectedStep.Selectors.Count == 0)
        {
            SelectedStep.Selectors.Add(value);
        }
        else
        {
            SelectedStep.Selectors[0] = value;
        }
    }

    /// <summary>Loads saved flows from SQLite.</summary>
    [RelayCommand]
    public async Task LoadFlowsAsync()
    {
        List<FlowTemplate> list = await _db.GetFlowsAsync();
        SavedFlows.Clear();
        foreach (FlowTemplate f in list)
        {
            SavedFlows.Add(f);
        }
        if (SavedFlows.Count > 0)
        {
            SelectFlow(SavedFlows[0]);
        }
    }

    /// <summary>Creates a fresh blank scenario.</summary>
    [RelayCommand]
    public void NewFlow()
    {
        CurrentFlow = CreateDefaultFlow();
        StatusMessage = "سناریوی جدید آماده تنظیم است.";
    }

    /// <summary>Selects a flow for editing.</summary>
    [RelayCommand]
    public void SelectFlow(FlowTemplate? flow)
    {
        if (flow is null)
        {
            return;
        }
        CurrentFlow = flow;
    }

    /// <summary>Opens the live Chromium visual picker for Stage 1.</summary>
    [RelayCommand]
    public async Task PickStage1SelectorAsync()
    {
        string targetUrl = NormalizeUrl(Stage1Url);
        StatusMessage = "مرورگر انتخابگر باز شد؛ روی دکمه یا لینک مورد نظر کلیک کنید...";
        try
        {
            string? picked = await _browserProvider.PickSelectorAsync(targetUrl);
            if (!string.IsNullOrWhiteSpace(picked))
            {
                Stage1ClickTarget = picked;
                StatusMessage = $"المان مرحله اول ثبت شد: {picked}";
            }
            else
            {
                StatusMessage = "انتخاب المان لغو شد.";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"خطا در انتخابگر: {ex.Message}";
        }
    }

    /// <summary>Opens the live Chromium visual picker for Stage 2.</summary>
    [RelayCommand]
    public async Task PickStage2SelectorAsync()
    {
        string targetUrl = !string.IsNullOrWhiteSpace(Stage2Url) ? NormalizeUrl(Stage2Url) : NormalizeUrl(Stage1Url);
        StatusMessage = "مرورگر انتخابگر مرحله دوم باز شد؛ روی المان مورد نظر کلیک کنید...";
        try
        {
            string? picked = await _browserProvider.PickSelectorAsync(targetUrl);
            if (!string.IsNullOrWhiteSpace(picked))
            {
                Stage2ClickTarget = picked;
                StatusMessage = $"المان مرحله دوم ثبت شد: {picked}";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"خطا در انتخابگر: {ex.Message}";
        }
    }

    /// <summary>Compiles visual scenario fields into a validated FlowTemplate and saves to SQLite.</summary>
    [RelayCommand]
    public async Task SaveFlowAsync()
    {
        FlowTemplate compiled = CompileVisualFieldsToTemplate();
        IReadOnlyList<string> errors = compiled.Validate();
        if (errors.Count > 0)
        {
            StatusMessage = string.Join(" | ", errors);
            return;
        }

        CurrentFlow = compiled;
        await _db.SaveFlowAsync(compiled);
        await LoadFlowsAsync();
        StatusMessage = $"سناریو «{compiled.Name}» با موفقیت ذخیره شد و آماده اجراست.";
    }

    /// <summary>Exports the current flow as a .fpflow file.</summary>
    [RelayCommand]
    public async Task ExportFpFlowAsync()
    {
        FlowTemplate compiled = CompileVisualFieldsToTemplate();
        var dlg = new SaveFileDialog
        {
            Filter = "FlowProxy Flow (*.fpflow)|*.fpflow",
            FileName = $"{compiled.Name}.fpflow"
        };
        if (dlg.ShowDialog() == true)
        {
            string json = JsonSerializer.Serialize(compiled, FlowJson.Options);
            await File.WriteAllTextAsync(dlg.FileName, json);
            StatusMessage = "فایل .fpflow ذخیره شد.";
        }
    }

    /// <summary>Adds a new stage in advanced mode.</summary>
    [RelayCommand]
    public void AddStage()
    {
        var stage = new FlowStage { Url = string.Empty, RelativeToPrevious = true, Enabled = true };
        CurrentFlow.Stages.Add(stage);
        Stages.Add(stage);
        SelectedStage = stage;
    }

    /// <summary>Adds a new step in advanced mode.</summary>
    [RelayCommand]
    public void AddStep()
    {
        if (SelectedStage is null)
        {
            return;
        }
        var step = new FlowStep { Type = "click", Selectors = ["a"] };
        SelectedStage.Steps.Add(step);
        Steps.Add(step);
        SelectedStep = step;
    }

    /// <summary>Moves selected step up.</summary>
    [RelayCommand]
    public void MoveStepUp()
    {
        if (SelectedStage is null || SelectedStep is null)
        {
            return;
        }
        int idx = SelectedStage.Steps.IndexOf(SelectedStep);
        if (idx <= 0)
        {
            return;
        }
        SelectedStage.Steps.RemoveAt(idx);
        SelectedStage.Steps.Insert(idx - 1, SelectedStep);
        Steps.Move(idx, idx - 1);
    }

    /// <summary>Moves selected step down.</summary>
    [RelayCommand]
    public void MoveStepDown()
    {
        if (SelectedStage is null || SelectedStep is null)
        {
            return;
        }
        int idx = SelectedStage.Steps.IndexOf(SelectedStep);
        if (idx < 0 || idx >= SelectedStage.Steps.Count - 1)
        {
            return;
        }
        SelectedStage.Steps.RemoveAt(idx);
        SelectedStage.Steps.Insert(idx + 1, SelectedStep);
        Steps.Move(idx, idx + 1);
    }

    /// <summary>Picks a selector for the currently selected advanced step.</summary>
    [RelayCommand]
    public async Task PickSelectorFromBrowserAsync(string? url)
    {
        string targetUrl = NormalizeUrl(string.IsNullOrWhiteSpace(url) ? (SelectedStage?.Url ?? Stage1Url) : url);
        try
        {
            string? picked = await _browserProvider.PickSelectorAsync(targetUrl);
            if (!string.IsNullOrWhiteSpace(picked))
            {
                SelectedStepPrimarySelector = picked;
                StatusMessage = $"انتخابگر ثبت شد: {picked}";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"خطا: {ex.Message}";
        }
    }

    private FlowTemplate CompileVisualFieldsToTemplate()
    {
        (int minWait, int maxWait, int minScroll, int maxScroll) = SelectedPreset switch
        {
            "سریع" => (500, 1200, 1, 1),
            "عمیق و انسانی" => (2500, 5500, 2, 5),
            _ => (1200, 2800, 1, 3)
        };

        var stage1Steps = new List<FlowStep>();
        if (!string.IsNullOrWhiteSpace(Stage1TypeText) && !string.IsNullOrWhiteSpace(Stage1ClickTarget))
        {
            stage1Steps.Add(new FlowStep
            {
                Type = "type",
                Selectors = BuildSmartSelectorCascade(Stage1ClickTarget),
                Text = Stage1TypeText.Trim()
            });
        }
        else if (!string.IsNullOrWhiteSpace(Stage1ClickTarget))
        {
            stage1Steps.Add(new FlowStep
            {
                Type = "click",
                Selectors = BuildSmartSelectorCascade(Stage1ClickTarget)
            });
        }

        var stages = new List<FlowStage>
        {
            new()
            {
                Url = NormalizeUrl(Stage1Url),
                RelativeToPrevious = false,
                MinWaitMs = minWait,
                MaxWaitMs = maxWait,
                TimeoutMs = 30_000,
                PreScroll = new PreScrollConfig { Enabled = true, MinMoves = minScroll, MaxMoves = maxScroll },
                Steps = stage1Steps,
                OnFail = "abort",
                Enabled = true
            }
        };

        if (EnableStage2)
        {
            var stage2Steps = new List<FlowStep>();
            if (!string.IsNullOrWhiteSpace(Stage2ClickTarget))
            {
                stage2Steps.Add(new FlowStep
                {
                    Type = "click",
                    Selectors = BuildSmartSelectorCascade(Stage2ClickTarget)
                });
            }

            stages.Add(new FlowStage
            {
                Url = Stage2Url.Trim(),
                RelativeToPrevious = string.IsNullOrWhiteSpace(Stage2Url) || !Stage2Url.StartsWith("http", StringComparison.OrdinalIgnoreCase),
                MinWaitMs = minWait,
                MaxWaitMs = maxWait,
                TimeoutMs = 30_000,
                PreScroll = new PreScrollConfig { Enabled = true, MinMoves = minScroll, MaxMoves = maxScroll },
                Steps = stage2Steps,
                OnFail = "abort",
                Enabled = true
            });
        }

        return new FlowTemplate
        {
            Version = 1,
            Name = string.IsNullOrWhiteSpace(FlowName) ? "سناریوی بدون نام" : FlowName.Trim(),
            Engine = SelectedEngine,
            Stages = stages
        };
    }

    private static List<string> BuildSmartSelectorCascade(string input)
    {
        string trimmed = input.Trim();
        // If user entered CSS, XPath, role=, or text=, use directly
        if (trimmed.StartsWith('#') || trimmed.StartsWith('.') || trimmed.StartsWith('[') ||
            trimmed.StartsWith("//", StringComparison.Ordinal) ||
            trimmed.StartsWith("xpath=", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("role=", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("text=", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains(" > ", StringComparison.Ordinal))
        {
            return [trimmed];
        }

        // Plain human text (e.g. "ادامه" or "Login") -> automatic smart cascade!
        return
        [
            $"role=button[name=\"{trimmed}\"]",
            $"role=link[name=\"{trimmed}\"]",
            $"text={trimmed}"
        ];
    }

    private static string NormalizeUrl(string raw)
    {
        string t = raw.Trim();
        if (string.IsNullOrEmpty(t))
        {
            return "https://example.com";
        }
        if (!t.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !t.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return "https://" + t;
        }
        return t;
    }

    private void SyncVisualFieldsFromFlow(FlowTemplate flow)
    {
        FlowName = flow.Name;
        SelectedEngine = flow.Engine;

        Stages.Clear();
        foreach (FlowStage s in flow.Stages)
        {
            Stages.Add(s);
        }
        SelectedStage = Stages.FirstOrDefault();

        if (flow.Stages.Count > 0)
        {
            FlowStage s1 = flow.Stages[0];
            Stage1Url = s1.Url;
            FlowStep? firstAction = s1.Steps.FirstOrDefault(st => st.Type is "click" or "type");
            Stage1ClickTarget = firstAction?.Selectors.FirstOrDefault() ?? string.Empty;
            Stage1TypeText = firstAction?.Type == "type" ? (firstAction.Text ?? string.Empty) : string.Empty;
        }

        if (flow.Stages.Count > 1)
        {
            FlowStage s2 = flow.Stages[1];
            EnableStage2 = s2.Enabled;
            Stage2Url = s2.Url;
            FlowStep? secondAction = s2.Steps.FirstOrDefault(st => st.Type is "click" or "type");
            Stage2ClickTarget = secondAction?.Selectors.FirstOrDefault() ?? string.Empty;
        }
        else
        {
            EnableStage2 = false;
            Stage2Url = string.Empty;
            Stage2ClickTarget = string.Empty;
        }
    }

    private static FlowTemplate CreateDefaultFlow() => new()
    {
        Version = 1,
        Name = "سناریوی جدید",
        Engine = "B",
        Stages =
        [
            new FlowStage { Url = "https://example.com", Enabled = true },
            new FlowStage { Url = string.Empty, RelativeToPrevious = true, Enabled = true }
        ]
    };
}
