using System.IO;
using System.Text.Json;
using System.Windows;
using FlowProxy.App.Services;
using FlowProxy.App.ViewModels;
using FlowProxy.Core;
using FlowProxy.Core.Config;
using FlowProxy.Core.Data;
using FlowProxy.Core.Events;
using FlowProxy.Core.Flow;
using FlowProxy.Core.Runner;
using FlowProxy.Engine;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Json;

namespace FlowProxy.App;

/// <summary>
/// WPF Application entry point with single-instance enforcement, DI host, and Serilog configuration.
/// </summary>
public partial class App : Application
{
    private SingleInstanceService? _singleInstance;
    private IHost? _host;

    /// <summary>Handles application startup.</summary>
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool isSmokeTest = e.Args.Contains("--smoke-test", StringComparer.OrdinalIgnoreCase);

        DispatcherUnhandledException += (_, args) =>
        {
            LogFatal("DispatcherUnhandledException", args.Exception);
            if (isSmokeTest)
            {
                Console.Error.WriteLine(args.Exception.ToString());
                Environment.Exit(1);
            }
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                LogFatal("AppDomainUnhandledException", ex);
                if (isSmokeTest)
                {
                    Console.Error.WriteLine(ex.ToString());
                    Environment.Exit(1);
                }
            }
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogFatal("UnobservedTaskException", args.Exception);
            args.SetObserved();
        };

        try
        {
            _singleInstance = new SingleInstanceService();
            if (!_singleInstance.TryAcquire())
            {
                SingleInstanceService.NotifyExistingInstance();
                Shutdown();
                return;
            }

            AppSettings.EnsureDirectories();
            AppSettings settings = AppSettings.Load();
            var eventBus = new EventBus();

            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Information()
                .WriteTo.File(
                    new JsonFormatter(),
                    Path.Combine(AppSettings.LogsDirectory, "flowproxy-.json"),
                    rollingInterval: RollingInterval.Day,
                    fileSizeLimitBytes: 20 * 1024 * 1024,
                    retainedFileCountLimit: 5)
                .WriteTo.Sink(new EventBusLogSink(eventBus))
                .CreateLogger();

            _host = new HostBuilder()
                .UseSerilog()
                .ConfigureServices((_, services) =>
                {
                    services.AddFlowProxyCore(settings, eventBus);
                    services.AddSingleton<BrowserFactory>();
                    services.AddSingleton<IBrowserProvider, PlaywrightBrowserProvider>();
                    services.AddSingleton<TrayService>();
                    services.AddSingleton<ToastService>();

                    services.AddSingleton<SourcesViewModel>();
                    services.AddSingleton<PoolViewModel>();
                    services.AddSingleton<FlowEditorViewModel>();
                    services.AddSingleton<RunViewModel>();
                    services.AddSingleton<ResultsViewModel>();
                    services.AddSingleton<SettingsViewModel>();
                    services.AddSingleton<LogsViewModel>();
                    services.AddSingleton<MainViewModel>();
                    services.AddSingleton<MainWindow>();
                })
                .Build();

            await _host.StartAsync();

            Db db = _host.Services.GetRequiredService<Db>();
            await db.MigrateAsync();

            try
            {
                await SeedData.EnsureSeededAsync(db);
            }
            catch (Exception seedEx)
            {
                Log.Warning(seedEx, "Non-fatal error while seeding initial data.");
            }

            StartupRegistrationService.EnsureFileAssociation();
            try
            {
                JumpListService.Configure();
            }
            catch (Exception jlEx)
            {
                Log.Warning(jlEx, "Non-fatal error configuring JumpList.");
            }

            MainWindow window = _host.Services.GetRequiredService<MainWindow>();
            MainWindow = window;
            window.Show();
            window.Activate();

            MainViewModel mainVm = _host.Services.GetRequiredService<MainViewModel>();

            if (isSmokeTest)
            {
                foreach (string viewKey in new[] { "Sources", "Pool", "FlowEditor", "Run", "Results", "Settings", "Logs" })
                {
                    await mainVm.NavigateAsync(viewKey);
                    await Task.Delay(100);
                }
                Log.Information("Smoke test verified all 7 views successfully.");
                await ShutdownGracefullyAsync();
                return;
            }

            await HandleStartupArgsAsync(e.Args, mainVm, db);
        }
        catch (Exception ex)
        {
            LogFatal("StartupException", ex);
            Console.Error.WriteLine(ex.ToString());
            if (!isSmokeTest)
            {
                MessageBox.Show(
                    $"خطا در راه‌اندازی برنامه:\n{ex.Message}",
                    "FlowProxy Studio",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            Shutdown(1);
        }
    }

    private static void LogFatal(string context, Exception ex)
    {
        try
        {
            Log.Error(ex, "Unhandled error in {Context}", context);
            string crashLog = Path.Combine(AppSettings.LogsDirectory, "crash.log");
            Directory.CreateDirectory(AppSettings.LogsDirectory);
            File.AppendAllText(crashLog, $"[{DateTimeOffset.UtcNow:O}] {context}: {ex}{Environment.NewLine}");
        }
        catch
        {
            // Ignore logging failures
        }
    }

    private static async Task HandleStartupArgsAsync(string[] args, MainViewModel mainVm, Db db)
    {
        if (args.Length == 0)
        {
            await mainVm.NavigateAsync("Run");
            return;
        }

        string first = args[0];
        if (first.EndsWith(".fpflow", StringComparison.OrdinalIgnoreCase) && File.Exists(first))
        {
            try
            {
                string json = await File.ReadAllTextAsync(first);
                FlowTemplate? flow = JsonSerializer.Deserialize<FlowTemplate>(json, FlowJson.Options);
                if (flow is not null)
                {
                    await db.SaveFlowAsync(flow);
                    await mainVm.NavigateAsync("FlowEditor");
                    mainVm.FlowEditor.SelectFlow(flow);
                    return;
                }
            }
            catch
            {
                // Fall back to default view
            }
        }

        if (args.Length >= 2 && args[0].Equals("--view", StringComparison.OrdinalIgnoreCase))
        {
            string viewKey = args[1].ToLowerInvariant() switch
            {
                "run" => "Run",
                "pool" => "Pool",
                "flow" => "FlowEditor",
                _ => "Sources"
            };
            await mainVm.NavigateAsync(viewKey);
            return;
        }

        await mainVm.NavigateAsync("Run");
    }

    /// <summary>Performs graceful shutdown of host, browser factory, and tray icon.</summary>
    public async Task ShutdownGracefullyAsync()
    {
        if (_host is not null)
        {
            await _host.StopAsync(TimeSpan.FromSeconds(5));
            if (_host is IAsyncDisposable asyncDisposable)
            {
                await asyncDisposable.DisposeAsync();
            }
            else
            {
                _host.Dispose();
            }
            _host = null;
        }
        Log.CloseAndFlush();
        _singleInstance?.Dispose();
        Shutdown(0);
    }

    private sealed class EventBusLogSink(EventBus bus) : ILogEventSink
    {
        public void Emit(LogEvent logEvent)
        {
            bus.Publish(new LogMessageEvent(
                logEvent.Timestamp,
                logEvent.Level.ToString(),
                logEvent.RenderMessage()));
        }
    }
}
