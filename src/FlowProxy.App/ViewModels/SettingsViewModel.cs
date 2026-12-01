using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlowProxy.App.Services;
using FlowProxy.Core.Config;

namespace FlowProxy.App.ViewModels;

/// <summary>
/// ViewModel for editing application settings, theme, paths, and Windows startup registration.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppSettings _settings;

    [ObservableProperty]
    private int _globalConcurrency;

    [ObservableProperty]
    private int _perHostConcurrency;

    [ObservableProperty]
    private int _readyScoreThreshold;

    [ObservableProperty]
    private int _poolCollapseThreshold;

    [ObservableProperty]
    private int _revalidateIntervalMinutes;

    [ObservableProperty]
    private int _proxyCooldownSeconds;

    [ObservableProperty]
    private int _maxNetworkRetries;

    [ObservableProperty]
    private int _maxSelectorRetries;

    [ObservableProperty]
    private bool _headless;

    [ObservableProperty]
    private bool _captureScreenshots;

    [ObservableProperty]
    private bool _minimizeToTray;

    [ObservableProperty]
    private bool _runInTray;

    [ObservableProperty]
    private bool _launchAtLogin;

    [ObservableProperty]
    private string _themeMode = "System";

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    /// <summary>Data directory path (read-only).</summary>
    public string DataDirectoryPath => AppSettings.DataDirectory;

    /// <summary>Available themes.</summary>
    public IReadOnlyList<string> ThemeModes { get; } = ["System", "Light", "Dark"];

    /// <summary>Initializes a new <see cref="SettingsViewModel"/>.</summary>
    public SettingsViewModel(AppSettings settings)
    {
        _settings = settings;
        LoadFromSettings();
    }

    private void LoadFromSettings()
    {
        GlobalConcurrency = _settings.GlobalConcurrency;
        PerHostConcurrency = _settings.PerHostConcurrency;
        ReadyScoreThreshold = _settings.ReadyScoreThreshold;
        PoolCollapseThreshold = _settings.PoolCollapseThreshold;
        RevalidateIntervalMinutes = _settings.RevalidateIntervalMinutes;
        ProxyCooldownSeconds = _settings.ProxyCooldownSeconds;
        MaxNetworkRetries = _settings.MaxNetworkRetries;
        MaxSelectorRetries = _settings.MaxSelectorRetries;
        Headless = _settings.Headless;
        CaptureScreenshots = _settings.CaptureScreenshots;
        MinimizeToTray = _settings.MinimizeToTray;
        RunInTray = _settings.RunInTray;
        LaunchAtLogin = _settings.LaunchAtLogin;
        ThemeMode = _settings.ThemeMode;
    }

    /// <summary>Saves settings to %LOCALAPPDATA%\FlowProxy\config.json and applies theme/startup changes.</summary>
    [RelayCommand]
    public void Save()
    {
        _settings.GlobalConcurrency = Math.Clamp(GlobalConcurrency, 1, 64);
        _settings.PerHostConcurrency = Math.Clamp(PerHostConcurrency, 1, 32);
        _settings.ReadyScoreThreshold = Math.Clamp(ReadyScoreThreshold, 0, 100);
        _settings.PoolCollapseThreshold = Math.Max(1, PoolCollapseThreshold);
        _settings.RevalidateIntervalMinutes = Math.Max(1, RevalidateIntervalMinutes);
        _settings.ProxyCooldownSeconds = Math.Max(10, ProxyCooldownSeconds);
        _settings.MaxNetworkRetries = Math.Clamp(MaxNetworkRetries, 0, 10);
        _settings.MaxSelectorRetries = Math.Clamp(MaxSelectorRetries, 0, 5);
        _settings.Headless = Headless;
        _settings.CaptureScreenshots = CaptureScreenshots;
        _settings.MinimizeToTray = MinimizeToTray;
        _settings.RunInTray = RunInTray;
        _settings.LaunchAtLogin = LaunchAtLogin;
        _settings.ThemeMode = ThemeMode;

        _settings.Save();
        StartupRegistrationService.SetLaunchAtLogin(LaunchAtLogin);
        if (Application.Current?.MainWindow is Window win)
        {
            WindowChromeService.ApplyThemeAndBackdrop(win, ThemeMode);
        }

        StatusMessage = "تنظیمات ذخیره و اعمال شد.";
    }
}
