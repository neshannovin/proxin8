using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlowProxy.App.Services;
using FlowProxy.Core.Config;
using FlowProxy.Core.Events;

namespace FlowProxy.App.ViewModels;

/// <summary>
/// Root navigation ViewModel hosting all 7 application views and quick theme toggling.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppSettings _settings;

    [ObservableProperty]
    private object? _currentViewModel;

    [ObservableProperty]
    private string _activeNavKey = "Run";

    [ObservableProperty]
    private int _readyProxyCount;

    [ObservableProperty]
    private string _themeToggleLabel = "پوسته تیره / روشن";

    /// <summary>Sources ViewModel.</summary>
    public SourcesViewModel Sources { get; }
    /// <summary>Pool ViewModel.</summary>
    public PoolViewModel Pool { get; }
    /// <summary>Flow Editor ViewModel.</summary>
    public FlowEditorViewModel FlowEditor { get; }
    /// <summary>Run ViewModel.</summary>
    public RunViewModel Run { get; }
    /// <summary>Results ViewModel.</summary>
    public ResultsViewModel Results { get; }
    /// <summary>Settings ViewModel.</summary>
    public SettingsViewModel Settings { get; }
    /// <summary>Logs ViewModel.</summary>
    public LogsViewModel Logs { get; }

    /// <summary>Initializes a new <see cref="MainViewModel"/>.</summary>
    public MainViewModel(
        AppSettings settings,
        EventBus eventBus,
        SourcesViewModel sources,
        PoolViewModel pool,
        FlowEditorViewModel flowEditor,
        RunViewModel run,
        ResultsViewModel results,
        SettingsViewModel settingsVm,
        LogsViewModel logs)
    {
        _settings = settings;
        Sources = sources;
        Pool = pool;
        FlowEditor = flowEditor;
        Run = run;
        Results = results;
        Settings = settingsVm;
        Logs = logs;
        CurrentViewModel = Run;

        eventBus.Subscribe<PoolUpdatedEvent>(ev =>
        {
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (ev.ReadyCount > 0)
                {
                    ReadyProxyCount = ev.ReadyCount;
                }
            });
        });
    }

    /// <summary>Toggles between Dark and Light theme immediately.</summary>
    [RelayCommand]
    public void ToggleTheme()
    {
        bool currentlyDark = _settings.ThemeMode.Equals("Dark", StringComparison.OrdinalIgnoreCase) ||
                             (_settings.ThemeMode.Equals("System", StringComparison.OrdinalIgnoreCase) && WindowChromeService.IsSystemDarkTheme());
        _settings.ThemeMode = currentlyDark ? "Light" : "Dark";
        _settings.Save();
        if (Application.Current?.MainWindow is Window win)
        {
            WindowChromeService.ApplyThemeAndBackdrop(win, _settings.ThemeMode);
        }
    }

    /// <summary>Navigates to the specified view key.</summary>
    [RelayCommand]
    public async Task NavigateAsync(string key)
    {
        ActiveNavKey = key;
        switch (key)
        {
            case "Sources":
                CurrentViewModel = Sources;
                await Sources.LoadAsync();
                break;
            case "Pool":
                CurrentViewModel = Pool;
                await Pool.RefreshAsync();
                break;
            case "FlowEditor":
                CurrentViewModel = FlowEditor;
                await FlowEditor.LoadFlowsAsync();
                break;
            case "Run":
                CurrentViewModel = Run;
                await Run.LoadFlowsAsync();
                break;
            case "Results":
                CurrentViewModel = Results;
                await Results.RefreshAsync();
                break;
            case "Settings":
                CurrentViewModel = Settings;
                break;
            case "Logs":
                CurrentViewModel = Logs;
                break;
        }
    }
}
