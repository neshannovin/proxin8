using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlowProxy.Core.Data;
using FlowProxy.Core.Events;
using FlowProxy.Core.Models;
using FlowProxy.Core.Pool;

namespace FlowProxy.App.ViewModels;

/// <summary>
/// ViewModel for managing high-yield proxy sources, parallel fetching, and manual paste ingestion.
/// </summary>
public sealed partial class SourcesViewModel : ObservableObject
{
    private readonly Db _db;
    private readonly SourceFetcher _fetcher;
    private readonly EventBus _eventBus;

    [ObservableProperty]
    private Source? _selectedSource;

    [ObservableProperty]
    private string _newName = string.Empty;

    [ObservableProperty]
    private string _newUrlOrPath = string.Empty;

    [ObservableProperty]
    private ProxyScheme _newScheme = ProxyScheme.Http;

    [ObservableProperty]
    private int _newIntervalMinutes = 20;

    [ObservableProperty]
    private string _manualPasteText = string.Empty;

    [ObservableProperty]
    private string _statusMessage = "آماده دریافت پرسرعت از منابع فعال";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private double _fetchProgress;

    /// <summary>Configured proxy sources.</summary>
    public ObservableCollection<Source> Sources { get; } = [];

    /// <summary>Available schemes for UI binding.</summary>
    public IReadOnlyList<ProxyScheme> AvailableSchemes { get; } = Enum.GetValues<ProxyScheme>();

    /// <summary>Initializes a new <see cref="SourcesViewModel"/>.</summary>
    public SourcesViewModel(Db db, SourceFetcher fetcher, EventBus eventBus)
    {
        _db = db;
        _fetcher = fetcher;
        _eventBus = eventBus;
    }

    /// <summary>Loads sources from SQLite.</summary>
    [RelayCommand]
    public async Task LoadAsync()
    {
        List<Source> list = await _db.GetSourcesAsync();
        Sources.Clear();
        foreach (Source s in list)
        {
            Sources.Add(s);
        }
    }

    /// <summary>Merges all 24 recommended verified proxy endpoints into the database.</summary>
    [RelayCommand]
    public async Task RestoreRecommendedAsync()
    {
        await SeedData.EnsureSeededAsync(_db);
        await LoadAsync();
        StatusMessage = $"منابع پیشنهادی به‌روزرسانی شدند ({Sources.Count} منبع).";
    }

    /// <summary>Adds or updates a source from the input form.</summary>
    [RelayCommand]
    public async Task AddOrUpdateSourceAsync()
    {
        if (string.IsNullOrWhiteSpace(NewName) || string.IsNullOrWhiteSpace(NewUrlOrPath))
        {
            StatusMessage = "نام و آدرس منبع الزامی است.";
            return;
        }

        var source = SelectedSource ?? new Source();
        source.Name = NewName.Trim();
        source.UrlOrPath = NewUrlOrPath.Trim();
        source.DefaultScheme = NewScheme;
        source.IntervalMinutes = Math.Max(1, NewIntervalMinutes);
        source.Enabled = true;

        await _db.UpsertSourceAsync(source);
        await LoadAsync();
        NewName = string.Empty;
        NewUrlOrPath = string.Empty;
        SelectedSource = null;
        StatusMessage = "منبع با موفقیت ذخیره شد.";
    }

    /// <summary>Deletes the selected source.</summary>
    [RelayCommand]
    public async Task DeleteSelectedAsync()
    {
        if (SelectedSource is null)
        {
            return;
        }
        await _db.DeleteSourceAsync(SelectedSource.Id);
        await LoadAsync();
        StatusMessage = "منبع حذف شد.";
    }

    /// <summary>Fetches all enabled sources in parallel (10 concurrent streams) for maximum speed.</summary>
    [RelayCommand]
    public async Task FetchAllNowAsync()
    {
        if (IsBusy)
        {
            return;
        }

        List<Source> enabled = Sources.Where(s => s.Enabled).ToList();
        if (enabled.Count == 0)
        {
            StatusMessage = "هیچ منبع فعالی وجود ندارد.";
            return;
        }

        IsBusy = true;
        FetchProgress = 0;
        StatusMessage = $"در حال دریافت هم‌زمان از {enabled.Count} منبع...";
        try
        {
            int done = 0;
            IReadOnlyList<RawProxy> allRaw = await Task.Run(() => _fetcher.FetchManyParallelAsync(
                enabled,
                maxConcurrency: 10,
                onSourceCompleted: (src, count, err) =>
                {
                    int current = Interlocked.Increment(ref done);
                    Application.Current?.Dispatcher.BeginInvoke(() =>
                    {
                        FetchProgress = (double)current / enabled.Count * 100.0;
                        StatusMessage = $"دریافت‌شده: {current} از {enabled.Count} منبع ({src.Name}: {count})";
                    });
                }));

            foreach (Source src in enabled)
            {
                await _db.UpsertSourceAsync(src);
            }

            int inserted = await _db.InsertRawProxiesAsync(allRaw);
            await LoadAsync();
            _eventBus.Publish(new PoolUpdatedEvent(allRaw.Count, 0));
            StatusMessage = $"تکمیل شد! مجموعاً {allRaw.Count:N0} پروکسی یکتا دریافت و {inserted:N0} پروکسی جدید ذخیره شد.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Ingests proxies pasted manually into the text box.</summary>
    [RelayCommand]
    public async Task IngestManualPasteAsync()
    {
        if (string.IsNullOrWhiteSpace(ManualPasteText))
        {
            return;
        }

        FetchSummary summary = _fetcher.ParseContent(ManualPasteText, NewScheme);
        int inserted = await _db.InsertRawProxiesAsync(summary.Accepted);
        ManualPasteText = string.Empty;
        _eventBus.Publish(new PoolUpdatedEvent(inserted, 0));
        StatusMessage = $"تعداد {inserted:N0} پروکسی جدید از ورودی دستی ثبت شد.";
    }
}
