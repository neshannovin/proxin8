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
/// ViewModel for high-speed proxy pool filtering, 80-thread validation, and one-click fetch + test.
/// </summary>
public sealed partial class PoolViewModel : ObservableObject
{
    private readonly Db _db;
    private readonly SourceFetcher _fetcher;
    private readonly Validator _validator;
    private readonly Lifecycle _lifecycle;
    private readonly EventBus _eventBus;
    private CancellationTokenSource? _testCts;

    [ObservableProperty]
    private string _countryFilter = string.Empty;

    [ObservableProperty]
    private string _selectedAsnType = "همه";

    [ObservableProperty]
    private string _selectedProtocol = "همه";

    [ObservableProperty]
    private int _maxLatencyMs = 3000;

    [ObservableProperty]
    private int _minScore;

    [ObservableProperty]
    private int _pageSize = 500;

    [ObservableProperty]
    private int _totalCount;

    [ObservableProperty]
    private int _readyCount;

    [ObservableProperty]
    private int _averageLatencyMs;

    [ObservableProperty]
    private bool _isTesting;

    [ObservableProperty]
    private double _testProgress;

    [ObservableProperty]
    private string _statusMessage = "برای دریافت و تست سریع روی «دریافت و تست خودکار» کلیک کنید";

    /// <summary>Filtered proxies displayed in the DataGrid.</summary>
    public ObservableCollection<ProxyEntry> Proxies { get; } = [];

    /// <summary>ASN filter choices.</summary>
    public IReadOnlyList<string> AsnTypeChoices { get; } = ["همه", "Mobile", "Isp", "Datacenter", "Unknown"];

    /// <summary>Protocol filter choices.</summary>
    public IReadOnlyList<string> ProtocolChoices { get; } = ["همه", "Http", "Https", "Socks4", "Socks5"];

    /// <summary>Page size choices.</summary>
    public IReadOnlyList<int> PageSizeChoices { get; } = [100, 250, 500, 1000, 5000];

    /// <summary>Initializes a new <see cref="PoolViewModel"/>.</summary>
    public PoolViewModel(Db db, SourceFetcher fetcher, Validator validator, Lifecycle lifecycle, EventBus eventBus)
    {
        _db = db;
        _fetcher = fetcher;
        _validator = validator;
        _lifecycle = lifecycle;
        _eventBus = eventBus;
    }

    /// <summary>Loads and filters proxies from SQLite.</summary>
    [RelayCommand]
    public async Task RefreshAsync()
    {
        List<ProxyEntry> all = await _db.GetProxiesAsync(null, 50000);
        TotalCount = all.Count;
        List<ProxyEntry> readyList = all.Where(p => p.State == ProxyState.Ready).ToList();
        ReadyCount = readyList.Count;
        AverageLatencyMs = readyList.Count > 0 ? (int)readyList.Average(p => p.LatencyMs) : 0;

        IEnumerable<ProxyEntry> query = all;
        if (!string.IsNullOrWhiteSpace(CountryFilter))
        {
            string cc = CountryFilter.Trim();
            query = query.Where(p => p.Country.Contains(cc, StringComparison.OrdinalIgnoreCase));
        }

        if (SelectedAsnType != "همه" && Enum.TryParse<AsnType>(SelectedAsnType, true, out AsnType asnType))
        {
            query = query.Where(p => p.AsnType == asnType);
        }

        if (SelectedProtocol != "همه" && Enum.TryParse<ProxyScheme>(SelectedProtocol, true, out ProxyScheme scheme))
        {
            query = query.Where(p => p.Scheme == scheme);
        }

        query = query.Where(p => p.LatencyMs <= MaxLatencyMs && p.Score >= MinScore).Take(PageSize);

        Proxies.Clear();
        foreach (ProxyEntry p in query)
        {
            Proxies.Add(p);
        }

        _eventBus.Publish(new PoolUpdatedEvent(TotalCount, ReadyCount));
    }

