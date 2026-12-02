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
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    private readonly Action<string, object> _pushToIsland;
    private readonly NotificationBridgeState _ramState = new();
    private readonly SemaphoreSlim _refreshSignal = new(0, 1);
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly CancellationToken _lifeToken;
    private readonly object _stateLock = new();

    private HostSettingsSnapshot _settings = HostSettingsSnapshot.Default;
    private UserNotificationListener? _listener;
    private Task? _workerTask;
    private bool _started;
    private bool _accessRequested;
    private bool _baselineCaptured;
    private volatile bool _disposed;

    public NotificationBridgeService(Action<string, object> pushToIsland)
    {
        _pushToIsland = pushToIsland ?? throw new ArgumentNullException(nameof(pushToIsland));
        _lifeToken = _disposeCts.Token;
    }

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
            UserNotificationListener? listener = TryAcquireListener();
            if (listener is null)
            {
                return;
            }

            bool registered = false;
            lock (_stateLock)
            {
                if (!_disposed)
                {
                    _listener = listener;
                    registered = true;
                }
            }

            if (!registered)
            {
                return;
            }

            try
            {
                listener.NotificationChanged += OnNotificationChanged;
            }
            catch (Exception ex) when (IsUnavailableWinRtException(ex))
            {
                return;
            }

            await PollOnceAsync(listener, cancellationToken).ConfigureAwait(false);

            using var timer = new PeriodicTimer(PollInterval);
            while (!cancellationToken.IsCancellationRequested)
            {
                Task waitSignal = _refreshSignal.WaitAsync(cancellationToken);
                Task waitTick = timer.WaitForNextTickAsync(cancellationToken).AsTask();
                _ = await Task.WhenAny(waitSignal, waitTick).ConfigureAwait(false);

                if (cancellationToken.IsCancellationRequested || _disposed)
                {
                    break;
                }

                await PollOnceAsync(listener, cancellationToken).ConfigureAwait(false);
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

    private async Task PollOnceAsync(UserNotificationListener listener, CancellationToken cancellationToken)
    {
        HostSettingsSnapshot snapshot;
        bool alreadyRequested;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            snapshot = _settings;
            alreadyRequested = _accessRequested;
        }

        UserNotificationListenerAccessStatus status;
        try
        {
            status = listener.GetAccessStatus();
            if (status == UserNotificationListenerAccessStatus.Unspecified &&
                snapshot.NotificationsBridgeEnabled &&
                !alreadyRequested)
            {
                lock (_stateLock)
                {
                    _accessRequested = true;
                }

                status = await listener.RequestAccessAsync().AsTask(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (IsUnavailableWinRtException(ex))
        {
            return;
        }

        if (status != UserNotificationListenerAccessStatus.Allowed)
        {
            return;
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
        catch (Exception ex) when (IsUnavailableWinRtException(ex))
        {
            return;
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

    private void OnNotificationChanged(UserNotificationListener sender, UserNotificationChangedEventArgs args)
    {
        if (!_disposed)
        {
            SignalRefresh();
        }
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
        catch (SemaphoreFullException)
        {
            // Signal already queued.
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static UserNotificationListener? TryAcquireListener()
    {
        try
        {
            return UserNotificationListener.Current;
        }
        catch (Exception ex) when (IsUnavailableWinRtException(ex))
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
        catch (Exception ex) when (IsUnavailableWinRtException(ex))
        {
            return false;
        }
    }

    private static bool IsUnavailableWinRtException(Exception ex) =>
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
        UserNotificationListener? listener;
        Task? worker;

        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            listener = _listener;
            _listener = null;
            worker = _workerTask;
        }

        _disposeCts.Cancel();

        if (listener is not null)
        {
            try
            {
                listener.NotificationChanged -= OnNotificationChanged;
            }
            catch (Exception ex) when (IsUnavailableWinRtException(ex))
            {
            }
        }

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
