using System.IO;
using System.Media;
using System.Text.Json;
using MyPartner.Core.Bridge;
using MyPartner.Core.Calendar;
using MyPartner.Core.Island;
using MyPartner.Core.Repositories;

namespace MyPartner.Host.Services;

internal enum SchedulerChimeKind
{
    Pomodoro,
    Timer,
    Alarm,
    Reminder,
    Wellness,
}

/// <summary>
/// 1-second background scheduler evaluating active/due DB timers &amp; alarms (with Snooze/Dismiss),
/// imminent calendar reminders via <see cref="RecurrenceEngine"/>, wellness nudges (with fullscreen/DND
/// deferral), Pomodoro completion chimes, and audio-only fullscreen alert rules.
/// </summary>
internal sealed class SchedulerService : IAlarmActions, IDisposable
{
    private static readonly TimeSpan AlarmCatchupWindow = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan WellnessStagger = TimeSpan.FromSeconds(5);

    private readonly ProductivityRepository _productivityRepository;
    private readonly CalendarRepository _calendarRepository;
    private readonly Action<string, object> _pushToIsland;
    private readonly SemaphoreSlim? _dbGate;
    private readonly Action<SchedulerChimeKind> _chimePlayer;
    private readonly Func<DateTimeOffset> _utcNowProvider;
    private readonly TimeSpan _tickInterval;
    private readonly SemaphoreSlim _evalGate = new(1, 1);
    private readonly SemaphoreSlim _wakeupSignal = new(0);
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly CancellationToken _lifeToken;
    private readonly object _stateLock = new();

    private readonly HashSet<string> _firedTimerAlarmKeys = [];
    private readonly HashSet<string> _firedReminderKeys = [];
    private readonly Dictionary<long, RingingAlarmState> _ringingAlarms = [];
    private readonly WellnessTracker _waterTracker = new("Drink Water", "Take a sip to stay hydrated");
    private readonly WellnessTracker _eyeTracker = new("20-20-20 Eye Break", "Look 20 ft away for 20 seconds");
    private readonly WellnessTracker _stretchTracker = new("Stretch & Posture", "Roll your shoulders and stand briefly");

    private HostSettingsSnapshot _settings = HostSettingsSnapshot.Default;
    private bool _isFullscreen;
    private bool _isManuallyHidden;
    private DateTimeOffset _lastAnyWellnessSentAt = DateTimeOffset.MinValue;
    private IReadOnlyList<HostLiveActivityPayload> _currentActivities = [];
    private string _lastActivitiesSignature = string.Empty;
    private int _evaluationCount;
    private int _dbQueryCount;
    private readonly bool _useAdaptiveInterval;
    private volatile bool _dataDirty = true;
    private volatile bool _hasActiveCountdown;
    private DateTimeOffset _lastTimersFetchUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastCalendarFetchUtc = DateTimeOffset.MinValue;
    private IReadOnlyList<TimerAlarmItem> _cachedTimersAlarms = [];
    private IReadOnlyList<CalendarEvent> _cachedCalendarEvents = [];
    private Task? _loopTask;
    private bool _started;
    private volatile bool _disposed;

    public SchedulerService(
        ProductivityRepository productivityRepository,
        CalendarRepository calendarRepository,
        Action<string, object> pushToIsland,
        SemaphoreSlim? dbGate = null,
        Action<SchedulerChimeKind>? chimePlayer = null,
        Func<DateTimeOffset>? utcNowProvider = null,
        TimeSpan? tickInterval = null)
    {
        if (tickInterval.HasValue && tickInterval.Value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(tickInterval), "Tick interval must be positive.");
        }