    /// <summary>One-click parallel fetch from all enabled sources followed immediately by 80-thread validation.</summary>
    [RelayCommand]
    public async Task FetchAndTestQuickAsync()
    {
        if (IsTesting)
        {
            _testCts?.Cancel();
            return;
        }

        IsTesting = true;
        TestProgress = 0;
        _testCts = new CancellationTokenSource();
        try
        {
            StatusMessage = "گام ۱ از ۲: دریافت هم‌زمان از تمام منابع فعال...";
            List<Source> sources = (await _db.GetSourcesAsync(_testCts.Token)).Where(s => s.Enabled).ToList();
            IReadOnlyList<RawProxy> fetched = await Task.Run(() =>
                _fetcher.FetchManyParallelAsync(sources, maxConcurrency: 10, null, _testCts.Token));

            int inserted = await _db.InsertRawProxiesAsync(fetched, _testCts.Token);
            foreach (Source s in sources)
            {
                await _db.UpsertSourceAsync(s, _testCts.Token);
            }

            StatusMessage = $"گام ۲ از ۲: تست پرسرعت ({fetched.Count:N0} دریافت‌شده، {inserted:N0} جدید)...";
            await RefreshAsync();
            await RunValidationCoreAsync(Proxies.Take(500).ToList(), _testCts.Token);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "عملیات توسط کاربر متوقف شد.";
        }
        finally
        {
            IsTesting = false;
        }
    }

    /// <summary>Validates and scores all visible proxies using 80 concurrent workers.</summary>
    [RelayCommand]
    public async Task BulkTestAsync()
    {
        if (IsTesting)
        {
            _testCts?.Cancel();
            return;
        }

        IsTesting = true;
        TestProgress = 0;
        _testCts = new CancellationTokenSource();
        try
        {
            await RunValidationCoreAsync(Proxies.ToList(), _testCts.Token);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "تست متوقف شد.";
        }
        finally
        {
            IsTesting = false;
        }
    }

    private async Task RunValidationCoreAsync(List<ProxyEntry> targets, CancellationToken ct)
    {
        if (targets.Count == 0)
        {
            StatusMessage = "پروکسی‌ای برای تست در لیست فعلی وجود ندارد.";
            return;
        }

        int tested = 0;
        int live = 0;
        await Task.Run(() => Parallel.ForEachAsync(targets, new ParallelOptions
        {
            MaxDegreeOfParallelism = 80,
            CancellationToken = ct
        }, async (proxy, token) =>
        {
            proxy.State = ProxyState.Testing;
            ValidationReport report = await _validator.ValidateAsync(proxy, token).ConfigureAwait(false);
            _lifecycle.ApplyValidation(proxy, report);
            await _db.UpdateProxyAsync(proxy, token).ConfigureAwait(false);
            if (proxy.State == ProxyState.Ready)
            {
                Interlocked.Increment(ref live);
            }
            int count = Interlocked.Increment(ref tested);
            if (count % 10 == 0 || count == targets.Count)
            {
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    TestProgress = (double)count / targets.Count * 100.0;
                    StatusMessage = $"تست پرسرعت: {count} از {targets.Count} | سالم و آماده: {live}";
                });
            }
        }), ct);

        await RefreshAsync();
        StatusMessage = $"تست کامل شد! تعداد پروکسی‌های سالم و آماده: {ReadyCount} (میانگین تاخیر: {AverageLatencyMs}ms)";
    }

    /// <summary>Deletes all dead and burned proxies from the pool.</summary>
    [RelayCommand]
    public async Task DeleteDeadAndBurnedAsync()
    {
        List<ProxyEntry> all = await _db.GetProxiesAsync(null, 50000);
        List<long> toDelete = all.Where(p => p.State is ProxyState.Dead or ProxyState.Burned).Select(p => p.Id).ToList();
        await _db.DeleteProxiesAsync(toDelete);
        await RefreshAsync();
        StatusMessage = $"تعداد {toDelete.Count:N0} پروکسی خراب حذف شد.";
    }
}
