using System.IO;
using Microsoft.Data.Sqlite;
using MyPartner.Core.Repositories;
using MyPartner.Core.Storage;
using MyPartner.Host.Services;
using Xunit;

namespace MyPartner.Host.Tests.Services;

public sealed class SchedulerServiceTests : IAsyncLifetime
{
    private string _tempDir = string.Empty;
    private SqliteConnection _connection = null!;
    private ProductivityRepository _productivityRepo = null!;
    private CalendarRepository _calendarRepo = null!;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mypartner-sched-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _connection = await MyPartnerDatabase.InitializeAsync(Path.Combine(_tempDir, "test.db"));
        _productivityRepo = new ProductivityRepository(_connection);
        _calendarRepo = new CalendarRepository(_connection);
    }

    public async Task DisposeAsync()
    {
        SqliteConnection.ClearPool(_connection);
        await _connection.DisposeAsync();
        if (Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public async Task WellnessNudges_SuppressDuringDndAndFullscreenAndDeferUntilCleared()
    {
        DateTimeOffset now = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);
        List<(string Type, object Payload)> pushes = [];
        List<SchedulerChimeKind> chimes = [];

        using var scheduler = new SchedulerService(
            _productivityRepo,
            _calendarRepo,
            (t, p) => pushes.Add((t, p)),
            chimePlayer: kind => chimes.Add(kind),
            utcNowProvider: () => now);

        scheduler.UpdateSettings(HostSettingsSnapshot.Default with
        {
            WellnessWaterEnabled = true,
            WellnessWaterMinutes = 30,
            WellnessEyeBreakEnabled = false,
            WellnessStretchEnabled = false,
            DndMode = false,
        });

        // Baseline tick initializes wellness clocks without firing immediately.
        await scheduler.EvaluateTickAsync(now);
        Assert.Empty(pushes);

        // Advance 31m while in Fullscreen -> suppressed & deferred.
        now = now.AddMinutes(31);
        scheduler.SetVisibilityFlags(isFullscreen: true, isManuallyHidden: false);
        await scheduler.EvaluateTickAsync(now);
        Assert.DoesNotContain(pushes, p => p.Type == "hud:transient");

        // Exit fullscreen while DND is enabled -> still suppressed & deferred.
        scheduler.SetVisibilityFlags(isFullscreen: false, isManuallyHidden: false);
        scheduler.UpdateSettings(HostSettingsSnapshot.Default with
        {
            WellnessWaterEnabled = true,
            WellnessWaterMinutes = 30,
            WellnessEyeBreakEnabled = false,
            WellnessStretchEnabled = false,
            DndMode = true,
        });
        await scheduler.EvaluateTickAsync(now.AddSeconds(2));
        Assert.DoesNotContain(pushes, p => p.Type == "hud:transient");

        // Disable DND -> deferred water nudge fires immediately.
        scheduler.UpdateSettings(HostSettingsSnapshot.Default with
        {
            WellnessWaterEnabled = true,
            WellnessWaterMinutes = 30,
            WellnessEyeBreakEnabled = false,
            WellnessStretchEnabled = false,
            DndMode = false,
        });
        await scheduler.EvaluateTickAsync(now.AddSeconds(4));

        TransientHudPayload waterToast = Assert.IsType<TransientHudPayload>(
            Assert.Single(pushes, p => p.Type == "hud:transient").Payload);
        Assert.Equal("wellness", waterToast.Kind);
        Assert.Contains("Water", waterToast.Title, StringComparison.OrdinalIgnoreCase);

        // Next tick 10s later must NOT re-fire until another 30 minutes pass.
        pushes.Clear();
        await scheduler.EvaluateTickAsync(now.AddSeconds(14));
        Assert.DoesNotContain(pushes, p => p.Type == "hud:transient");
    }

    [Fact]
    public async Task CalendarReminders_UpdateLiveAgendaAndFireOncePerOccurrence()
    {
        DateTimeOffset now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
        List<(string Type, object Payload)> pushes = [];
        List<SchedulerChimeKind> chimes = [];

        await _calendarRepo.UpsertAsync(new CalendarEvent(
            Id: 0,
            Title: "Design Review",
            Notes: "Room 4B",
            StartAt: now.AddMinutes(10),
            EndAt: now.AddMinutes(40),
            Recurrence: "daily",
            ReminderMinutes: 15,
            Source: "local",
            ExternalUid: null));

        using var scheduler = new SchedulerService(
            _productivityRepo,
            _calendarRepo,
            (t, p) => pushes.Add((t, p)),
            chimePlayer: kind => chimes.Add(kind),
            utcNowProvider: () => now);

        // Tick 1: event starts in 10m (within 15m reminder window) -> emits Agenda live activity & 1 reminder transient + chime.
        await scheduler.EvaluateTickAsync(now);

        Assert.Contains(pushes, p => p.Type == "activities:updated");
        var activityList = Assert.Single(scheduler.GetCurrentActivitiesSnapshot());
        Assert.Equal("Agenda", activityList.Kind);
        Assert.Equal("Design Review", activityList.Title);
        Assert.Equal(600, activityList.RemainingSeconds);

        Assert.Single(chimes, c => c == SchedulerChimeKind.Reminder);
        Assert.Single(pushes, p => p.Type == "hud:transient");

        // Tick 2 (1s later): must NOT duplicate reminder chime or transient for same occurrence.
        pushes.Clear();
        chimes.Clear();
        await scheduler.EvaluateTickAsync(now.AddSeconds(1));
        Assert.Empty(chimes);
        Assert.DoesNotContain(pushes, p => p.Type == "hud:transient");

        // Next day same occurrence window: fires cleanly for the new occurrence.
        DateTimeOffset nextDay = now.AddDays(1);
        await scheduler.EvaluateTickAsync(nextDay);
        Assert.Single(chimes, c => c == SchedulerChimeKind.Reminder);
    }

    [Fact]
    public async Task TimersAlarms_TriggerOnceSupportSnoozeDismissAndHonorFullscreenAudioOnly()
    {
        DateTimeOffset now = new(2026, 12, 2, 14, 0, 0, TimeSpan.Zero);
        List<(string Type, object Payload)> pushes = [];
        List<SchedulerChimeKind> chimes = [];

        TimerAlarmItem alarm = await _productivityRepo.CreateTimerAlarmAsync(
            kind: "alarm",
            label: "Standup Alarm",
            durationSec: null,
            targetTime: now.AddSeconds(5),
            enabled: true);

        using var scheduler = new SchedulerService(
            _productivityRepo,
            _calendarRepo,
            (t, p) => pushes.Add((t, p)),
            chimePlayer: kind => chimes.Add(kind),
            utcNowProvider: () => now);

        // Before alarm target time -> not ringing yet.
        await scheduler.EvaluateTickAsync(now);
        Assert.Empty(chimes);

        // Trigger while Fullscreen is active -> MUST play audio chime only and suppress visual transient.
        scheduler.SetVisibilityFlags(isFullscreen: true, isManuallyHidden: false);
        now = now.AddSeconds(5);
        await scheduler.EvaluateTickAsync(now);

        Assert.Single(chimes, c => c == SchedulerChimeKind.Alarm);
        Assert.DoesNotContain(pushes, p => p.Type == "hud:transient");
        Assert.Contains(scheduler.GetCurrentActivitiesSnapshot(), a => a.Kind == "Alarm" && a.IsActionableAlert == true);

        // Snooze moves TargetTime forward by 5m and clears active ringing alert.
        await scheduler.SnoozeAlarmAsync(alarm.Id, TimeSpan.FromMinutes(5));
        TimerAlarmItem? snoozed = await _productivityRepo.GetTimerAlarmAsync(alarm.Id);
        Assert.NotNull(snoozed);
        Assert.True(snoozed!.Enabled);
        Assert.Equal(now.AddMinutes(5), snoozed.TargetTime);
        Assert.DoesNotContain(scheduler.GetCurrentActivitiesSnapshot(), a => a.Kind == "Alarm");

        // Ring again at +5m (now visible), then Dismiss disables one-shot alarm cleanly.
        scheduler.SetVisibilityFlags(isFullscreen: false, isManuallyHidden: false);
        chimes.Clear();
        now = now.AddMinutes(5);
        await scheduler.EvaluateTickAsync(now);
        Assert.Single(chimes, c => c == SchedulerChimeKind.Alarm);

        await scheduler.DismissAlarmAsync(alarm.Id);
        TimerAlarmItem? dismissed = await _productivityRepo.GetTimerAlarmAsync(alarm.Id);
        Assert.NotNull(dismissed);
        Assert.False(dismissed!.Enabled);
        Assert.DoesNotContain(scheduler.GetCurrentActivitiesSnapshot(), a => a.Kind == "Alarm");
    }

    [Fact]
    public void NotifyPomodoroLogged_PlaysGentleChimeOnlyWhenCompletedAndNotDnd()
    {
        List<SchedulerChimeKind> chimes = [];
        using var scheduler = new SchedulerService(
            _productivityRepo,
            _calendarRepo,
            (_, _) => { },
            chimePlayer: kind => chimes.Add(kind));

        scheduler.NotifyPomodoroLogged("focus", completed: false);
        Assert.Empty(chimes);

        scheduler.UpdateSettings(HostSettingsSnapshot.Default with { DndMode = true });
        scheduler.NotifyPomodoroLogged("focus", completed: true);
        Assert.Empty(chimes);

        scheduler.UpdateSettings(HostSettingsSnapshot.Default with { DndMode = false });
        scheduler.NotifyPomodoroLogged("focus", completed: true);
        Assert.Single(chimes, c => c == SchedulerChimeKind.Pomodoro);
    }

    [Fact]
    public async Task Loop_SurvivesMultipleWakeupsAndTicksWithoutCrashing()
    {
        DateTimeOffset now = new(2026, 12, 2, 16, 0, 0, TimeSpan.Zero);
        using var scheduler = new SchedulerService(
            _productivityRepo,
            _calendarRepo,
            (_, _) => { },
            chimePlayer: _ => { },
            utcNowProvider: () => now,
            tickInterval: TimeSpan.FromMilliseconds(25));

        scheduler.Start();

        for (int i = 0; i < 6; i++)
        {
            scheduler.TriggerImmediateRefresh();
            scheduler.TriggerImmediateRefresh();
            await Task.Delay(15);
        }

        DateTime deadline = DateTime.UtcNow.AddSeconds(3);
        while (scheduler.EvaluationCount < 6 && DateTime.UtcNow < deadline)
        {
            scheduler.TriggerImmediateRefresh();
            await Task.Delay(20);
        }

        Assert.True(scheduler.EvaluationCount >= 6, $"Expected >= 6 evaluations, observed {scheduler.EvaluationCount}.");
        scheduler.Dispose();
    }

    [Fact]
    public async Task TimersAndReminders_SuppressDndAudioAndSkipStaleTimerCatchup()
    {
        DateTimeOffset now = new(2026, 12, 2, 18, 0, 0, TimeSpan.Zero);
        List<(string Type, object Payload)> pushes = [];
        List<SchedulerChimeKind> chimes = [];

        TimerAlarmItem dndTimer = await _productivityRepo.CreateTimerAlarmAsync(
            kind: "timer",
            label: "DND Timer",
            durationSec: 10,
            targetTime: now.AddSeconds(-3),
            enabled: true);

        await _calendarRepo.UpsertAsync(new CalendarEvent(
            Id: 0,
            Title: "Quiet Sync",
            Notes: string.Empty,
            StartAt: now.AddMinutes(5),
            EndAt: now.AddMinutes(35),
            Recurrence: "none",
            ReminderMinutes: 15,
            Source: "local",
            ExternalUid: null));

        using var scheduler = new SchedulerService(
            _productivityRepo,
            _calendarRepo,
            (t, p) => pushes.Add((t, p)),
            chimePlayer: kind => chimes.Add(kind),
            utcNowProvider: () => now);

        scheduler.UpdateSettings(HostSettingsSnapshot.Default with { DndMode = true });
        await scheduler.EvaluateTickAsync(now);

        Assert.Empty(chimes);
        Assert.DoesNotContain(pushes, p => p.Type == "hud:transient");
        Assert.Contains(scheduler.GetCurrentActivitiesSnapshot(), a => a.Kind == "Agenda" && a.Title == "Quiet Sync");
        Assert.False((await _productivityRepo.GetTimerAlarmAsync(dndTimer.Id))!.Enabled);

        // Stale timer older than AlarmCatchupWindow (15m) must disable silently even when DND is off.
        pushes.Clear();
        chimes.Clear();
        TimerAlarmItem staleTimer = await _productivityRepo.CreateTimerAlarmAsync(
            kind: "timer",
            label: "Yesterday Timer",
            durationSec: 60,
            targetTime: now.AddHours(-2),
            enabled: true);

        scheduler.UpdateSettings(HostSettingsSnapshot.Default with { DndMode = false });
        await scheduler.EvaluateTickAsync(now.AddSeconds(1));

        Assert.Empty(chimes);
        Assert.DoesNotContain(pushes, p => p.Type == "hud:transient");
        Assert.False((await _productivityRepo.GetTimerAlarmAsync(staleTimer.Id))!.Enabled);

        // Fresh timer within catchup window with DND off chimes, toasts, and disables cleanly.
        TimerAlarmItem freshTimer = await _productivityRepo.CreateTimerAlarmAsync(
            kind: "timer",
            label: "Tea Steep",
            durationSec: 60,
            targetTime: now,
            enabled: true);

        await scheduler.EvaluateTickAsync(now.AddSeconds(2));

        Assert.Single(chimes, c => c == SchedulerChimeKind.Timer);
        Assert.Contains(pushes, p => p.Type == "hud:transient");
        Assert.False((await _productivityRepo.GetTimerAlarmAsync(freshTimer.Id))!.Enabled);
    }

    [Fact]
    public void ComputeNextAlarmOccurrence_HandlesAncientDailyAndWeeklyTargetsInConstantTime()
    {
        DateTimeOffset now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset ancient = new(1900, 1, 1, 9, 30, 0, TimeSpan.Zero);

        DateTimeOffset? dailyNext = SchedulerService.ComputeNextAlarmOccurrence(ancient, "daily", now);
        Assert.NotNull(dailyNext);
        Assert.True(dailyNext!.Value > now);
        Assert.Equal(new TimeSpan(9, 30, 0), dailyNext.Value.TimeOfDay);
        Assert.True((dailyNext.Value - now) <= TimeSpan.FromDays(1));

        DateTimeOffset? weeklyNext = SchedulerService.ComputeNextAlarmOccurrence(ancient, """["monday"]""", now);
        Assert.NotNull(weeklyNext);
        Assert.True(weeklyNext!.Value > now);
        Assert.Equal(DayOfWeek.Monday, weeklyNext.Value.LocalDateTime.DayOfWeek);
        Assert.True((weeklyNext.Value - now) <= TimeSpan.FromDays(8));
    }

    [Fact]
    public async Task CachedTicks_SkipRedundantDbQueriesUntilTriggeredDirty()
    {
        DateTimeOffset now = new(2026, 12, 3, 14, 0, 0, TimeSpan.Zero);
        using var scheduler = new SchedulerService(
            _productivityRepo,
            _calendarRepo,
            (_, _) => { },
            chimePlayer: _ => { },
            utcNowProvider: () => now);

        await scheduler.EvaluateTickAsync(now, useCachedDb: true);
        int queriesAfterFirst = scheduler.DbQueryCount;
        Assert.True(queriesAfterFirst >= 2);

        await scheduler.EvaluateTickAsync(now.AddSeconds(5), useCachedDb: true);
        await scheduler.EvaluateTickAsync(now.AddSeconds(10), useCachedDb: true);
        Assert.Equal(queriesAfterFirst, scheduler.DbQueryCount);

        scheduler.TriggerImmediateRefresh();
        await scheduler.EvaluateTickAsync(now.AddSeconds(15), useCachedDb: true);
        Assert.True(scheduler.DbQueryCount > queriesAfterFirst);
    }
}
