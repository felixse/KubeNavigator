using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using k8s;
using k8s.Models;
using KubeNavigator.Services;
using Microsoft.Extensions.Logging;

namespace KubeNavigator.Models;

public partial class KubernetesResourceRepository<T> : IKubernetesResourceRepository
    where T : IKubernetesObject<V1ObjectMeta>
{
    private static readonly TimeSpan[] ReconnectBackoff =
    [
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(30),
    ];

    // If no watch event is received within this window the connection is assumed
    // to be silently dead (e.g. after system sleep) and is forcibly re-established.
    private static readonly TimeSpan WatchIdleTimeout = TimeSpan.FromMinutes(5);

    private readonly ILogger _logger;
    private readonly HashSet<IKubernetesResourceEventSubscriber> _subscribers = [];
    private readonly KubernetesService _kubernetesService;
    private readonly Dictionary<(string?, string?), T> _resources = [];
    private readonly object _watcherLock = new();

    private Watcher<T>? _watcher;
    private CancellationTokenSource? _watcherCts;
    private Timer? _watchdogTimer;
    private DateTime _lastEventUtc;
    private DateTime _watcherCreatedUtc;
    private int _reconnectAttempt;
    private long _watchGeneration;
    private bool _reconnectPending;
    private bool _stopped;

    public ResourceType ResourceType { get; }

    private int _instance;

    public KubernetesResourceRepository(
        ResourceType resourceType,
        KubernetesService kubernetesService,
        ILoggerFactory loggerFactory
    )
    {
        _kubernetesService = kubernetesService;
        ResourceType = resourceType;
        _logger = loggerFactory.CreateLogger(
            $"KubeNavigator.Models.KubernetesResourceRepository<{typeof(T).Name}>"
        );
        _instance = Random.Shared.Next();
    }

    private static (string?, string?) ResourceKey(IKubernetesObject<V1ObjectMeta> r) =>
        (r.Metadata.Name, r.Metadata.NamespaceProperty);

    public IReadOnlyCollection<TItem> GetItems<TItem>()
        where TItem : IKubernetesObject<V1ObjectMeta>
    {
        lock (_watcherLock)
        {
            return (TItem[])[.. _resources.Values.Cast<TItem>()];
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        Log.InitialListStarting(_logger, ResourceType.Plural);
        var items = await _kubernetesService.ListResourcesAsync<T>(ResourceType, cancellationToken)
            .WaitAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_watcherLock)
        {
            if (_stopped)
                throw new OperationCanceledException(cancellationToken);
            foreach (var item in items.Items)
                _resources[ResourceKey(item)] = item;
        }
        Log.InitialListCompleted(_logger, ResourceType.Plural, items.Items.Count);
    }

    public void AddSubscriber(IKubernetesResourceEventSubscriber subscriber)
    {
        Subscribe<T>(subscriber);
    }

    public IReadOnlyCollection<TItem> Subscribe<TItem>(IKubernetesResourceEventSubscriber subscriber)
        where TItem : IKubernetesObject<V1ObjectMeta>
    {
        CancellationToken token = default;
        long generation = 0;
        TItem[] snapshot;
        lock (_watcherLock)
        {
            if (_stopped)
                throw new OperationCanceledException();
            snapshot = [.. _resources.Values.Cast<TItem>()];
            if (_subscribers.Add(subscriber))
            {
                Log.SubscriberAdded(_logger, ResourceType.Plural, _subscribers.Count);
                if (_watcherCts == null)
                {
                    _watcherCts = new CancellationTokenSource();
                    token = _watcherCts.Token;
                    generation = ++_watchGeneration;
                    _lastEventUtc = DateTime.UtcNow;
                    EnsureWatchdogTimer();
                }
            }
        }
        if (generation != 0)
            _ = ConnectWatcherAsync(token, generation);
        return snapshot;
    }

    public void RemoveSubscriber(IKubernetesResourceEventSubscriber subscriber)
    {
        lock (_watcherLock)
        {
            if (_subscribers.Remove(subscriber))
                Log.SubscriberRemoved(_logger, ResourceType.Plural, _subscribers.Count);
        }
    }

    public void Remove(string name, string? @namespace)
    {
        lock (_watcherLock)
            _resources.Remove((name, @namespace));
    }

    private bool IsCurrent(CancellationToken token, long generation) =>
        !token.IsCancellationRequested && !_stopped && generation == _watchGeneration;

    private void Publish(KubernetesResourceEvent kind, T resource)
    {
        foreach (var subscriber in _subscribers.ToArray())
            _ = NotifySubscriberAsync(subscriber, kind, resource);
    }

    private async Task NotifySubscriberAsync(
        IKubernetesResourceEventSubscriber subscriber,
        KubernetesResourceEvent kind,
        T resource
    )
    {
        try
        {
            await subscriber.OnResourceEvent(kind, ResourceType, resource).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.SubscriberError(_logger, ResourceType.Plural, ex);
        }
    }

    private async Task ConnectWatcherAsync(CancellationToken cancellationToken, long generation)
    {
        Log.WatcherStarting(_logger, ResourceType.Plural);
        string? listResourceVersion;
        try
        {
            var currentItems = await _kubernetesService.ListResourcesAsync<T>(ResourceType, cancellationToken)
                .WaitAsync(cancellationToken);
            lock (_watcherLock)
            {
                if (!IsCurrent(cancellationToken, generation))
                    return;
                var currentSet = currentItems.Items.Select(item => ResourceKey(item)).ToHashSet();
                foreach (var key in _resources.Keys.Where(k => !currentSet.Contains(k)).ToArray())
                {
                    var stale = _resources[key];
                    _resources.Remove(key);
                    Publish(KubernetesResourceEvent.Deleted, stale);
                }
                foreach (var item in currentItems.Items)
                {
                    var key = ResourceKey(item);
                    if (!_resources.TryGetValue(key, out var existing))
                    {
                        _resources[key] = item;
                        Publish(KubernetesResourceEvent.Added, item);
                    }
                    else if (existing.Metadata.ResourceVersion != item.Metadata.ResourceVersion
                        || existing.Metadata.Uid != item.Metadata.Uid)
                    {
                        _resources[key] = item;
                        Publish(KubernetesResourceEvent.Modified, item);
                    }
                }
                listResourceVersion = currentItems.Metadata?.ResourceVersion;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            Log.WatcherError(_logger, ResourceType.Plural, ex);
            ScheduleReconnect(cancellationToken, generation);
            return;
        }

        Watcher<T> watcher;
        try
        {
            watcher = _kubernetesService.WatchResources<T>(
                ResourceType,
                listResourceVersion,
                (watchEventType, resource) => HandleWatchEvent(watchEventType, resource, cancellationToken, generation),
                ex => HandleWatcherError(ex, cancellationToken, generation),
                () => HandleWatcherClosed(cancellationToken, generation)
            );
        }
        catch (Exception ex)
        {
            Log.WatcherError(_logger, ResourceType.Plural, ex);
            ScheduleReconnect(cancellationToken, generation);
            return;
        }

        lock (_watcherLock)
        {
            if (!IsCurrent(cancellationToken, generation))
            {
                watcher.Dispose();
                return;
            }
            _watcher = watcher;
            _lastEventUtc = DateTime.UtcNow;
            _watcherCreatedUtc = DateTime.UtcNow;
        }
    }

    // Only consider the connection healthy (and reset backoff) once the watcher
    // has been alive long enough. Kubernetes sends synthetic ADDED events through
    // the stream even when the connection is about to be closed immediately.
    private static readonly TimeSpan MinHealthyWatchDuration = TimeSpan.FromSeconds(30);

    private void HandleWatchEvent(WatchEventType watchEventType, T resource, CancellationToken token, long generation)
    {
        lock (_watcherLock)
        {
            if (!IsCurrent(token, generation))
                return;
            _lastEventUtc = DateTime.UtcNow;
            if (DateTime.UtcNow - _watcherCreatedUtc > MinHealthyWatchDuration)
                _reconnectAttempt = 0;
            if (watchEventType == WatchEventType.Bookmark)
                return;

            var key = ResourceKey(resource);
            if (watchEventType is WatchEventType.Added or WatchEventType.Modified)
            {
                var exists = _resources.TryGetValue(key, out var existing);
                if (exists && existing!.Metadata.ResourceVersion == resource.Metadata.ResourceVersion
                    && existing.Metadata.Uid == resource.Metadata.Uid)
                    return;
                _resources[key] = resource;
                Publish(exists ? KubernetesResourceEvent.Modified : KubernetesResourceEvent.Added, resource);
            }
            else if (watchEventType == WatchEventType.Deleted)
            {
                _resources.Remove(key);
                Publish(KubernetesResourceEvent.Deleted, resource);
            }
            else
                Log.UnhandledWatchEventType(_logger, ResourceType.Plural, watchEventType.ToString());
        }
    }

    private void HandleWatcherError(Exception ex, CancellationToken token, long generation)
    {
        Log.WatcherError(_logger, ResourceType.Plural, ex);
        ScheduleReconnect(token, generation);
    }

    private void HandleWatcherClosed(CancellationToken token, long generation)
    {
        Log.WatcherClosed(_logger, ResourceType.Plural);
        ScheduleReconnect(token, generation);
    }

    private void ScheduleReconnect(CancellationToken token, long generation)
    {
        Watcher<T>? watcher;
        TimeSpan delay;
        long nextGeneration;
        lock (_watcherLock)
        {
            if (!IsCurrent(token, generation) || _reconnectPending)
                return;
            nextGeneration = ++_watchGeneration;
            watcher = _watcher;
            _watcher = null;
            var attempt = ++_reconnectAttempt;
            const int maxAttempts = 8;
            if (attempt > maxAttempts)
            {
                Log.WatcherReconnectGaveUp(_logger, ResourceType.Plural, attempt);
                delay = WatchIdleTimeout;
            }
            else
            {
                var baseDelay = ReconnectBackoff[Math.Min(attempt - 1, ReconnectBackoff.Length - 1)];
                delay = TimeSpan.FromMilliseconds(baseDelay.TotalMilliseconds * (0.75 + Random.Shared.NextDouble() * 0.5));
                Log.WatcherReconnectScheduled(_logger, ResourceType.Plural, attempt, (int)delay.TotalMilliseconds);
            }
            _reconnectPending = true;
        }
        watcher?.Dispose();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, token);
                lock (_watcherLock)
                {
                    if (!IsCurrent(token, nextGeneration))
                        return;
                    _reconnectPending = false;
                }
                await ConnectWatcherAsync(token, nextGeneration);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) { Log.WatcherError(_logger, ResourceType.Plural, ex); }
        });
    }

    private void EnsureWatchdogTimer()
    {
        _watchdogTimer ??= new Timer(OnWatchdogTick, null, WatchIdleTimeout, WatchIdleTimeout);
    }

    private void OnWatchdogTick(object? state)
    {
        CancellationToken token;
        long generation;
        lock (_watcherLock)
        {
            if (_watcherCts == null || _watcherCts.IsCancellationRequested || _reconnectPending
                || DateTime.UtcNow - _lastEventUtc < WatchIdleTimeout)
                return;
            token = _watcherCts.Token;
            generation = _watchGeneration;
            _reconnectAttempt = 0;
        }
        Log.WatcherIdleTimeout(_logger, ResourceType.Plural, (int)WatchIdleTimeout.TotalSeconds);
        ScheduleReconnect(token, generation);
    }

    public void Stop()
    {
        Log.WatcherStopping(_logger, ResourceType.Plural);
        CancellationTokenSource? cts;
        Timer? timer;
        Watcher<T>? watcher;
        lock (_watcherLock)
        {
            if (_stopped)
                return;
            _stopped = true;
            ++_watchGeneration;
            cts = _watcherCts;
            _watcherCts = null;
            timer = _watchdogTimer;
            _watchdogTimer = null;
            watcher = _watcher;
            _watcher = null;
            _subscribers.Clear();
        }
        cts?.Cancel();
        cts?.Dispose();
        timer?.Dispose();
        watcher?.Dispose();
    }

    private static partial class Log
    {
        [LoggerMessage(
            EventId = 6013,
            Level = LogLevel.Error,
            Message = "Resource event subscriber failed for {ResourceType}"
        )]
        public static partial void SubscriberError(ILogger logger, string resourceType, Exception exception);

        [LoggerMessage(
            EventId = 6001,
            Level = LogLevel.Debug,
            Message = "Starting initial list for {ResourceType}"
        )]
        public static partial void InitialListStarting(ILogger logger, string resourceType);

        [LoggerMessage(
            EventId = 6002,
            Level = LogLevel.Debug,
            Message = "Initial list completed for {ResourceType} with {Count} items"
        )]
        public static partial void InitialListCompleted(
            ILogger logger,
            string resourceType,
            int count
        );

        [LoggerMessage(
            EventId = 6003,
            Level = LogLevel.Debug,
            Message = "Subscriber added for {ResourceType}, total subscribers: {Count}"
        )]
        public static partial void SubscriberAdded(ILogger logger, string resourceType, int count);

        [LoggerMessage(
            EventId = 6004,
            Level = LogLevel.Debug,
            Message = "Subscriber removed for {ResourceType}, total subscribers: {Count}"
        )]
        public static partial void SubscriberRemoved(
            ILogger logger,
            string resourceType,
            int count
        );

        [LoggerMessage(
            EventId = 6005,
            Level = LogLevel.Information,
            Message = "Starting watcher for {ResourceType}"
        )]
        public static partial void WatcherStarting(ILogger logger, string resourceType);

        [LoggerMessage(
            EventId = 6006,
            Level = LogLevel.Information,
            Message = "Stopping watcher for {ResourceType}"
        )]
        public static partial void WatcherStopping(ILogger logger, string resourceType);

        [LoggerMessage(
            EventId = 6007,
            Level = LogLevel.Warning,
            Message = "Unhandled watch event type {EventType} for {ResourceType}"
        )]
        public static partial void UnhandledWatchEventType(
            ILogger logger,
            string resourceType,
            string eventType
        );

        [LoggerMessage(
            EventId = 6008,
            Level = LogLevel.Error,
            Message = "Watcher error for {ResourceType}"
        )]
        public static partial void WatcherError(
            ILogger logger,
            string resourceType,
            Exception exception
        );

        [LoggerMessage(
            EventId = 6009,
            Level = LogLevel.Information,
            Message = "Watcher closed by server for {ResourceType}"
        )]
        public static partial void WatcherClosed(ILogger logger, string resourceType);

        [LoggerMessage(
            EventId = 6010,
            Level = LogLevel.Information,
            Message = "Reconnecting watcher for {ResourceType} (attempt {Attempt}) in {DelayMilliseconds}ms"
        )]
        public static partial void WatcherReconnectScheduled(
            ILogger logger,
            string resourceType,
            int attempt,
            int delayMilliseconds
        );

        [LoggerMessage(
            EventId = 6011,
            Level = LogLevel.Warning,
            Message = "Watcher for {ResourceType} idle for {IdleSeconds}s; forcing reconnect"
        )]
        public static partial void WatcherIdleTimeout(
            ILogger logger,
            string resourceType,
            int idleSeconds
        );

        [LoggerMessage(
            EventId = 6012,
            Level = LogLevel.Warning,
            Message = "Watcher for {ResourceType} gave up reconnecting after {Attempts} attempts; will retry on next watchdog tick"
        )]
        public static partial void WatcherReconnectGaveUp(
            ILogger logger,
            string resourceType,
            int attempts
        );
    }
}
