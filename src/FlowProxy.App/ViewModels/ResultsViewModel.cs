using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlowProxy.Core.Data;
using FlowProxy.Core.Events;
using FlowProxy.Core.Models;
using FlowProxy.Core.Report;
using Microsoft.Win32;

namespace FlowProxy.App.ViewModels;

/// <summary>
/// ViewModel for viewing, filtering, and exporting run results.
/// </summary>
public sealed partial class ResultsViewModel : ObservableObject
{
    private readonly Db _db;

    [ObservableProperty]
    private string _statusFilter = "همه";

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    /// <summary>Displayed run results.</summary>
    public ObservableCollection<RunResult> Results { get; } = [];

    /// <summary>Status filter choices.</summary>
    public IReadOnlyList<string> StatusChoices { get; } = ["همه", "Succeeded", "Failed", "Cancelled"];

    /// <summary>Initializes a new <see cref="ResultsViewModel"/>.</summary>
    public ResultsViewModel(Db db, EventBus eventBus)
    {
        _db = db;
        eventBus.Subscribe<RunResultRecordedEvent>(ev =>
        {
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (MatchesFilter(ev.Result))
                {
                    Results.Insert(0, ev.Result);
                }
            });
        });
    }

    /// <summary>Loads results from SQLite with active filters.</summary>
    [RelayCommand]
    public async Task RefreshAsync()
    {
        List<RunResult> all = await _db.GetResultsAsync(null, 2000);
        Results.Clear();
        foreach (RunResult r in all.Where(MatchesFilter))
        {
            Results.Add(r);
        }
    }

    /// <summary>Exports visible results to CSV.</summary>
    [RelayCommand]
    public async Task ExportCsvAsync()
    {
        var dlg = new SaveFileDialog { Filter = "CSV Files (*.csv)|*.csv", FileName = "flowproxy-results.csv" };
        if (dlg.ShowDialog() == true)
        {
            await Exporter.ExportCsvAsync(Results, dlg.FileName);
            StatusMessage = "خروجی CSV ذخیره شد.";
        }
    }

    /// <summary>Exports visible results to JSON.</summary>
    [RelayCommand]
    public async Task ExportJsonAsync()
    {
        var dlg = new SaveFileDialog { Filter = "JSON Files (*.json)|*.json", FileName = "flowproxy-results.json" };
        if (dlg.ShowDialog() == true)
        {
            await Exporter.ExportJsonAsync(Results, dlg.FileName);
            StatusMessage = "خروجی JSON ذخیره شد.";
        }
    }

    private bool MatchesFilter(RunResult r)
    {
        if (StatusFilter != "همه" && !r.Status.ToString().Equals(StatusFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            string q = SearchText.Trim();
            return r.ProxyUri.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   r.Country.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   r.ErrorClass.ToString().Contains(q, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }
}
