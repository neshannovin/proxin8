using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using FlowProxy.App.Services;
using FlowProxy.App.ViewModels;
using FlowProxy.Core.Config;

namespace FlowProxy.App;

/// <summary>
/// Main application window with Mica backdrop, geometry persistence, single-instance focus, and tray integration.
/// </summary>
public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly TrayService _trayService;
    private bool _allowClose;

    /// <summary>Initializes a new <see cref="MainWindow"/>.</summary>
    public MainWindow(MainViewModel viewModel, AppSettings settings, TrayService trayService)
    {
        InitializeComponent();
        DataContext = viewModel;
        _settings = settings;
        _trayService = trayService;

        RestoreGeometry();
    }

    /// <inheritdoc />
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowChromeService.ApplyThemeAndBackdrop(this, _settings.ThemeMode);

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);

        _trayService.Initialize(this, ShowFromTray, ExitFromTray);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == SingleInstanceService.WmShowMe)
        {
            ShowFromTray();
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void RestoreGeometry()
    {
        if (double.IsFinite(_settings.WindowWidth) && _settings.WindowWidth >= MinWidth)
        {
            Width = _settings.WindowWidth;
        }
        if (double.IsFinite(_settings.WindowHeight) && _settings.WindowHeight >= MinHeight)
        {
            Height = _settings.WindowHeight;
        }
        if (_settings.WindowLeft.HasValue && _settings.WindowTop.HasValue &&
            double.IsFinite(_settings.WindowLeft.Value) && double.IsFinite(_settings.WindowTop.Value))
        {
            double left = _settings.WindowLeft.Value;
            double top = _settings.WindowTop.Value;
            if (left >= SystemParameters.VirtualScreenLeft - 100 &&
                top >= SystemParameters.VirtualScreenTop - 100 &&
                left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100 &&
                top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = left;
                Top = top;
            }
        }
        if (_settings.WindowMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    private void SaveGeometry()
    {
        _settings.WindowMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            if (double.IsFinite(Width) && Width >= MinWidth)
            {
                _settings.WindowWidth = Width;
            }
            if (double.IsFinite(Height) && Height >= MinHeight)
            {
                _settings.WindowHeight = Height;
            }
            if (double.IsFinite(Left) && double.IsFinite(Top))
            {
                _settings.WindowLeft = Left;
                _settings.WindowTop = Top;
            }
        }
        _settings.Save();
    }

    /// <inheritdoc />
    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState == WindowState.Minimized && _settings.MinimizeToTray)
        {
            Hide();
        }
    }

    /// <inheritdoc />
    protected override void OnClosing(CancelEventArgs e)
    {
        SaveGeometry();
        if (!_allowClose && _settings.RunInTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        _trayService.Dispose();
        base.OnClosing(e);
    }

    private void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Activate();
    }

    private async void ExitFromTray()
    {
        _allowClose = true;
        SaveGeometry();
        _trayService.Dispose();
        if (Application.Current is App app)
        {
            await app.ShutdownGracefullyAsync();
        }
    }

    private void MinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaximizeRestoreClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
