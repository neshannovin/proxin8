using System.Windows;

namespace FlowProxy.App.Services;

/// <summary>
/// Dispatches Windows toast/balloon notifications on run completion and pool collapse.
/// </summary>
public sealed class ToastService
{
    private readonly TrayService _trayService;

    /// <summary>Initializes a new <see cref="ToastService"/>.</summary>
    public ToastService(TrayService trayService)
    {
        _trayService = trayService;
    }

    /// <summary>Shows a notification via the UI dispatcher.</summary>
    public void Notify(string title, string message)
    {
        Application.Current?.Dispatcher.BeginInvoke(() => _trayService.ShowBalloon(title, message));
    }
}
