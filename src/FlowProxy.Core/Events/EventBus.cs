using System.Collections.Concurrent;

namespace FlowProxy.Core.Events;

/// <summary>
/// Marker interface for application domain events.
/// </summary>
public interface IAppEvent { }

/// <summary>Event raised when proxy pool counts or states change.</summary>
public sealed record PoolUpdatedEvent(int TotalCount, int ReadyCount) : IAppEvent;

/// <summary>Event raised when a single run result is recorded.</summary>
public sealed record RunResultRecordedEvent(Models.RunResult Result) : IAppEvent;

/// <summary>Event raised when orchestrator progress updates.</summary>
public sealed record RunProgressEvent(long RunId, int Completed, int Total, int Succeeded, int Failed, int ActiveWorkers) : IAppEvent;

/// <summary>Event raised when a batch run completes.</summary>
public sealed record RunCompletedEvent(long RunId, int Succeeded, int Failed) : IAppEvent;

/// <summary>Event raised when ready proxy count drops below the configured threshold.</summary>
public sealed record PoolCollapsedEvent(int ReadyCount, int Threshold) : IAppEvent;

/// <summary>Event raised when a structured log entry is emitted for the UI log viewer.</summary>
public sealed record LogMessageEvent(DateTimeOffset Timestamp, string Level, string Message) : IAppEvent;

/// <summary>
/// Thread-safe in-process publish/subscribe event bus for decoupling Core from UI.
/// </summary>
public sealed class EventBus
{
    private readonly ConcurrentDictionary<Type, List<Delegate>> _handlers = new();
    private readonly object _lock = new();

    /// <summary>Subscribes a handler to events of type <typeparamref name="TEvent"/>.</summary>
    public IDisposable Subscribe<TEvent>(Action<TEvent> handler) where TEvent : IAppEvent
    {
        lock (_lock)
        {
            if (!_handlers.TryGetValue(typeof(TEvent), out List<Delegate>? list))
            {
                list = [];
                _handlers[typeof(TEvent)] = list;
            }
            list.Add(handler);
        }

        return new Subscription(() =>
        {
            lock (_lock)
            {
                if (_handlers.TryGetValue(typeof(TEvent), out List<Delegate>? list))
                {
                    list.Remove(handler);
                }
            }
        });
    }

    /// <summary>Publishes an event to all current subscribers without blocking.</summary>
    public void Publish<TEvent>(TEvent appEvent) where TEvent : IAppEvent
    {
        List<Delegate>? snapshot;
        lock (_lock)
        {
            if (!_handlers.TryGetValue(typeof(TEvent), out List<Delegate>? list) || list.Count == 0)
            {
                return;
            }
            snapshot = [.. list];
        }

        foreach (Delegate d in snapshot)
        {
            if (d is Action<TEvent> typed)
            {
                try
                {
                    typed(appEvent);
                }
                catch
                {
                    // Subscriber exceptions must not crash publisher
                }
            }
        }
    }

    private sealed class Subscription(Action disposeAction) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                disposeAction();
            }
        }
    }
}
