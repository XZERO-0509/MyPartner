using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace MyPartner.Host.Services;

internal sealed record BridgedNotificationCandidate(
    uint Id,
    string AppName,
    string? AppUserModelId,
    string? Title,
    string? Body,
    DateTimeOffset CreationTime);

internal interface INotificationBridgeBackend
{
    bool TryStart(Action onNotificationChanged);

    Task<IReadOnlyList<BridgedNotificationCandidate>?> PollNotificationsAsync(
        bool allowRequestAccess,
        CancellationToken cancellationToken);

    void Stop();
}

/// <summary>
/// RAM-only deduplication, per-app mute filter, and Privacy Mode redaction state machine
/// for bridged Windows toast notifications. Never writes notifications to disk or SQLite.
/// </summary>
internal sealed class NotificationBridgeState
{
    private const int MaxTrackedIds = 512;
    private readonly HashSet<uint> _seenIds = [];
    private readonly Queue<uint> _seenOrder = new();

    public static bool IsAppMuted(
        string? appName,
        string? appUserModelId,
        IReadOnlyList<string>? mutedApps)
    {
        if (mutedApps is null || mutedApps.Count == 0)
        {
            return false;
        }

        for (int i = 0; i < mutedApps.Count; i++)
        {
            string muted = mutedApps[i];
            if (string.IsNullOrWhiteSpace(muted))
            {
                continue;
            }

            string pattern = muted.Trim();
            if (!string.IsNullOrWhiteSpace(appName) &&
                appName.Contains(pattern, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(appUserModelId) &&
                appUserModelId.Contains(pattern, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public IReadOnlyList<TransientHudPayload> EvaluateBatch(
        IReadOnlyList<BridgedNotificationCandidate>? activeNotifications,
        HostSettingsSnapshot settings,
        bool isBaselinePass)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (activeNotifications is null || activeNotifications.Count == 0)
        {
            return [];
        }

        bool shouldEmit = !isBaselinePass && settings.NotificationsBridgeEnabled && !settings.DndMode;
        List<TransientHudPayload>? emitted = null;

        for (int i = 0; i < activeNotifications.Count; i++)
        {
            BridgedNotificationCandidate item = activeNotifications[i];
            bool isNew = TrackSeenId(item.Id);
            if (!isNew || !shouldEmit)
            {
                continue;
            }

            if (IsAppMuted(item.AppName, item.AppUserModelId, settings.MutedNotificationApps))
            {
                continue;
            }

            emitted ??= [];
            emitted.Add(FormatTransientPayload(item, settings.PrivacyMode));
        }

        return emitted ?? (IReadOnlyList<TransientHudPayload>)[];
    }

    private bool TrackSeenId(uint id)
    {
        if (!_seenIds.Add(id))
        {
            return false;
        }

        _seenOrder.Enqueue(id);
        while (_seenOrder.Count > MaxTrackedIds)
        {
            uint evicted = _seenOrder.Dequeue();
            _ = _seenIds.Remove(evicted);
        }

        return true;
    }

    private static TransientHudPayload FormatTransientPayload(BridgedNotificationCandidate item, bool privacyMode)
    {
        string safeAppName = string.IsNullOrWhiteSpace(item.AppName) ? "Notification" : item.AppName.Trim();

        if (privacyMode)
        {
            return new TransientHudPayload(
                Kind: "notification",
                AppName: safeAppName,
                Title: null,
                Body: $"New message from {safeAppName}");
        }

        return new TransientHudPayload(
            Kind: "notification",
            AppName: safeAppName,
            Title: NormalizeLine(item.Title),
            Body: NormalizeLine(item.Body));
    }

    private static string? NormalizeLine(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string collapsed = Regex.Replace(value.Trim(), @"\s+", " ");
        return collapsed.Length > 240 ? collapsed[..240] : collapsed;
    }
}

/// <summary>
/// Bridges third-party Windows toast notifications via WinRT <see cref="UserNotificationListener"/>
/// strictly in RAM, enforcing per-app mutes and Privacy Mode redaction and degrading cleanly when
/// unpackaged or access is denied.
/// </summary>
internal sealed class NotificationBridgeService : IDisposable
{
    private static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(5);

    private readonly Action<string, object> _pushToIsland;
    private readonly INotificationBridgeBackend _backend;
    private readonly TimeSpan _pollInterval;
    private readonly NotificationBridgeState _ramState = new();
    private readonly SemaphoreSlim _refreshSignal = new(0);
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly CancellationToken _lifeToken;
    private readonly object _stateLock = new();

    private HostSettingsSnapshot _settings = HostSettingsSnapshot.Default;
    private Task? _workerTask;
    private int _pollCount;
    private bool _started;
    private bool _accessRequested;
    private bool _baselineCaptured;
    private volatile bool _disposed;

    public NotificationBridgeService(Action<string, object> pushToIsland)
        : this(pushToIsland, backend: null, pollInterval: null)
    {
    }

    internal NotificationBridgeService(
        Action<string, object> pushToIsland,
        INotificationBridgeBackend? backend,
        TimeSpan? pollInterval = null)
    {
        if (pollInterval.HasValue && pollInterval.Value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(pollInterval), "Poll interval must be positive.");
        }

        _pushToIsland = pushToIsland ?? throw new ArgumentNullException(nameof(pushToIsland));
        _backend = backend ?? new WinRtNotificationBridgeBackend();
        _pollInterval = pollInterval ?? DefaultPollInterval;
        _lifeToken = _disposeCts.Token;
    }

    internal int PollCount => Volatile.Read(ref _pollCount);

    internal void TriggerRefreshForTest() => SignalRefresh();

    public void Start()
    {
        lock (_stateLock)
        {
            if (_disposed || _started)
            {
                return;
            }

            _started = true;
            _workerTask = RunLoopAsync(_lifeToken);
        }
    }

    public void UpdateSettings(HostSettingsSnapshot settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        bool shouldSignal = false;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            bool reEnabled = !_settings.NotificationsBridgeEnabled && settings.NotificationsBridgeEnabled;
            _settings = settings;
            if (reEnabled && _started)
            {
                shouldSignal = true;
            }
        }

        if (shouldSignal)
        {
            SignalRefresh();
        }
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (_disposed || !_backend.TryStart(OnBackendNotificationChanged))
            {
                return;
            }

            await PollOnceAsync(cancellationToken).ConfigureAwait(false);

            while (!cancellationToken.IsCancellationRequested && !_disposed)
            {
                bool bridgeEnabled;
                lock (_stateLock)
                {
                    bridgeEnabled = _settings.NotificationsBridgeEnabled;
                }

                bool signaled = bridgeEnabled
                    ? await _refreshSignal.WaitAsync(_pollInterval, cancellationToken).ConfigureAwait(false)
                    : await WaitIndefinitelyAsync(cancellationToken).ConfigureAwait(false);
                if (signaled)
                {
                    while (_refreshSignal.Wait(0))
                    {
                    }
                }

                if (cancellationToken.IsCancellationRequested || _disposed)
                {
                    break;
                }

                await PollOnceAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch (Exception ex) when (IsUnavailableWinRtException(ex))
        {
            System.Diagnostics.Debug.WriteLine($"NotificationBridgeService unavailable: {ex.GetType().Name}");
        }
    }

    private async Task PollOnceAsync(CancellationToken cancellationToken)
    {
        HostSettingsSnapshot snapshot;
        bool allowRequestAccess = false;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            snapshot = _settings;
            if (!snapshot.NotificationsBridgeEnabled)
            {
                return;
            }

            if (!_accessRequested)
            {
                _accessRequested = true;
                allowRequestAccess = true;
            }
        }

        IReadOnlyList<BridgedNotificationCandidate>? candidates = await _backend
            .PollNotificationsAsync(allowRequestAccess, cancellationToken)
            .ConfigureAwait(false);

        _ = Interlocked.Increment(ref _pollCount);

        if (candidates is null)
        {
            return;
        }

        IReadOnlyList<TransientHudPayload> toEmit;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            bool isBaseline = !_baselineCaptured;
            _baselineCaptured = true;
            toEmit = _ramState.EvaluateBatch(candidates, _settings, isBaseline);
        }

        for (int i = 0; i < toEmit.Count; i++)
        {
            SafePushTransient(toEmit[i]);
        }
    }

    private void OnBackendNotificationChanged()
    {
        if (!_disposed)
        {
            SignalRefresh();
        }
    }

    private async Task<bool> WaitIndefinitelyAsync(CancellationToken cancellationToken)
    {
        await _refreshSignal.WaitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private void SignalRefresh()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _ = _refreshSignal.Release();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    internal static bool IsUnavailableWinRtException(Exception ex) =>
        ex is InvalidOperationException
            or COMException
            or UnauthorizedAccessException
            or PlatformNotSupportedException
            or TypeLoadException
            or NotSupportedException;

    private void SafePushTransient(TransientHudPayload payload)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _pushToIsland("hud:transient", payload);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"NotificationBridge push failed: {ex.GetType().Name}");
        }
    }

    public void Dispose()
    {
        Task? worker;

        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            worker = _workerTask;
        }

        _disposeCts.Cancel();
        _backend.Stop();

        bool drained = true;
        if (worker is not null)
        {
            try
            {
                drained = worker.Wait(TimeSpan.FromMilliseconds(500));
            }
            catch (Exception ex) when (ex is AggregateException or OperationCanceledException or ObjectDisposedException)
            {
                drained = true;
            }
        }

        if (drained)
        {
            _disposeCts.Dispose();
            _refreshSignal.Dispose();
        }
    }
}

