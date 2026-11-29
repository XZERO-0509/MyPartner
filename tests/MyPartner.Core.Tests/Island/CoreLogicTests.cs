using System.Text.Json;
using Microsoft.Data.Sqlite;
using MyPartner.Core.Bridge;
using MyPartner.Core.Calendar;
using MyPartner.Core.Island;
using MyPartner.Core.Repositories;
using MyPartner.Core.Security;
using MyPartner.Core.Storage;
using Xunit;

namespace MyPartner.Core.Tests.Island;

public sealed class CoreLogicTests : IDisposable
{
    private readonly List<string> _tempDirs = [];

    private string CreateTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"mp-core-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return dir;
    }

    private async Task<(SqliteConnection Connection, AppStoragePaths Paths)> CreateInitializedDbAsync()
    {
        AppStoragePaths paths = AppStoragePaths.Resolve(CreateTempDir());
        SqliteConnection connection = await MyPartnerDatabase.InitializeAsync(paths.DbPath);
        return (connection, paths);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (string dir in _tempDirs)
        {
            if (Directory.Exists(dir))
            {
                try
                {
                    Directory.Delete(dir, recursive: true);
                }
                catch (IOException)
                {
                    // Best-effort cleanup on Windows.
                }
            }
        }
    }

    // ---------------- HitTestGeometry ----------------

    [Theory]
    [InlineData(-1920, 0, 1.5, -1620, 45, true)]   // Secondary monitor on left at 150% DPI inside pill
    [InlineData(-1920, 0, 1.5, -1890, 45, false)]  // Outside pill -> click-through
    [InlineData(0, -1080, 1.25, 250, -1050, true)] // Monitor arranged above primary at 125% DPI
    [InlineData(0, 0, 1.0, 355, 28, false)]        // Gap between pill [150..350] and bubble
    public void HitTestGeometry_HandlesNegativeMonitorsAndHighDpi(
        int winLeft, int winTop, double scale, int cursorX, int cursorY, bool expectedHit)
    {
        var rects = new[] { new HitRectDip(150, 10, 200, 36, 18) };
        Assert.Equal(expectedHit, HitTestGeometry.IsPointInAnyDipRect(cursorX, cursorY, winLeft, winTop, scale, rects));
    }

    [Fact]
    public void HitTestGeometry_RespectsRoundedCornersAndMultipleRects()
    {
        // Pill [150..350, 10..46] with cornerRadius = 18 (circle centers at x=168/332, y=28).
        // Top-left bounding-box corner (151, 11) is distance ~24 DIP from (168, 28) -> outside radius 18.
        var rects = new[]
        {
            new HitRectDip(150, 10, 200, 36, 18),
            new HitRectDip(362, 10, 36, 36, 18),
        };

        Assert.False(HitTestGeometry.IsPointInAnyDipRect(151, 11, 0, 0, 1.0, rects));
        Assert.True(HitTestGeometry.IsPointInAnyDipRect(160, 18, 0, 0, 1.0, rects));
        Assert.False(HitTestGeometry.IsPointInAnyDipRect(356, 28, 0, 0, 1.0, rects)); // Gap between pill and bubble
        Assert.True(HitTestGeometry.IsPointInAnyDipRect(380, 28, 0, 0, 1.0, rects));  // Inside secondary bubble
    }

    [Fact]
    public void HitTestGeometry_ThrowsOnNonPositiveDpiScaleAndReturnsFalseWhenEmpty()
    {
        Assert.False(HitTestGeometry.IsPointInAnyDipRect(100, 20, 0, 0, 1.0, Array.Empty<HitRectDip>()));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HitTestGeometry.IsPointInAnyDipRect(100, 20, 0, 0, 0.0, new[] { new HitRectDip(0, 0, 100, 40) }));
    }

    // ---------------- ActivityPriorityEngine ----------------

    private static LiveActivity RingingAlarm() =>
        new("alarm-1", LiveActivityKind.Alarm, "Standup Alarm", "09:00");

    private static LiveActivity Pomodoro() =>
        new("pomo-1", LiveActivityKind.Pomodoro, "Focus Sprint", "24:59");

    private static LiveActivity PlayingMedia() =>
        new("media-1", LiveActivityKind.Media, "Lofi Beats", "Artist", IsPaused: false);

    private static LiveActivity PausedMedia() =>
        new("media-2", LiveActivityKind.Media, "Paused Track", "Artist", IsPaused: true);

    private static LiveActivity Agenda() =>
        new("agenda-1", LiveActivityKind.Agenda, "Design Review", "in 5m");

    private static LiveActivity SystemPulse() =>
        new("pulse-1", LiveActivityKind.SystemPulse, "CPU 14%", "RAM 48%");

    [Fact]
    public void ActivityPriority_RanksAlarmAbovePomodoroAbovePlayingMediaAboveAgenda()
    {
        var resolved = ActivityPriorityEngine.ResolveSlots(
            new[] { Agenda(), PlayingMedia(), Pomodoro(), RingingAlarm() }, 0, IslandVisibilityContext.Normal);

        Assert.Equal(IslandVisibilityState.Split, resolved.Visibility);
        Assert.Equal(LiveActivityKind.Alarm, resolved.Primary!.Kind);
        Assert.Equal(LiveActivityKind.Pomodoro, resolved.Secondary!.Kind);
        Assert.False(resolved.PlayAudioOnly);
        Assert.False(resolved.AutoRehideOnCollapse);
    }

    [Fact]
    public void ActivityPriority_DemotesPausedMediaToBackgroundAndCyclesSecondary()
    {
        var activities = new[] { SystemPulse(), PausedMedia(), Agenda(), Pomodoro() };

        // Order: Pomodoro (Tier 2), Agenda (Tier 4), PausedMedia (Tier 5), SystemPulse (Tier 5)
        var cycle0 = ActivityPriorityEngine.ResolveSlots(activities, 0, IslandVisibilityContext.Normal);
        Assert.Equal(LiveActivityKind.Pomodoro, cycle0.Primary!.Kind);
        Assert.Equal(LiveActivityKind.Agenda, cycle0.Secondary!.Kind);

        var cycle1 = ActivityPriorityEngine.ResolveSlots(activities, 1, IslandVisibilityContext.Normal);
        Assert.Equal(LiveActivityKind.Media, cycle1.Secondary!.Kind);

        var cycle2 = ActivityPriorityEngine.ResolveSlots(activities, 2, IslandVisibilityContext.Normal);
        Assert.Equal(LiveActivityKind.SystemPulse, cycle2.Secondary!.Kind);

        // Wraps cleanly forward and backward.
        var cycle3 = ActivityPriorityEngine.ResolveSlots(activities, 3, IslandVisibilityContext.Normal);
        Assert.Equal(LiveActivityKind.Agenda, cycle3.Secondary!.Kind);

        var cycleNeg = ActivityPriorityEngine.ResolveSlots(activities, -1, IslandVisibilityContext.Normal);
        Assert.Equal(LiveActivityKind.SystemPulse, cycleNeg.Secondary!.Kind);
    }

    [Fact]
    public void ActivityPriority_ResolvesIdleCompactAndExpandedStates()
    {
        var idle = ActivityPriorityEngine.ResolveSlots(Array.Empty<LiveActivity>(), 0, IslandVisibilityContext.Normal);
        Assert.Equal(IslandVisibilityState.Idle, idle.Visibility);
        Assert.Null(idle.Primary);
        Assert.Null(idle.Secondary);

        var compact = ActivityPriorityEngine.ResolveSlots(new[] { PlayingMedia() }, 0, IslandVisibilityContext.Normal);
        Assert.Equal(IslandVisibilityState.Compact, compact.Visibility);
        Assert.Equal(LiveActivityKind.Media, compact.Primary!.Kind);
        Assert.Null(compact.Secondary);

        var expanded = ActivityPriorityEngine.ResolveSlots(
            new[] { PlayingMedia() },
            0,
            IslandVisibilityContext.Normal with { IsExpanded = true });
        Assert.Equal(IslandVisibilityState.Expanded, expanded.Visibility);
    }

    [Fact]
    public void VisibilityContext_FullscreenSuppressesVisualsAndLatchesAutoRehideOnHotkey()
    {
        var ctx = new IslandVisibilityContext(IsFullscreen: true, IsManuallyHidden: false, SummonedOverFullscreen: true);
        var resolved = ActivityPriorityEngine.ResolveSlots(new[] { RingingAlarm() }, 0, ctx);

        Assert.True(resolved.AutoRehideOnCollapse);
        Assert.Equal(IslandVisibilityState.Expanded, resolved.Visibility);
        Assert.False(resolved.PlayAudioOnly);
        Assert.Equal(LiveActivityKind.Alarm, resolved.Primary!.Kind);
    }

    [Fact]
    public void VisibilityContext_HiddenFullscreenAndManualHideEnforceAudioOnlyAndWakeOnAlarmRules()
    {
        // Fullscreen never steals screen overlay even with WakeOnAlarm = true; alarms still play audio.
        var fullscreenCtx = new IslandVisibilityContext(
            IsFullscreen: true,
            IsManuallyHidden: false,
            SummonedOverFullscreen: false,
            WakeOnAlarm: true);

        var fullscreenAlarm = ActivityPriorityEngine.ResolveSlots(new[] { RingingAlarm() }, 0, fullscreenCtx);
        Assert.Equal(IslandVisibilityState.Hidden, fullscreenAlarm.Visibility);
        Assert.Null(fullscreenAlarm.Primary);
        Assert.True(fullscreenAlarm.PlayAudioOnly);
        Assert.False(fullscreenAlarm.AutoRehideOnCollapse);
        Assert.True(ActivityPriorityEngine.ShouldSuppressVisualTransient(fullscreenCtx));

        var fullscreenMediaOnly = ActivityPriorityEngine.ResolveSlots(new[] { PlayingMedia() }, 0, fullscreenCtx);
        Assert.Equal(IslandVisibilityState.Hidden, fullscreenMediaOnly.Visibility);
        Assert.False(fullscreenMediaOnly.PlayAudioOnly);

        // Manual hide without WakeOnAlarm suppresses visuals and plays audio for alarms/timers/reminders.
        var manualHiddenCtx = new IslandVisibilityContext(
            IsFullscreen: false,
            IsManuallyHidden: true,
            SummonedOverFullscreen: false,
            WakeOnAlarm: false);

        var manualAlarm = ActivityPriorityEngine.ResolveSlots(new[] { RingingAlarm() }, 0, manualHiddenCtx);
        Assert.Equal(IslandVisibilityState.Hidden, manualAlarm.Visibility);
        Assert.True(manualAlarm.PlayAudioOnly);
        Assert.True(ActivityPriorityEngine.ShouldSuppressVisualTransient(manualHiddenCtx));

        // Manual hide WITH WakeOnAlarm allows brief visual wake for alarms/reminders.
        var wakeCtx = manualHiddenCtx with { WakeOnAlarm = true };
        var wakeAlarm = ActivityPriorityEngine.ResolveSlots(new[] { RingingAlarm() }, 0, wakeCtx);
        Assert.Equal(IslandVisibilityState.Compact, wakeAlarm.Visibility);
        Assert.False(wakeAlarm.PlayAudioOnly);
        Assert.Equal(LiveActivityKind.Alarm, wakeAlarm.Primary!.Kind);
    }

    // ---------------- HostCommandDispatcher ----------------

    [Fact]
    public async Task Dispatcher_RejectsDisallowedCommandsFromAnySource()
    {
        (SqliteConnection conn, AppStoragePaths paths) = await CreateInitializedDbAsync();
        await using (conn)
        {
            var dispatcher = CreateDispatcher(conn, paths);

            BridgeEnvelope disallowed = Envelope("1", "shell:exec", """{"cmd":"calc.exe"}""");
            BridgeResponse uiResp = await dispatcher.DispatchAsync(disallowed, CommandSource.WebViewUi);
            BridgeResponse assistantResp = await dispatcher.DispatchAsync(disallowed, CommandSource.Phase2Assistant);

            Assert.False(uiResp.Ok);
            Assert.Equal("forbidden_command", uiResp.ErrorCode);
            Assert.False(assistantResp.Ok);
            Assert.Equal("forbidden_command", assistantResp.ErrorCode);
        }
    }

    [Fact]
    public async Task Dispatcher_ValidatesExternalLinksAndRoutesAllowedCommands()
    {
        (SqliteConnection conn, AppStoragePaths paths) = await CreateInitializedDbAsync();
        await using (conn)
        {
            var media = new FakeMediaControlService();
            var audio = new FakeAudioControlService();
            var display = new FakeDisplayBrightnessService();
            var shelf = new FakeFileShelfActions();
            var window = new FakeSystemWindowActions();
            var dispatcher = CreateDispatcher(conn, paths, media, audio, display, shelf, window);

            // External link security check
            BridgeResponse badLink = await dispatcher.DispatchAsync(
                Envelope("l1", "app:openExternalLink", """{"url":"javascript:alert(1)"}"""),
                CommandSource.WebViewUi);
            Assert.False(badLink.Ok);
            Assert.Equal("forbidden_url", badLink.ErrorCode);
            Assert.Empty(window.OpenedLinks);

            BridgeResponse goodLink = await dispatcher.DispatchAsync(
                Envelope("l2", "app:openExternalLink", """{"url":"https://example.com/docs"}"""),
                CommandSource.Phase2Assistant);
            Assert.True(goodLink.Ok);
            Assert.Single(window.OpenedLinks);
            Assert.Equal("https://example.com/docs", window.OpenedLinks[0].ToString());

            // Media, Audio, Display, Window controls
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("m1", "media:control", """{"action":"playPause"}"""),
                CommandSource.WebViewUi)).Ok);
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("m2", "media:control", """{"action":"seek","positionSec":42.5}"""),
                CommandSource.Phase2Assistant)).Ok);
            Assert.Equal(["playPause", "seek:42.5"], media.Actions);

            Assert.False((await dispatcher.DispatchAsync(
                Envelope("a0", "audio:setVolume", """{"volume":1.5}"""),
                CommandSource.WebViewUi)).Ok);
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("a1", "audio:setVolume", """{"volume":0.65}"""),
                CommandSource.WebViewUi)).Ok);
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("a2", "audio:toggleMute", "{}"),
                CommandSource.WebViewUi)).Ok);
            Assert.Equal(0.65, audio.LastVolume!.Value, 3);
            Assert.Equal(1, audio.MuteToggles);

            Assert.True((await dispatcher.DispatchAsync(
                Envelope("d1", "display:setBrightness", """{"brightness":0.8}"""),
                CommandSource.WebViewUi)).Ok);
            Assert.Equal(0.8, display.LastBrightness!.Value, 3);

            Assert.True((await dispatcher.DispatchAsync(
                Envelope("i1", "island:setHitRects", """{"rects":[{"x":150,"y":10,"width":200,"height":36,"cornerRadius":18}]}"""),
                CommandSource.WebViewUi)).Ok);
            Assert.Single(window.LastHitRects);
        }
    }

    [Fact]
    public async Task Dispatcher_EnforcesSafeFileOpenActionAndRoutesDataCrudIcsAndBackup()
    {
        (SqliteConnection conn, AppStoragePaths paths) = await CreateInitializedDbAsync();
        await using (conn)
        {
            var shelf = new FakeFileShelfActions();
            var window = new FakeSystemWindowActions();
            var dispatcher = CreateDispatcher(conn, paths, fileShelfActions: shelf, systemWindowActions: window);

            string safeFile = Path.Combine(paths.BaseDir, "notes.txt");
            string exeFile = Path.Combine(paths.BaseDir, "script.bat");
            await File.WriteAllTextAsync(safeFile, "hello");
            await File.WriteAllTextAsync(exeFile, "@echo off");

            var shelfRepo = new ShelfClipboardRepository(conn, paths.ClipboardImagesDir);
            FileShelfItem safeItem = await shelfRepo.AddShelfItemAsync(safeFile);
            FileShelfItem exeItem = await shelfRepo.AddShelfItemAsync(exeFile);

            Assert.True((await dispatcher.DispatchAsync(
                Envelope("s1", "shelf:openFile", JsonSerializer.Serialize(new { itemId = safeItem.Id })),
                CommandSource.WebViewUi)).Ok);
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("s2", "shelf:openFile", JsonSerializer.Serialize(new { itemId = exeItem.Id })),
                CommandSource.WebViewUi)).Ok);

            Assert.Equal(FileOpenAction.OpenDirect, shelf.OpenedActions[0].Action);
            Assert.Equal(FileOpenAction.RevealInExplorer, shelf.OpenedActions[1].Action);

            // CRUD: Checklist + Focus task
            BridgeResponse createTask = await dispatcher.DispatchAsync(
                Envelope("c1", "data:crud", """{"entity":"checklist","action":"create","text":"Ship Task 5"}"""),
                CommandSource.Phase2Assistant);
            Assert.True(createTask.Ok);
            ChecklistItem createdChecklist = Assert.IsType<ChecklistItem>(createTask.Data);

            BridgeResponse setFocus = await dispatcher.DispatchAsync(
                Envelope("c2", "data:crud", JsonSerializer.Serialize(new { entity = "checklist", action = "setFocus", id = createdChecklist.Id })),
                CommandSource.Phase2Assistant);
            Assert.True(setFocus.Ok);
            Assert.True(Assert.IsType<ChecklistItem>(setFocus.Data).IsFocusTask);

            // ICS import
            string icsContent = """
                BEGIN:VCALENDAR
                VERSION:2.0
                BEGIN:VEVENT
                UID:task5-ics-1
                SUMMARY:Weekly Sync
                DTSTART:20261201T090000Z
                DTEND:20261201T100000Z
                RRULE:FREQ=WEEKLY
                END:VEVENT
                END:VCALENDAR
                """;
            BridgeResponse icsResp = await dispatcher.DispatchAsync(
                Envelope("cal1", "calendar:importIcs", JsonSerializer.Serialize(new { icsContent })),
                CommandSource.WebViewUi);
            Assert.True(icsResp.Ok);

            var calRepo = new CalendarRepository(conn);
            IReadOnlyList<CalendarEvent> events = await calRepo.ListRangeAsync(
                new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero));
            Assert.Single(events);
            Assert.Equal("Weekly Sync", events[0].Title);

            // Backup export & import round-trip
            BridgeResponse exportResp = await dispatcher.DispatchAsync(
                Envelope("b1", "app:exportBackup", "{}"),
                CommandSource.WebViewUi);
            Assert.True(exportResp.Ok);

            string backupJson = JsonSerializer.SerializeToElement(exportResp.Data).GetProperty("json").GetString()!;
            BridgeResponse importResp = await dispatcher.DispatchAsync(
                Envelope("b2", "app:importBackup", JsonSerializer.Serialize(new { json = backupJson })),
                CommandSource.WebViewUi);
            Assert.True(importResp.Ok);

            // Clipboard commands
            ClipboardEntry? clip1 = await shelfRepo.AddClipboardTextAsync("hello clipboard");
            ClipboardEntry? clip2 = await shelfRepo.AddClipboardTextAsync("pinned secret");
            Assert.NotNull(clip1);
            Assert.NotNull(clip2);

            Assert.True((await dispatcher.DispatchAsync(
                Envelope("cb1", "clipboard:togglePin", JsonSerializer.Serialize(new { itemId = clip2!.Id })),
                CommandSource.WebViewUi)).Ok);
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("cb2", "clipboard:copyItem", JsonSerializer.Serialize(new { itemId = clip1!.Id })),
                CommandSource.WebViewUi)).Ok);
            Assert.Equal(clip1.Id, window.CopiedClipboardIds[0]);

            Assert.True((await dispatcher.DispatchAsync(
                Envelope("cb3", "clipboard:clearUnpinned", "{}"),
                CommandSource.WebViewUi)).Ok);
            IReadOnlyList<ClipboardEntry> remainingClip = await shelfRepo.ListClipboardEntriesAsync();
            Assert.Single(remainingClip);
            Assert.Equal(clip2.Id, remainingClip[0].Id);
        }
    }

    [Fact]
    public void BridgeEnvelope_TryParseValidatesStructureAndDefaultsMissingPayload()
    {
        Assert.True(BridgeEnvelope.TryParse("""{"id":"42","type":"audio:toggleMute"}""", out BridgeEnvelope? env, out string? err));
        Assert.Null(err);
        Assert.NotNull(env);
        Assert.Equal("42", env!.Id);
        Assert.Equal("audio:toggleMute", env.Type);
        Assert.Equal(JsonValueKind.Object, env.Payload.ValueKind);

        Assert.False(BridgeEnvelope.TryParse("""{"type":"audio:toggleMute","payload":123}""", out _, out _));
        Assert.False(BridgeEnvelope.TryParse("""{"payload":{}}""", out _, out _));
        Assert.False(BridgeEnvelope.TryParse("not json", out _, out _));
    }

    private static BridgeEnvelope Envelope(string id, string type, string payloadJson)
    {
        using JsonDocument doc = JsonDocument.Parse(payloadJson);
        return new BridgeEnvelope(id, type, doc.RootElement.Clone());
    }

    private static HostCommandDispatcher CreateDispatcher(
        SqliteConnection conn,
        AppStoragePaths paths,
        IMediaControlService? mediaControlService = null,
        IAudioControlService? audioControlService = null,
        IDisplayBrightnessService? displayBrightnessService = null,
        IFileShelfActions? fileShelfActions = null,
        ISystemWindowActions? systemWindowActions = null) =>
        new(
            new SettingsRepository(conn),
            new ProductivityRepository(conn),
            new CalendarRepository(conn),
            new ShelfClipboardRepository(conn, paths.ClipboardImagesDir),
            new BackupService(conn),
            mediaControlService,
            audioControlService,
            displayBrightnessService,
            fileShelfActions,
            systemWindowActions,
            paths.ClipboardImagesDir);

    private sealed class FakeMediaControlService : IMediaControlService
    {
        public List<string> Actions { get; } = [];
        public Task PlayPauseAsync(CancellationToken cancellationToken = default) { Actions.Add("playPause"); return Task.CompletedTask; }
        public Task NextAsync(CancellationToken cancellationToken = default) { Actions.Add("next"); return Task.CompletedTask; }
        public Task PreviousAsync(CancellationToken cancellationToken = default) { Actions.Add("previous"); return Task.CompletedTask; }
        public Task SeekAsync(double positionSeconds, CancellationToken cancellationToken = default) { Actions.Add($"seek:{positionSeconds}"); return Task.CompletedTask; }
    }

    private sealed class FakeAudioControlService : IAudioControlService
    {
        public double? LastVolume { get; private set; }
        public int MuteToggles { get; private set; }
        public Task SetVolumeAsync(double normalizedVolume, CancellationToken cancellationToken = default) { LastVolume = normalizedVolume; return Task.CompletedTask; }
        public Task ToggleMuteAsync(CancellationToken cancellationToken = default) { MuteToggles++; return Task.CompletedTask; }
    }

    private sealed class FakeDisplayBrightnessService : IDisplayBrightnessService
    {
        public double? LastBrightness { get; private set; }
        public Task SetBrightnessAsync(double normalizedBrightness, CancellationToken cancellationToken = default) { LastBrightness = normalizedBrightness; return Task.CompletedTask; }
    }

    private sealed class FakeFileShelfActions : IFileShelfActions
    {
        public List<(FileShelfItem Item, FileOpenAction Action)> OpenedActions { get; } = [];
        public Task StartDragOutAsync(FileShelfItem item, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<FileOpenAction> OpenFileAsync(FileShelfItem item, FileOpenAction action, CancellationToken cancellationToken = default)
        {
            OpenedActions.Add((item, action));
            return Task.FromResult(action);
        }
        public Task RevealFileAsync(FileShelfItem item, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<string>> PickFilesAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    private sealed class FakeSystemWindowActions : ISystemWindowActions
    {
        public IReadOnlyList<HitRectDip> LastHitRects { get; private set; } = [];
        public List<Uri> OpenedLinks { get; } = [];
        public List<long> CopiedClipboardIds { get; } = [];
        public Task SetHitRectsAsync(IReadOnlyList<HitRectDip> rects, CancellationToken cancellationToken = default) { LastHitRects = rects; return Task.CompletedTask; }
        public Task RequestFocusAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ReleaseFocusAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task OpenSettingsWindowAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> SetStartupAsync(bool enabled, CancellationToken cancellationToken = default) => Task.FromResult(enabled);
        public Task OpenExternalLinkAsync(Uri url, CancellationToken cancellationToken = default) { OpenedLinks.Add(url); return Task.CompletedTask; }
        public Task CopyClipboardItemAsync(ClipboardEntry entry, byte[]? imageBytes, CancellationToken cancellationToken = default) { CopiedClipboardIds.Add(entry.Id); return Task.CompletedTask; }
        public Task<string?> PickIcsFilePathAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> PickBackupImportPathAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> SaveBackupExportAsync(string jsonContent, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
}
