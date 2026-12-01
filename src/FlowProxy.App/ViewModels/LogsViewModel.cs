using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlowProxy.Core.Events;

namespace FlowProxy.App.ViewModels;

/// <summary>
/// Single log entry displayed in the Logs view.
/// </summary>
public sealed record LogEntryItem(DateTimeOffset Timestamp, string Level, string Message);

/// <summary>
/// ViewModel for live structured log viewing and filtering.
/// </summary>
public sealed partial class LogsViewModel : ObservableObject
{
    [ObservableProperty]
    private string _levelFilter = "همه";

    /// <summary>Live log entries.</summary>
    public ObservableCollection<LogEntryItem> Entries { get; } = [];

    /// <summary>Level filter options.</summary>
    public IReadOnlyList<string> LevelChoices { get; } = ["همه", "Information", "Warning", "Error"];

    /// <summary>Initializes a new <see cref="LogsViewModel"/>.</summary>
    public LogsViewModel(EventBus eventBus)
    {
        eventBus.Subscribe<LogMessageEvent>(ev =>
        {
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (LevelFilter == "همه" || ev.Level.Equals(LevelFilter, StringComparison.OrdinalIgnoreCase))
                {
                    Entries.Insert(0, new LogEntryItem(ev.Timestamp, ev.Level, ev.Message));
                    if (Entries.Count > 1000)
                    {
                        Entries.RemoveAt(Entries.Count - 1);
                    }
                }
            });
        });
    }

    /// <summary>Clears the in-memory log view.</summary>
    [RelayCommand]
    public void Clear() => Entries.Clear();
}