internal sealed class WinRtNotificationBridgeBackend : INotificationBridgeBackend
{
    private readonly object _lock = new();
    private UserNotificationListener? _listener;
    private Action? _onChanged;

    public bool TryStart(Action onNotificationChanged)
    {
        ArgumentNullException.ThrowIfNull(onNotificationChanged);

        UserNotificationListener? listener = TryAcquireListener();
        if (listener is null)
        {
            return false;
        }

        lock (_lock)
        {
            _listener = listener;
            _onChanged = onNotificationChanged;
        }

        try
        {
            listener.NotificationChanged += OnWinRtNotificationChanged;
            return true;
        }
        catch (Exception ex) when (NotificationBridgeService.IsUnavailableWinRtException(ex))
        {
            Stop();
            return false;
        }
    }

    public async Task<IReadOnlyList<BridgedNotificationCandidate>?> PollNotificationsAsync(
        bool allowRequestAccess,
        CancellationToken cancellationToken)
    {
        UserNotificationListener? listener;
        lock (_lock)
        {
            listener = _listener;
        }

        if (listener is null)
        {
            return null;
        }

        UserNotificationListenerAccessStatus status;
        try
        {
            status = listener.GetAccessStatus();
            if (status == UserNotificationListenerAccessStatus.Unspecified && allowRequestAccess)
            {
                status = await listener.RequestAccessAsync().AsTask(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (NotificationBridgeService.IsUnavailableWinRtException(ex))
        {
            return null;
        }

        if (status != UserNotificationListenerAccessStatus.Allowed)
        {
            return null;
        }

        IReadOnlyList<UserNotification> notifications;
        try
        {
            notifications = await listener.GetNotificationsAsync(NotificationKinds.Toast).AsTask(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (NotificationBridgeService.IsUnavailableWinRtException(ex))
        {
            return null;
        }

        List<BridgedNotificationCandidate> candidates = new(notifications.Count);
        for (int i = 0; i < notifications.Count; i++)
        {
            if (TryExtractCandidate(notifications[i], out BridgedNotificationCandidate? candidate) &&
                candidate is not null)
            {
                candidates.Add(candidate);
            }
        }

        return candidates;
    }

    public void Stop()
    {
        UserNotificationListener? listener;
        lock (_lock)
        {
            listener = _listener;
            _listener = null;
            _onChanged = null;
        }

        if (listener is not null)
        {
            try
            {
                listener.NotificationChanged -= OnWinRtNotificationChanged;
            }
            catch (Exception ex) when (NotificationBridgeService.IsUnavailableWinRtException(ex))
            {
            }
        }
    }

    private void OnWinRtNotificationChanged(UserNotificationListener sender, UserNotificationChangedEventArgs args)
    {
        Action? callback;
        lock (_lock)
        {
            callback = _onChanged;
        }

        callback?.Invoke();
    }

    private static UserNotificationListener? TryAcquireListener()
    {
        try
        {
            return UserNotificationListener.Current;
        }
        catch (Exception ex) when (NotificationBridgeService.IsUnavailableWinRtException(ex))
        {
            return null;
        }
    }

    private static bool TryExtractCandidate(UserNotification notification, out BridgedNotificationCandidate? candidate)
    {
        candidate = null;
        try
        {
            string appName = notification.AppInfo?.DisplayInfo?.DisplayName ?? string.Empty;
            string? aumid = notification.AppInfo?.AppUserModelId;
            NotificationBinding? binding = notification.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric)
                ?? notification.Notification?.Visual?.Bindings?.FirstOrDefault();

            IReadOnlyList<AdaptiveNotificationText>? textElements = binding?.GetTextElements();
            string? title = null;
            string? body = null;

            if (textElements is { Count: > 0 })
            {
                List<string> lines = [];
                for (int i = 0; i < textElements.Count; i++)
                {
                    string? txt = textElements[i]?.Text;
                    if (!string.IsNullOrWhiteSpace(txt))
                    {
                        lines.Add(txt.Trim());
                    }
                }

                if (lines.Count > 0)
                {
                    title = lines[0];
                    if (lines.Count > 1)
                    {
                        body = string.Join(" · ", lines.Skip(1));
                    }
                }
            }

            candidate = new BridgedNotificationCandidate(
                notification.Id,
                appName,
                aumid,
                title,
                body,
                notification.CreationTime);
            return true;
        }
        catch (Exception ex) when (NotificationBridgeService.IsUnavailableWinRtException(ex))
        {
            return false;
        }
    }
}