        _productivityRepository = productivityRepository ?? throw new ArgumentNullException(nameof(productivityRepository));
        _calendarRepository = calendarRepository ?? throw new ArgumentNullException(nameof(calendarRepository));
        _pushToIsland = pushToIsland ?? throw new ArgumentNullException(nameof(pushToIsland));
        _dbGate = dbGate;
        _chimePlayer = chimePlayer ?? SynthesizedChimePlayer.Play;
        _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
        _useAdaptiveInterval = !tickInterval.HasValue;
        _tickInterval = tickInterval ?? TimeSpan.FromSeconds(1);
        _lifeToken = _disposeCts.Token;
    }

    internal int EvaluationCount => Volatile.Read(ref _evaluationCount);
    internal int DbQueryCount => Volatile.Read(ref _dbQueryCount);

    public void Start()
    {
        lock (_stateLock)
        {
            if (_disposed || _started)
            {
                return;
            }

            _started = true;
            _loopTask = RunLoopAsync(_lifeToken);
        }
    }

    public void UpdateSettings(HostSettingsSnapshot settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            DateTimeOffset now = _utcNowProvider();
            if (!_settings.WellnessWaterEnabled && settings.WellnessWaterEnabled)
            {
                _waterTracker.ResetBaseline(now);
            }

            if (!_settings.WellnessEyeBreakEnabled && settings.WellnessEyeBreakEnabled)
            {
                _eyeTracker.ResetBaseline(now);
            }

            if (!_settings.WellnessStretchEnabled && settings.WellnessStretchEnabled)
            {
                _stretchTracker.ResetBaseline(now);
            }

            _settings = settings;
        }

        TriggerImmediateRefresh();
    }

    public void SetVisibilityFlags(bool isFullscreen, bool isManuallyHidden)
    {
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _isFullscreen = isFullscreen;
            _isManuallyHidden = isManuallyHidden;
        }
    }

    public void TriggerImmediateRefresh()
    {
        _dataDirty = true;
        if (_disposed || !_started)
        {
            return;
        }

        try
        {
            _ = _wakeupSignal.Release();
        }
        catch (SemaphoreFullException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public IReadOnlyList<HostLiveActivityPayload> GetCurrentActivitiesSnapshot()
    {
        lock (_stateLock)
        {
            return _currentActivities;
        }
    }

    public void NotifyPomodoroLogged(string phase, bool completed)
    {
        if (!completed || _disposed)
        {
            return;
        }

        HostSettingsSnapshot snapshot;
        lock (_stateLock)
        {
            snapshot = _settings;
        }

        if (!snapshot.ModulePomodoroEnabled || snapshot.DndMode)
        {
            return;
        }

        PlayChimeSafely(SchedulerChimeKind.Pomodoro);
    }

    public Task SnoozeAlarmAsync(
        long alarmId,
        int snoozeMinutes,
        CancellationToken cancellationToken = default)
    {
        int clamped = Math.Clamp(snoozeMinutes, 1, 60);
        return SnoozeAlarmAsync(alarmId, TimeSpan.FromMinutes(clamped), cancellationToken);
    }

    public async Task SnoozeAlarmAsync(
        long alarmId,
        TimeSpan? snoozeDuration = null,
        CancellationToken cancellationToken = default)
    {
        TimeSpan duration = snoozeDuration ?? TimeSpan.FromMinutes(5);
        if (duration <= TimeSpan.Zero)
        {
            duration = TimeSpan.FromMinutes(5);
        }

        DateTimeOffset now = _utcNowProvider();
        DateTimeOffset nextTarget = now.Add(duration);

        await RunWithDbGateAsync(async () =>
        {
            TimerAlarmItem? existing = await _productivityRepository.GetTimerAlarmAsync(alarmId, cancellationToken).ConfigureAwait(false);
            if (existing is null)
            {
                return;
            }

            _ = await _productivityRepository.UpdateTimerAlarmAsync(
                alarmId,
                existing.Label,
                existing.DurationSec,
                nextTarget,
                existing.RecurrenceJson,
                enabled: true,
                cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        lock (_stateLock)
        {
            _ = _ringingAlarms.Remove(alarmId);
        }

        _dataDirty = true;
        await EvaluateTickAsync(now, cancellationToken).ConfigureAwait(false);
    }

    public async Task DismissAlarmAsync(long alarmId, CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = _utcNowProvider();

        await RunWithDbGateAsync(async () =>
        {
            TimerAlarmItem? existing = await _productivityRepository.GetTimerAlarmAsync(alarmId, cancellationToken).ConfigureAwait(false);
            if (existing is null)
            {
                return;
            }

            DateTimeOffset? nextTarget = ComputeNextAlarmOccurrence(existing.TargetTime, existing.RecurrenceJson, now);
            bool nextEnabled = nextTarget.HasValue;

            _ = await _productivityRepository.UpdateTimerAlarmAsync(
                alarmId,
                existing.Label,
                existing.DurationSec,
                nextTarget ?? existing.TargetTime,
                existing.RecurrenceJson,
                enabled: nextEnabled,
                cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        lock (_stateLock)
        {
            _ = _ringingAlarms.Remove(alarmId);
        }

        _dataDirty = true;
        await EvaluateTickAsync(now, cancellationToken).ConfigureAwait(false);
    }

    internal Task EvaluateTickAsync(DateTimeOffset now, CancellationToken cancellationToken = default) =>
        EvaluateTickAsync(now, useCachedDb: false, cancellationToken);

    internal async Task EvaluateTickAsync(DateTimeOffset now, bool useCachedDb, CancellationToken cancellationToken = default)
    {
        if (_disposed || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        bool gateAcquired = false;
        CancellationTokenSource? linkedCts = null;

        try
        {
            CancellationToken effectiveToken = _lifeToken;
            if (cancellationToken.CanBeCanceled)
            {
                linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_lifeToken, cancellationToken);
                effectiveToken = linkedCts.Token;
            }

            await _evalGate.WaitAsync(effectiveToken).ConfigureAwait(false);
            gateAcquired = true;

            if (_disposed || effectiveToken.IsCancellationRequested)
            {
                return;
            }

            HostSettingsSnapshot settings;
            bool isFullscreen;
            bool isManuallyHidden;
            lock (_stateLock)
            {
                settings = _settings;
                isFullscreen = _isFullscreen;
                isManuallyHidden = _isManuallyHidden;
            }

            bool refreshTimers = !useCachedDb || _dataDirty || (now - _lastTimersFetchUtc >= TimeSpan.FromSeconds(60));
            IReadOnlyList<TimerAlarmItem> timersAlarms;
            if (!settings.ModuleTimersAlarmsEnabled)
            {
                timersAlarms = [];
                _cachedTimersAlarms = [];
            }
            else if (refreshTimers)
            {
                _ = Interlocked.Increment(ref _dbQueryCount);
                timersAlarms = await RunWithDbGateAsync(() => _productivityRepository.ListTimersAlarmsAsync(effectiveToken), effectiveToken).ConfigureAwait(false);
                _cachedTimersAlarms = timersAlarms;
                _lastTimersFetchUtc = now;
            }
            else
            {
                timersAlarms = _cachedTimersAlarms;
            }

            bool refreshCalendar = !useCachedDb || _dataDirty || (now - _lastCalendarFetchUtc >= TimeSpan.FromSeconds(60));
            IReadOnlyList<CalendarEvent> calendarEvents;
            if (!settings.ModuleCalendarEnabled)
            {
                calendarEvents = [];
                _cachedCalendarEvents = [];
            }
            else if (refreshCalendar)
            {
                _ = Interlocked.Increment(ref _dbQueryCount);
                calendarEvents = await RunWithDbGateAsync(() => _calendarRepository.ListRangeAsync(now.AddMinutes(-5), now.AddHours(3), effectiveToken), effectiveToken).ConfigureAwait(false);
                _cachedCalendarEvents = calendarEvents;
                _lastCalendarFetchUtc = now;
            }
            else
            {
                calendarEvents = _cachedCalendarEvents;
            }

            if (refreshTimers && refreshCalendar)
            {
                _dataDirty = false;
            }

            var visibilityContext = new IslandVisibilityContext(
                IsFullscreen: isFullscreen,
                IsManuallyHidden: isManuallyHidden,
                SummonedOverFullscreen: false,
                IsExpanded: false,
                WakeOnAlarm: settings.WakeOnAlarm);

            bool suppressVisualTransient = ActivityPriorityEngine.ShouldSuppressVisualTransient(visibilityContext);
            List<LiveActivity> domainActivities = [];
            List<HostLiveActivityPayload> nextPayloads = [];
            List<TransientHudPayload> transientsToEmit = [];
            List<SchedulerChimeKind> chimesToPlay = [];

            // 1. Evaluate Timers & Alarms.
            List<long> timersToDisable = [];
            EvaluateTimersAndAlarms(
                timersAlarms,
                now,
                settings.ModuleTimersAlarmsEnabled,
                settings.DndMode,
                suppressVisualTransient,
                domainActivities,
                nextPayloads,
                transientsToEmit,
                chimesToPlay,
                timersToDisable);

            if (timersToDisable.Count > 0)
            {
                await DisableCompletedOneShotTimersAsync(timersToDisable, effectiveToken).ConfigureAwait(false);
            }

            // 2. Evaluate Imminent Calendar Reminders via RecurrenceEngine.
            if (settings.ModuleCalendarEnabled && calendarEvents.Count > 0)
            {
                EvaluateImminentCalendar(
                    calendarEvents,
                    now,
                    settings,
                    suppressVisualTransient,
                    domainActivities,
                    nextPayloads,
                    transientsToEmit,
                    chimesToPlay);
            }

            // 3. Evaluate Wellness Nudges (suppressed & deferred while Fullscreen or DND).
            EvaluateWellnessNudges(
                now,
                settings,
                isFullscreen,
                isManuallyHidden,
                transientsToEmit,
                chimesToPlay);

            // 4. Honor ActivityPriorityEngine fullscreen/hidden audio-only decision.
            _ = ActivityPriorityEngine.ResolveSlots(domainActivities, secondaryCycleIndex: 0, visibilityContext);

            bool hasImminentTimer = false;
            for (int i = 0; i < timersAlarms.Count; i++)
            {
                TimerAlarmItem t = timersAlarms[i];
                if (t.Enabled && t.TargetTime.HasValue && (t.TargetTime.Value - now).TotalSeconds <= 90)
                {
                    hasImminentTimer = true;
                    break;
                }
            }

            _hasActiveCountdown = domainActivities.Count > 0 || hasImminentTimer;

            bool activitiesChanged;
            string signature = BuildActivitiesSignature(nextPayloads);
            lock (_stateLock)
            {
                activitiesChanged = !string.Equals(_lastActivitiesSignature, signature, StringComparison.Ordinal);
                _currentActivities = nextPayloads;
                _lastActivitiesSignature = signature;
            }

            if (activitiesChanged)
            {
                SafePush("activities:updated", new { activities = nextPayloads });
            }

            for (int i = 0; i < chimesToPlay.Count; i++)
            {
                PlayChimeSafely(chimesToPlay[i]);
            }

            for (int i = 0; i < transientsToEmit.Count; i++)
            {
                SafePush("hud:transient", transientsToEmit[i]);
            }

            _ = Interlocked.Increment(ref _evaluationCount);
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown or cancellation.
        }
        catch (ObjectDisposedException)
        {
            // Service disposed concurrently.
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"SchedulerService tick failed: {ex.Message}");
        }
        finally
        {
            if (gateAcquired)
            {
                try
                {
                    _evalGate.Release();
                }
                catch (ObjectDisposedException)
                {
                }
            }

            linkedCts?.Dispose();
        }
    }

    private void EvaluateTimersAndAlarms(
        IReadOnlyList<TimerAlarmItem> items,
        DateTimeOffset now,
        bool moduleEnabled,
        bool dndMode,
        bool suppressVisualTransient,
        List<LiveActivity> domainActivities,
        List<HostLiveActivityPayload> payloads,
        List<TransientHudPayload> transients,
        List<SchedulerChimeKind> chimes,
        List<long> timersToDisable)
    {
        if (!moduleEnabled)
        {
            lock (_stateLock)
            {
                _ringingAlarms.Clear();
            }

            return;
        }

        var enabledIds = new HashSet<long>();

        for (int i = 0; i < items.Count; i++)
        {
            TimerAlarmItem item = items[i];
            if (!item.Enabled || !item.TargetTime.HasValue)
            {
                continue;
            }

            _ = enabledIds.Add(item.Id);
            DateTimeOffset target = item.TargetTime.Value;
            string label = string.IsNullOrWhiteSpace(item.Label)
                ? (item.Kind == "alarm" ? "Alarm" : "Timer")
                : item.Label.Trim();

            if (string.Equals(item.Kind, "timer", StringComparison.Ordinal))
            {
                if (target > now)
                {
                    int remaining = Math.Max(1, (int)Math.Ceiling((target - now).TotalSeconds));
                    string id = $"host-timer-{item.Id}";
                    domainActivities.Add(new LiveActivity(id, LiveActivityKind.Timer, label, IsActive: true, TriggerAt: target, RemainingSeconds: remaining));
                    payloads.Add(new HostLiveActivityPayload(id, nameof(LiveActivityKind.Timer), label, IsActive: true, TriggerAt: target, RemainingSeconds: remaining));
                }
                else
                {
                    string key = $"timer:{item.Id}:{target.UtcTicks}";
                    bool firstFire;
                    lock (_stateLock)
                    {
                        firstFire = _firedTimerAlarmKeys.Add(key);
                    }

                    if (firstFire)
                    {
                        bool withinCatchup = (now - target) <= AlarmCatchupWindow;
                        if (withinCatchup && !dndMode)
                        {
                            chimes.Add(SchedulerChimeKind.Timer);
                            if (!suppressVisualTransient)
                            {
                                transients.Add(new TransientHudPayload(
                                    Kind: "wellness",
                                    Label: "Timer finished",
                                    Title: label));
                            }
                        }

                        timersToDisable.Add(item.Id);
                    }
                }
            }
            else if (string.Equals(item.Kind, "alarm", StringComparison.Ordinal))
            {
                if (target <= now && (now - target) <= AlarmCatchupWindow)
                {
                    string key = $"alarm:{item.Id}:{target.UtcTicks}";
                    bool firstFire;
                    lock (_stateLock)
                    {
                        firstFire = _firedTimerAlarmKeys.Add(key);
                        if (firstFire)
                        {
                            _ringingAlarms[item.Id] = new RingingAlarmState(item.Id, label, target);
                        }
                    }

                    if (firstFire)
                    {
                        chimes.Add(SchedulerChimeKind.Alarm);
                    }
                }
            }
        }

        lock (_stateLock)
        {
            List<long>? toClear = null;
            foreach (KeyValuePair<long, RingingAlarmState> kv in _ringingAlarms)
            {
                if (!enabledIds.Contains(kv.Key))
                {
                    toClear ??= [];
                    toClear.Add(kv.Key);
                    continue;
                }

                // Clear active ringing state if item's target time was snoozed forward into the future.
                TimerAlarmItem? current = items.FirstOrDefault(x => x.Id == kv.Key);
                if (current?.TargetTime is { } curTarget && curTarget > now)
                {
                    toClear ??= [];
                    toClear.Add(kv.Key);
                    continue;
                }

                string id = $"host-alarm-{kv.Value.AlarmId}";
                domainActivities.Add(new LiveActivity(
                    id,
                    LiveActivityKind.Alarm,
                    kv.Value.Label,
                    Subtitle: "Alarm",
                    IsActive: true,
                    IsActionableAlert: true,
                    TriggerAt: kv.Value.TargetTime,
                    RemainingSeconds: 0));
                payloads.Add(new HostLiveActivityPayload(
                    id,
                    nameof(LiveActivityKind.Alarm),
                    kv.Value.Label,
                    Subtitle: "Alarm",
                    IsActive: true,
                    IsActionableAlert: true,
                    TriggerAt: kv.Value.TargetTime,
                    RemainingSeconds: 0));
            }

            if (toClear is not null)
            {
                for (int i = 0; i < toClear.Count; i++)
                {
                    _ = _ringingAlarms.Remove(toClear[i]);
                }
            }
        }
    }

    private void EvaluateImminentCalendar(
        IReadOnlyList<CalendarEvent> events,
        DateTimeOffset now,
        HostSettingsSnapshot settings,
        bool suppressVisualTransient,
        List<LiveActivity> domainActivities,
        List<HostLiveActivityPayload> payloads,
        List<TransientHudPayload> transients,
        List<SchedulerChimeKind> chimes)
    {
        IReadOnlyList<ImminentAgendaItem> imminent = RecurrenceEngine.FindImminentEvents(events, now);
        for (int i = 0; i < imminent.Count; i++)
        {
            ImminentAgendaItem item = imminent[i];
            int remainingSeconds = Math.Max(0, (int)Math.Ceiling(item.StartsIn.TotalSeconds));
            string id = $"agenda-{item.Event.Id}-{item.StartAt.UtcTicks}";
            string title = settings.PrivacyMode ? "Upcoming Event" : item.Event.Title;
            string? subtitle = settings.PrivacyMode || string.IsNullOrWhiteSpace(item.Event.Notes)
                ? null
                : item.Event.Notes;

            domainActivities.Add(new LiveActivity(
                id,
                LiveActivityKind.Agenda,
                title,
                Subtitle: subtitle,
                IsActive: true,
                TriggerAt: item.StartAt,
                RemainingSeconds: remainingSeconds));

            payloads.Add(new HostLiveActivityPayload(
                id,
                nameof(LiveActivityKind.Agenda),
                title,
                Subtitle: subtitle,
                IsActive: true,
                TriggerAt: item.StartAt,
                RemainingSeconds: remainingSeconds));

            string dedupKey = $"cal:{item.Event.Id}:{item.StartAt.UtcTicks}";
            bool firstReminder;
            lock (_stateLock)
            {
                firstReminder = _firedReminderKeys.Add(dedupKey);
                if (_firedReminderKeys.Count > 1024)
                {
                    _firedReminderKeys.Clear();
                    _ = _firedReminderKeys.Add(dedupKey);
                }
            }

            if (firstReminder && !settings.DndMode)
            {
                chimes.Add(SchedulerChimeKind.Reminder);
                if (!suppressVisualTransient)
                {
                    string startsInLabel = remainingSeconds < 60
                        ? "Starting now"
                        : $"Starts in {Math.Max(1, (int)Math.Ceiling(remainingSeconds / 60.0))}m";
                    transients.Add(new TransientHudPayload(
                        Kind: "notification",
                        AppName: "MyPartner Agenda",
                        Title: title,
                        Body: startsInLabel));
                }
            }
        }
    }

    private void EvaluateWellnessNudges(
        DateTimeOffset now,
        HostSettingsSnapshot settings,
        bool isFullscreen,
        bool isManuallyHidden,
        List<TransientHudPayload> transients,
        List<SchedulerChimeKind> chimes)
    {
        bool suppressed = isFullscreen || isManuallyHidden || settings.DndMode;

        lock (_stateLock)
        {
            EvaluateSingleWellnessLocked(
                _waterTracker,
                settings.WellnessWaterEnabled,
                settings.WellnessWaterMinutes,
                now,
                suppressed,
                transients,
                chimes);

            EvaluateSingleWellnessLocked(
                _eyeTracker,
                settings.WellnessEyeBreakEnabled,
                settings.WellnessEyeBreakMinutes,
                now,
                suppressed,
                transients,
                chimes);

            EvaluateSingleWellnessLocked(
                _stretchTracker,
                settings.WellnessStretchEnabled,
                settings.WellnessStretchMinutes,
                now,
                suppressed,
                transients,
                chimes);
        }
    }

    private void EvaluateSingleWellnessLocked(
        WellnessTracker tracker,
        bool enabled,
        int intervalMinutes,
        DateTimeOffset now,
        bool suppressed,
        List<TransientHudPayload> transients,
        List<SchedulerChimeKind> chimes)
    {
        if (!enabled)
        {
            tracker.Clear();
            return;
        }

        if (!tracker.LastTriggeredAt.HasValue)
        {
            tracker.ResetBaseline(now);
            return;
        }

        TimeSpan interval = TimeSpan.FromMinutes(Math.Clamp(intervalMinutes, 1, 480));
        if (now - tracker.LastTriggeredAt.Value >= interval)
        {
            tracker.IsPending = true;
        }

        if (!tracker.IsPending || suppressed)
        {
            return;
        }

        if (_lastAnyWellnessSentAt != DateTimeOffset.MinValue &&
            now - _lastAnyWellnessSentAt < WellnessStagger)
        {
            return;
        }

        tracker.IsPending = false;
        tracker.LastTriggeredAt = now;
        _lastAnyWellnessSentAt = now;

        transients.Add(new TransientHudPayload(
            Kind: "wellness",
            Label: tracker.Label,
            Title: tracker.Title));
        chimes.Add(SchedulerChimeKind.Wellness);
    }

    private async Task DisableCompletedOneShotTimersAsync(List<long> timerIds, CancellationToken cancellationToken)
    {
        await RunWithDbGateAsync(async () =>
        {
            for (int i = 0; i < timerIds.Count; i++)
            {
                long id = timerIds[i];
                TimerAlarmItem? existing = await _productivityRepository.GetTimerAlarmAsync(id, cancellationToken).ConfigureAwait(false);
                if (existing is not null && existing.Enabled)
                {
                    _ = await _productivityRepository.UpdateTimerAlarmAsync(
                        id,
                        existing.Label,
                        existing.DurationSec,
                        existing.TargetTime,
                        existing.RecurrenceJson,
                        enabled: false,
                        cancellationToken).ConfigureAwait(false);
                    _dataDirty = true;
                }
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    internal static DateTimeOffset? ComputeNextAlarmOccurrence(
        DateTimeOffset? currentTarget,
        string? recurrenceJson,
        DateTimeOffset now)
    {
        if (!currentTarget.HasValue || string.IsNullOrWhiteSpace(recurrenceJson))
        {
            return null;
        }

        string trimmed = recurrenceJson.Trim();
        if (string.Equals(trimmed, "daily", StringComparison.OrdinalIgnoreCase))
        {
            DateTimeOffset next = currentTarget.Value;
            if (next <= now)
            {
                long wholeDaysBehind = (long)Math.Floor((now - next).TotalDays);
                next = next.AddDays(wholeDaysBehind + 1);
                while (next <= now)
                {
                    next = next.AddDays(1);
                }
            }

            return next;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
            {
                var days = new HashSet<DayOfWeek>();
                foreach (JsonElement elem in doc.RootElement.EnumerateArray())
                {
                    if (elem.ValueKind == JsonValueKind.String && TryParseDayOfWeek(elem.GetString(), out DayOfWeek dow))
                    {
                        _ = days.Add(dow);
                    }
                }

                if (days.Count > 0)
                {
                    DateTimeOffset candidate = currentTarget.Value;
                    if (candidate < now.AddDays(-1))
                    {
                        long wholeDaysBehind = (long)Math.Floor((now - candidate).TotalDays);
                        candidate = candidate.AddDays(wholeDaysBehind - 1);
                    }

                    for (int i = 0; i < 14; i++)
                    {
                        candidate = candidate.AddDays(1);
                        if (candidate > now && days.Contains(candidate.LocalDateTime.DayOfWeek))
                        {
                            return candidate;
                        }
                    }
                }
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    private static bool TryParseDayOfWeek(string? raw, out DayOfWeek dayOfWeek)
    {
        dayOfWeek = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        return raw.Trim().ToLowerInvariant() switch
        {
            "sun" or "sunday" => Assign(DayOfWeek.Sunday, out dayOfWeek),
            "mon" or "monday" => Assign(DayOfWeek.Monday, out dayOfWeek),
            "tue" or "tues" or "tuesday" => Assign(DayOfWeek.Tuesday, out dayOfWeek),
            "wed" or "wednesday" => Assign(DayOfWeek.Wednesday, out dayOfWeek),
            "thu" or "thur" or "thurs" or "thursday" => Assign(DayOfWeek.Thursday, out dayOfWeek),
            "fri" or "friday" => Assign(DayOfWeek.Friday, out dayOfWeek),
            "sat" or "saturday" => Assign(DayOfWeek.Saturday, out dayOfWeek),
            _ => false,
        };

        static bool Assign(DayOfWeek value, out DayOfWeek target)
        {
            target = value;
            return true;
        }
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await EvaluateTickAsync(_utcNowProvider(), useCachedDb: true, cancellationToken).ConfigureAwait(false);

            while (!cancellationToken.IsCancellationRequested && !_disposed)
            {
                TimeSpan wait = _useAdaptiveInterval
                    ? (_hasActiveCountdown ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(5))
                    : _tickInterval;
                bool signaled = await _wakeupSignal.WaitAsync(wait, cancellationToken).ConfigureAwait(false);
                if (signaled)
                {
                    while (_wakeupSignal.Wait(0))
                    {
                    }
                }

                if (cancellationToken.IsCancellationRequested || _disposed)
                {
                    break;
                }

                await EvaluateTickAsync(_utcNowProvider(), useCachedDb: true, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"SchedulerService loop exited: {ex.Message}");
        }
    }

    private async Task<T> RunWithDbGateAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken)
    {
        if (_dbGate is null)
        {
            return await operation().ConfigureAwait(false);
        }

        bool acquired = false;
        try
        {
            await _dbGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            return await operation().ConfigureAwait(false);
        }
        catch (ObjectDisposedException ex)
        {
            throw new OperationCanceledException("Database gate has been disposed.", ex, cancellationToken);
        }
        finally
        {
            if (acquired)
            {
                try
                {
                    _dbGate.Release();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }
    }

    private async Task RunWithDbGateAsync(Func<Task> operation, CancellationToken cancellationToken)
    {
        if (_dbGate is null)
        {
            await operation().ConfigureAwait(false);
            return;
        }

        bool acquired = false;
        try
        {
            await _dbGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            await operation().ConfigureAwait(false);
        }
        catch (ObjectDisposedException ex)
        {
            throw new OperationCanceledException("Database gate has been disposed.", ex, cancellationToken);
        }
        finally
        {
            if (acquired)
            {
                try
                {
                    _dbGate.Release();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }
    }

    private void PlayChimeSafely(SchedulerChimeKind kind)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _chimePlayer(kind);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Chime playback failed safely: {ex.Message}");
        }
    }

    private void SafePush(string type, object payload)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _pushToIsland(type, payload);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Scheduler push failed: {ex.Message}");
        }
    }

    private static string BuildActivitiesSignature(IReadOnlyList<HostLiveActivityPayload> items)
    {
        if (items.Count == 0)
        {
            return string.Empty;
        }

        return string.Join(
            '|',
            items.Select(static a =>
                $"{a.Id}:{a.Kind}:{a.Title}:{a.IsActive}:{a.IsActionableAlert}:{a.RemainingSeconds}"));
    }

    public void Dispose()
    {
        Task? loopTask;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            loopTask = _loopTask;
        }

        _disposeCts.Cancel();

        bool drained = true;
        if (loopTask is not null)
        {
            try
            {
                drained = loopTask.Wait(TimeSpan.FromMilliseconds(500));
            }
            catch (Exception ex) when (ex is AggregateException or OperationCanceledException or ObjectDisposedException)
            {
                drained = true;
            }
        }

        if (drained)
        {
            _disposeCts.Dispose();
            _evalGate.Dispose();
            _wakeupSignal.Dispose();
        }
    }

    private sealed record RingingAlarmState(long AlarmId, string Label, DateTimeOffset TargetTime);

    private sealed class WellnessTracker(string title, string label)
    {
        public string Title { get; } = title;
        public string Label { get; } = label;
        public DateTimeOffset? LastTriggeredAt { get; set; }
        public bool IsPending { get; set; }

        public void ResetBaseline(DateTimeOffset now)
        {
            LastTriggeredAt = now;
            IsPending = false;
        }

        public void Clear()
        {
            LastTriggeredAt = null;
            IsPending = false;
        }
    }

    /// <summary>
    /// Synthesizes gentle multi-note sine chimes as PCM WAV streams in memory (zero external audio files).
    /// </summary>
    private static class SynthesizedChimePlayer
    {
        private static readonly byte[] PomodoroWav = BuildToneSequenceWav([(523.25, 160), (659.25, 220)], amplitude: 0.22);
        private static readonly byte[] TimerWav = BuildToneSequenceWav([(587.33, 140), (880.0, 220)], amplitude: 0.24);
        private static readonly byte[] AlarmWav = BuildToneSequenceWav([(659.25, 180), (783.99, 180), (1046.5, 260)], amplitude: 0.28);
        private static readonly byte[] ReminderWav = BuildToneSequenceWav([(523.25, 130), (659.25, 160)], amplitude: 0.18);
        private static readonly byte[] WellnessWav = BuildToneSequenceWav([(440.0, 140), (554.37, 180)], amplitude: 0.14);

        public static void Play(SchedulerChimeKind kind)
        {
            byte[] wav = kind switch
            {
                SchedulerChimeKind.Pomodoro => PomodoroWav,
                SchedulerChimeKind.Timer => TimerWav,
                SchedulerChimeKind.Alarm => AlarmWav,
                SchedulerChimeKind.Reminder => ReminderWav,
                SchedulerChimeKind.Wellness => WellnessWav,
                _ => ReminderWav,
            };

            _ = Task.Run(() =>
            {
                try
                {
                    using var stream = new MemoryStream(wav, writable: false);
                    using var player = new SoundPlayer(stream);
                    player.PlaySync();
                }
                catch
                {
                    // Audio device unavailable or headless host; ignore gracefully.
                }
            });
        }

        private static byte[] BuildToneSequenceWav((double FreqHz, int DurationMs)[] notes, double amplitude)
        {
            const int sampleRate = 22_050;
            const short channels = 1;
            const short bitsPerSample = 16;

            int totalSamples = 0;
            foreach ((_, int durMs) in notes)
            {
                totalSamples += (sampleRate * durMs) / 1000;
            }

            int dataSize = totalSamples * sizeof(short);
            using var ms = new MemoryStream(44 + dataSize);
            using var writer = new BinaryWriter(ms);

            // RIFF WAV header
            writer.Write("RIFF"u8);
            writer.Write(36 + dataSize);
            writer.Write("WAVE"u8);
            writer.Write("fmt "u8);
            writer.Write(16);
            writer.Write((short)1);
            writer.Write(channels);
            writer.Write(sampleRate);
            writer.Write(sampleRate * channels * (bitsPerSample / 8));
            writer.Write((short)(channels * (bitsPerSample / 8)));
            writer.Write(bitsPerSample);
            writer.Write("data"u8);
            writer.Write(dataSize);

            foreach ((double freqHz, int durMs) in notes)
            {
                int count = (sampleRate * durMs) / 1000;
                int attackSamples = Math.Max(1, sampleRate / 100);
                for (int i = 0; i < count; i++)
                {
                    double t = (double)i / sampleRate;
                    double attack = i < attackSamples ? (double)i / attackSamples : 1.0;
                    double decay = Math.Exp(-4.0 * i / Math.Max(1, count));
                    double sample = Math.Sin(2.0 * Math.PI * freqHz * t) * amplitude * attack * decay;
                    short pcm = (short)Math.Clamp(sample * short.MaxValue, short.MinValue, short.MaxValue);
                    writer.Write(pcm);
                }
            }

            writer.Flush();
            return ms.ToArray();
        }
    }
}
