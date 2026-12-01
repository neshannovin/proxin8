using FlowProxy.Core.Config;
using FlowProxy.Core.Data;
using FlowProxy.Core.Events;
using FlowProxy.Core.Flow;
using FlowProxy.Core.Identity;
using FlowProxy.Core.Pool;
using FlowProxy.Core.Report;
using FlowProxy.Core.Runner;
using Microsoft.Extensions.DependencyInjection;

namespace FlowProxy.Core;

/// <summary>
/// Dependency injection registration for FlowProxy.Core services.
/// </summary>
public static class CoreServiceExtensions
{
    /// <summary>Registers all FlowProxy.Core domain services.</summary>
    public static IServiceCollection AddFlowProxyCore(
        this IServiceCollection services,
        AppSettings? settings = null,
        EventBus? eventBus = null)
    {
        AppSettings effectiveSettings = settings ?? AppSettings.Load();
        services.AddSingleton(effectiveSettings);
        services.AddSingleton(eventBus ?? new EventBus());
        services.AddSingleton(_ => new Db(AppSettings.DatabasePath));
        services.AddSingleton(_ => new HttpClient { Timeout = TimeSpan.FromSeconds(15) });
        services.AddSingleton<SourceFetcher>();
        services.AddSingleton<Validator>();
        services.AddSingleton<Lifecycle>();
        services.AddSingleton<ProfileFactory>();
        services.AddSingleton<FlowEngine>();
        services.AddSingleton<Watchdog>();
        services.AddSingleton<ScreenshotStore>();
        services.AddSingleton<Worker>();
        services.AddSingleton<Orchestrator>();
        return services;
    }
}
