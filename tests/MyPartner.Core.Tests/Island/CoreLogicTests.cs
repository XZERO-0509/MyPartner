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
    public void HitTestGeometry_FlatTopPreservesTopCornersAndRoundsBottomCorners()
    {
        // Unified Notch [150..350, 0..36] with ear = 12 (body X=[162..338]), cornerRadius = 15, FlatTop = true
        var rects = new[]
        {
            new HitRectDip(150, 0, 200, 36, 15, FlatTop: true, NotchEarDip: 12),
        };

        // Main body top corners stay sharp/inside when FlatTop = true
        Assert.True(HitTestGeometry.IsPointInAnyDipRect(163, 1, 0, 0, 1.0, rects));
        Assert.True(HitTestGeometry.IsPointInAnyDipRect(337, 1, 0, 0, 1.0, rects));

        // Concave shoulder flares: upper-inner region (160, 2) is inside, lower-outer cutout (152, 20) & (151, 11) are click-through
        Assert.True(HitTestGeometry.IsPointInAnyDipRect(160, 2, 0, 0, 1.0, rects));
        Assert.True(HitTestGeometry.IsPointInAnyDipRect(340, 2, 0, 0, 1.0, rects));
        Assert.False(HitTestGeometry.IsPointInAnyDipRect(152, 20, 0, 0, 1.0, rects));
        Assert.False(HitTestGeometry.IsPointInAnyDipRect(348, 20, 0, 0, 1.0, rects));
        Assert.False(HitTestGeometry.IsPointInAnyDipRect(151, 11, 0, 0, 1.0, rects));

        // Main body bottom corners still obey radius 15 (163, 35 is outside bottom-left arc center (177, 21))
        Assert.False(HitTestGeometry.IsPointInAnyDipRect(163, 35, 0, 0, 1.0, rects));
        Assert.False(HitTestGeometry.IsPointInAnyDipRect(337, 35, 0, 0, 1.0, rects));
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

            Assert.True((await dispatcher.DispatchAsync(
                Envelope("i2", "island:setHitRects", """{"rects":[{"x":150,"y":0,"width":200,"height":36,"cornerRadius":16,"flatTop":true,"notchEarDip":18}]}"""),
                CommandSource.WebViewUi)).Ok);
            Assert.True(window.LastHitRects[0].FlatTop);
            Assert.Equal(18, window.LastHitRects[0].NotchEarDip);

            Assert.False((await dispatcher.DispatchAsync(
                Envelope("i3", "island:setHitRects", """{"rects":[{"x":150,"y":0,"width":200,"height":36,"flatTop":"yes"}]}"""),
                CommandSource.WebViewUi)).Ok);

            // Audio output switcher & Quick Windows System Actions
            BridgeResponse listOutputs = await dispatcher.DispatchAsync(
                Envelope("ao0", "audio:listOutputs", "{}"),
                CommandSource.WebViewUi);
            Assert.True(listOutputs.Ok);

            Assert.Equal("invalid_payload", (await dispatcher.DispatchAsync(
                Envelope("ao1", "audio:setDefaultOutput", """{"deviceId":""}"""),
                CommandSource.WebViewUi)).ErrorCode);
            BridgeResponse switchOutput = await dispatcher.DispatchAsync(
                Envelope("ao2", "audio:setDefaultOutput", """{"deviceId":"dev-bt-1"}"""),
                CommandSource.WebViewUi);
            Assert.True(switchOutput.Ok);
            Assert.Equal("dev-bt-1", audio.DefaultOutputId);

            Assert.Equal("invalid_payload", (await dispatcher.DispatchAsync(
                Envelope("qa0", "system:quickAction", """{"action":"formatCDrive"}"""),
                CommandSource.WebViewUi)).ErrorCode);
            BridgeResponse quickOk = await dispatcher.DispatchAsync(
                Envelope("qa1", "system:quickAction", """{"action":"toggleDarkMode"}"""),
                CommandSource.WebViewUi);
            Assert.True(quickOk.Ok);
            Assert.Equal(["toggleDarkMode"], window.QuickActions);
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

            // Backup export from WebViewUi must NOT leak raw plaintext json over IPC.
            BridgeResponse webExportResp = await dispatcher.DispatchAsync(
                Envelope("b1", "app:exportBackup", "{}"),
                CommandSource.WebViewUi);
            Assert.True(webExportResp.Ok);
            JsonElement webExportData = JsonSerializer.SerializeToElement(webExportResp.Data);
            Assert.False(webExportData.TryGetProperty("json", out _));

            // HostInternal backup export & import round-trip
            BridgeResponse exportResp = await dispatcher.DispatchAsync(
                Envelope("b1-internal", "app:exportBackup", "{}"),
                CommandSource.HostInternal);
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

    [Fact]
    public async Task Dispatcher_EnforcesHostInternalPrivilegeBoundaryForFilePaths()
    {
        (SqliteConnection conn, AppStoragePaths paths) = await CreateInitializedDbAsync();
        await using (conn)
        {
            var window = new FakeSystemWindowActions();
            var dispatcher = CreateDispatcher(conn, paths, systemWindowActions: window);

            string noteFile = Path.Combine(paths.BaseDir, "secret.txt");
            string exportFile = Path.Combine(paths.BaseDir, "backup.json");
            string icsFile = Path.Combine(paths.BaseDir, "feed.ics");
            await File.WriteAllTextAsync(noteFile, "sensitive");
            await File.WriteAllTextAsync(icsFile, """
                BEGIN:VCALENDAR
                VERSION:2.0
                BEGIN:VEVENT
                UID:host-ics-1
                SUMMARY:Host Event
                DTSTART:20261205T090000Z
                DTEND:20261205T100000Z
                END:VEVENT
                END:VCALENDAR
                """);

            foreach (CommandSource untrusted in new[] { CommandSource.WebViewUi, CommandSource.Phase2Assistant })
            {
                BridgeResponse shelfAddResp = await dispatcher.DispatchAsync(
                    Envelope("sb1", "data:crud", JsonSerializer.Serialize(new { entity = "shelf", action = "add", filePath = noteFile })),
                    untrusted);
                Assert.False(shelfAddResp.Ok);
                Assert.Equal("unauthorized_source", shelfAddResp.ErrorCode);

                BridgeResponse exportResp = await dispatcher.DispatchAsync(
                    Envelope("sb2", "app:exportBackup", JsonSerializer.Serialize(new { filePath = exportFile })),
                    untrusted);
                Assert.False(exportResp.Ok);
                Assert.Equal("unauthorized_source", exportResp.ErrorCode);
                Assert.False(File.Exists(exportFile));

                BridgeResponse importBackupResp = await dispatcher.DispatchAsync(
                    Envelope("sb3", "app:importBackup", JsonSerializer.Serialize(new { filePath = exportFile })),
                    untrusted);
                Assert.False(importBackupResp.Ok);
                Assert.Equal("unauthorized_source", importBackupResp.ErrorCode);

                BridgeResponse importIcsResp = await dispatcher.DispatchAsync(
                    Envelope("sb4", "calendar:importIcs", JsonSerializer.Serialize(new { filePath = icsFile })),
                    untrusted);
                Assert.False(importIcsResp.Ok);
                Assert.Equal("unauthorized_source", importIcsResp.ErrorCode);
            }

            // HostInternal is allowed to perform direct filePath operations.
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("hi1", "data:crud", JsonSerializer.Serialize(new { entity = "shelf", action = "add", filePath = noteFile })),
                CommandSource.HostInternal)).Ok);
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("hi2", "app:exportBackup", JsonSerializer.Serialize(new { filePath = exportFile })),
                CommandSource.HostInternal)).Ok);
            Assert.True(File.Exists(exportFile));
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("hi3", "app:importBackup", JsonSerializer.Serialize(new { filePath = exportFile })),
                CommandSource.HostInternal)).Ok);
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("hi4", "calendar:importIcs", JsonSerializer.Serialize(new { filePath = icsFile })),
                CommandSource.HostInternal)).Ok);
        }
    }

    [Fact]
    public async Task Dispatcher_ReturnsServiceUnavailableWhenNativeServicesMissing()
    {
        (SqliteConnection conn, AppStoragePaths paths) = await CreateInitializedDbAsync();
        await using (conn)
        {
            var dispatcher = CreateDispatcher(conn, paths);

            Assert.Equal("service_unavailable", (await dispatcher.DispatchAsync(
                Envelope("u1", "media:control", """{"action":"playPause"}"""), CommandSource.WebViewUi)).ErrorCode);
            Assert.Equal("service_unavailable", (await dispatcher.DispatchAsync(
                Envelope("u2", "audio:setVolume", """{"volume":0.5}"""), CommandSource.WebViewUi)).ErrorCode);
            Assert.Equal("service_unavailable", (await dispatcher.DispatchAsync(
                Envelope("u3", "display:setBrightness", """{"brightness":0.5}"""), CommandSource.WebViewUi)).ErrorCode);
            Assert.Equal("service_unavailable", (await dispatcher.DispatchAsync(
                Envelope("u4", "shelf:pickFiles", "{}"), CommandSource.WebViewUi)).ErrorCode);
            Assert.Equal("service_unavailable", (await dispatcher.DispatchAsync(
                Envelope("u5", "island:requestFocus", "{}"), CommandSource.WebViewUi)).ErrorCode);
            Assert.Equal("service_unavailable", (await dispatcher.DispatchAsync(
                Envelope("u6", "app:exportBackup", "{}"), CommandSource.WebViewUi)).ErrorCode);
        }
    }

    [Fact]
    public async Task Dispatcher_EnforcesIcsAndBackupSizeAndSchemaLimits()
    {
        (SqliteConnection conn, AppStoragePaths paths) = await CreateInitializedDbAsync();
        await using (conn)
        {
            var dispatcher = CreateDispatcher(conn, paths);

            // > 5 MB inline ICS rejected
            string oversizedIcs = new string('A', (int)IcsParser.DefaultMaxBytes + 10);
            BridgeResponse icsSizeResp = await dispatcher.DispatchAsync(
                Envelope("lim1", "calendar:importIcs", JsonSerializer.Serialize(new { icsContent = oversizedIcs })),
                CommandSource.WebViewUi);
            Assert.False(icsSizeResp.Ok);
            Assert.Equal("invalid_payload", icsSizeResp.ErrorCode);

            // > 2000 events truncated cleanly
            var sb = new System.Text.StringBuilder("BEGIN:VCALENDAR\nVERSION:2.0\n");
            for (int i = 0; i < IcsParser.DefaultMaxEvents + 5; i++)
            {
                sb.AppendLine("BEGIN:VEVENT");
                sb.AppendLine($"UID:ev-{i}");
                sb.AppendLine($"SUMMARY:Event {i}");
                sb.AppendLine("DTSTART:20261201T090000Z");
                sb.AppendLine("DTEND:20261201T093000Z");
                sb.AppendLine("END:VEVENT");
            }
            sb.AppendLine("END:VCALENDAR");

            BridgeResponse icsTruncResp = await dispatcher.DispatchAsync(
                Envelope("lim2", "calendar:importIcs", JsonSerializer.Serialize(new { icsContent = sb.ToString() })),
                CommandSource.WebViewUi);
            Assert.True(icsTruncResp.Ok);
            JsonElement truncData = JsonSerializer.SerializeToElement(icsTruncResp.Data);
            Assert.Equal(IcsParser.DefaultMaxEvents, truncData.GetProperty("importedCount").GetInt32());
            Assert.True(truncData.GetProperty("truncated").GetBoolean());

            // Backup schema/version rejection
            BridgeResponse badVersionBackup = await dispatcher.DispatchAsync(
                Envelope("lim3", "app:importBackup", JsonSerializer.Serialize(new { json = """{"version":999}""" })),
                CommandSource.WebViewUi);
            Assert.False(badVersionBackup.Ok);
            Assert.Equal("invalid_backup", badVersionBackup.ErrorCode);

            // > 10 MB backup file rejection (HostInternal)
            string hugeBackupPath = Path.Combine(paths.BaseDir, "huge-backup.json");
            await using (FileStream fs = File.Create(hugeBackupPath))
            {
                fs.SetLength(BackupService.DefaultMaxJsonBytes + 1);
            }
            BridgeResponse hugeBackupResp = await dispatcher.DispatchAsync(
                Envelope("lim4", "app:importBackup", JsonSerializer.Serialize(new { filePath = hugeBackupPath })),
                CommandSource.HostInternal);
            Assert.False(hugeBackupResp.Ok);
            Assert.Equal("invalid_payload", hugeBackupResp.ErrorCode);
        }
    }

    [Fact]
    public async Task Dispatcher_RoutesShelfWindowAppClipboardAndAllDataCrudEntities()
    {
        (SqliteConnection conn, AppStoragePaths paths) = await CreateInitializedDbAsync();
        await using (conn)
        {
            string pickedFile = Path.Combine(paths.BaseDir, "picked.txt");
            await File.WriteAllTextAsync(pickedFile, "picked");

            var shelf = new FakeFileShelfActions { PickedFilesToReturn = [pickedFile, @"\\evil-unc\share\bad.txt"] };
            var window = new FakeSystemWindowActions();
            var dispatcher = CreateDispatcher(conn, paths, fileShelfActions: shelf, systemWindowActions: window);

            // Shelf pickFiles, startDragOut, revealFile, removeItem
            BridgeResponse pickResp = await dispatcher.DispatchAsync(
                Envelope("sh1", "shelf:pickFiles", "{}"),
                CommandSource.WebViewUi);
            Assert.True(pickResp.Ok);
            var shelfRepo = new ShelfClipboardRepository(conn, paths.ClipboardImagesDir);
            IReadOnlyList<FileShelfItem> shelfItems = await shelfRepo.ListShelfItemsAsync();
            Assert.Single(shelfItems);

            Assert.True((await dispatcher.DispatchAsync(
                Envelope("sh2", "shelf:startDragOut", JsonSerializer.Serialize(new { itemId = shelfItems[0].Id })),
                CommandSource.WebViewUi)).Ok);
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("sh3", "shelf:revealFile", JsonSerializer.Serialize(new { itemId = shelfItems[0].Id })),
                CommandSource.WebViewUi)).Ok);
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("sh4", "shelf:removeItem", JsonSerializer.Serialize(new { itemId = shelfItems[0].Id })),
                CommandSource.WebViewUi)).Ok);
            Assert.Single(shelf.DraggedItemIds);
            Assert.Single(shelf.RevealedItemIds);
            Assert.Empty(await shelfRepo.ListShelfItemsAsync());

            // Window & App actions
            Assert.True((await dispatcher.DispatchAsync(Envelope("w1", "island:requestFocus", "{}"), CommandSource.WebViewUi)).Ok);
            Assert.True((await dispatcher.DispatchAsync(Envelope("w2", "island:releaseFocus", "{}"), CommandSource.WebViewUi)).Ok);
            Assert.True((await dispatcher.DispatchAsync(Envelope("w3", "app:openSettingsWindow", "{}"), CommandSource.WebViewUi)).Ok);
            Assert.True((await dispatcher.DispatchAsync(Envelope("w4", "app:setStartup", """{"enabled":true}"""), CommandSource.WebViewUi)).Ok);
            Assert.Equal(1, window.FocusRequestedCount);
            Assert.Equal(1, window.FocusReleasedCount);
            Assert.Equal(1, window.SettingsOpenedCount);
            Assert.Equal([true], window.StartupStates);

            // Clipboard deleteItem
            ClipboardEntry? clip = await shelfRepo.AddClipboardTextAsync("to-delete");
            Assert.NotNull(clip);
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("cd1", "clipboard:deleteItem", JsonSerializer.Serialize(new { itemId = clip!.Id })),
                CommandSource.WebViewUi)).Ok);
            Assert.Empty(await shelfRepo.ListClipboardEntriesAsync());

            // Invalid optional field types rejected (not silently defaulted)
            Assert.False((await dispatcher.DispatchAsync(
                Envelope("inv1", "island:setHitRects", """{"rects":[{"x":0,"y":0,"width":100,"height":40,"cornerRadius":"bad"}]}"""),
                CommandSource.WebViewUi)).Ok);
            Assert.False((await dispatcher.DispatchAsync(
                Envelope("inv2", "data:crud", """{"entity":"pomodoro","action":"log","phase":"focus","durationSec":60,"completed":true,"taskId":-1}"""),
                CommandSource.WebViewUi)).Ok);
            Assert.False((await dispatcher.DispatchAsync(
                Envelope("inv3", "data:crud", """{"entity":"timerAlarm","action":"create","kind":"timer","label":"T","enabled":"false"}"""),
                CommandSource.WebViewUi)).Ok);
            Assert.False((await dispatcher.DispatchAsync(
                Envelope("inv4", "data:crud", """{"entity":"scratchpad","action":"create","title":"N","content":"C","pinned":"true"}"""),
                CommandSource.WebViewUi)).Ok);

            // Settings CRUD
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("st1", "data:crud", """{"entity":"settings","action":"set","key":"theme","value":{"mode":"dark"}}"""),
                CommandSource.WebViewUi)).Ok);
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("st2", "data:crud", """{"entity":"settings","action":"get","key":"theme"}"""),
                CommandSource.WebViewUi)).Ok);
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("st3", "data:crud", """{"entity":"settings","action":"getAll"}"""),
                CommandSource.WebViewUi)).Ok);
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("st4", "data:crud", """{"entity":"settings","action":"delete","key":"theme"}"""),
                CommandSource.WebViewUi)).Ok);

            // Pomodoro CRUD
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("pm1", "data:crud", """{"entity":"pomodoro","action":"log","phase":"focus","durationSec":1500,"completed":true}"""),
                CommandSource.Phase2Assistant)).Ok);
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("pm2", "data:crud", """{"entity":"pomodoro","action":"list"}"""),
                CommandSource.WebViewUi)).Ok);
            BridgeResponse pmStats = await dispatcher.DispatchAsync(
                Envelope("pm3", "data:crud", """{"entity":"pomodoro","action":"stats"}"""),
                CommandSource.WebViewUi);
            Assert.True(pmStats.Ok);
            Assert.Equal(1500, Assert.IsType<PomodoroStats>(pmStats.Data).TotalFocusSeconds);

            // TimerAlarm CRUD (partial update preserves omitted fields)
            BridgeResponse taCreate = await dispatcher.DispatchAsync(
                Envelope("ta1", "data:crud", """{"entity":"timerAlarm","action":"create","kind":"timer","label":"Tea","durationSec":180,"enabled":true}"""),
                CommandSource.WebViewUi);
            TimerAlarmItem createdTimer = Assert.IsType<TimerAlarmItem>(taCreate.Data);
            BridgeResponse taUpdate = await dispatcher.DispatchAsync(
                Envelope("ta2", "data:crud", JsonSerializer.Serialize(new { entity = "timerAlarm", action = "update", id = createdTimer.Id, enabled = false })),
                CommandSource.WebViewUi);
            TimerAlarmItem updatedTimer = Assert.IsType<TimerAlarmItem>(taUpdate.Data);
            Assert.Equal("Tea", updatedTimer.Label);
            Assert.Equal(180, updatedTimer.DurationSec);
            Assert.False(updatedTimer.Enabled);
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("ta3", "data:crud", """{"entity":"timerAlarm","action":"list"}"""),
                CommandSource.WebViewUi)).Ok);
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("ta4", "data:crud", JsonSerializer.Serialize(new { entity = "timerAlarm", action = "delete", id = createdTimer.Id })),
                CommandSource.WebViewUi)).Ok);

            // Scratchpad CRUD (partial update preserves omitted fields)
            BridgeResponse spCreate = await dispatcher.DispatchAsync(
                Envelope("sp1", "data:crud", """{"entity":"scratchpad","action":"create","title":"Ideas","content":"Keep me","pinned":true}"""),
                CommandSource.WebViewUi);
            ScratchpadNote createdNote = Assert.IsType<ScratchpadNote>(spCreate.Data);
            BridgeResponse spUpdate = await dispatcher.DispatchAsync(
                Envelope("sp2", "data:crud", JsonSerializer.Serialize(new { entity = "scratchpad", action = "update", id = createdNote.Id, title = "Updated Ideas" })),
                CommandSource.WebViewUi);
            ScratchpadNote updatedNote = Assert.IsType<ScratchpadNote>(spUpdate.Data);
            Assert.Equal("Updated Ideas", updatedNote.Title);
            Assert.Equal("Keep me", updatedNote.Content);
            Assert.True(updatedNote.Pinned);
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("sp3", "data:crud", """{"entity":"scratchpad","action":"list"}"""),
                CommandSource.WebViewUi)).Ok);
            Assert.True((await dispatcher.DispatchAsync(
                Envelope("sp4", "data:crud", JsonSerializer.Serialize(new { entity = "scratchpad", action = "delete", id = createdNote.Id })),
                CommandSource.WebViewUi)).Ok);

            // Calendar CRUD (create rejects explicit id, update returns not_found for missing id & preserves omitted fields)
            Assert.False((await dispatcher.DispatchAsync(
                Envelope("cal0", "data:crud", """{"entity":"calendar","action":"create","id":1,"title":"Bad","startAt":"2026-12-01T09:00:00Z","endAt":"2026-12-01T10:00:00Z"}"""),
                CommandSource.WebViewUi)).Ok);
            Assert.Equal("not_found", (await dispatcher.DispatchAsync(
                Envelope("cal_missing", "data:crud", """{"entity":"calendar","action":"update","id":99999,"title":"Missing"}"""),
                CommandSource.WebViewUi)).ErrorCode);

            BridgeResponse calCreate = await dispatcher.DispatchAsync(
                Envelope("cal1", "data:crud", """{"entity":"calendar","action":"create","title":"Standup","notes":"Daily room","startAt":"2026-12-01T09:00:00Z","endAt":"2026-12-01T09:30:00Z","recurrence":"daily","reminderMinutes":10}"""),
                CommandSource.WebViewUi);
            CalendarEvent createdEvent = Assert.IsType<CalendarEvent>(calCreate.Data);

            BridgeResponse calUpdate = await dispatcher.DispatchAsync(
                Envelope("cal2", "data:crud", JsonSerializer.Serialize(new { entity = "calendar", action = "update", id = createdEvent.Id, title = "Team Standup" })),
                CommandSource.WebViewUi);
            CalendarEvent updatedEvent = Assert.IsType<CalendarEvent>(calUpdate.Data);
            Assert.Equal("Team Standup", updatedEvent.Title);
            Assert.Equal("Daily room", updatedEvent.Notes);
            Assert.Equal("daily", updatedEvent.Recurrence);

            BridgeResponse calOcc = await dispatcher.DispatchAsync(
                Envelope("cal3", "data:crud", """{"entity":"calendar","action":"occurrences","from":"2026-12-01T00:00:00Z","to":"2026-12-03T23:59:59Z"}"""),
                CommandSource.WebViewUi);
            Assert.True(calOcc.Ok);
            Assert.Equal(3, Assert.IsAssignableFrom<IReadOnlyList<CalendarOccurrence>>(calOcc.Data).Count);

            Assert.True((await dispatcher.DispatchAsync(
                Envelope("cal4", "data:crud", JsonSerializer.Serialize(new { entity = "calendar", action = "delete", id = createdEvent.Id })),
                CommandSource.WebViewUi)).Ok);
        }
    }

    [Fact]
    public async Task Dispatcher_RoutesAndValidatesAlarmSnoozeAndDismissAndGuardsDisposedDbGate()
    {
        (SqliteConnection conn, AppStoragePaths paths) = await CreateInitializedDbAsync();
        await using (conn)
        {
            var alarmActions = new FakeAlarmActions();
            HostCommandDispatcher dispatcher = CreateDispatcher(conn, paths, alarmActions: alarmActions);

            // Missing or non-positive alarmId rejected.
            Assert.Equal("invalid_payload", (await dispatcher.DispatchAsync(
                Envelope("a0", "alarm:snooze", """{"alarmId":0}"""),
                CommandSource.WebViewUi)).ErrorCode);
            Assert.Equal("invalid_payload", (await dispatcher.DispatchAsync(
                Envelope("a1", "alarm:dismiss", """{"alarmId":-3}"""),
                CommandSource.WebViewUi)).ErrorCode);

            // Out-of-range snoozeMinutes rejected.
            Assert.Equal("invalid_payload", (await dispatcher.DispatchAsync(
                Envelope("a2", "alarm:snooze", """{"alarmId":5,"snoozeMinutes":0}"""),
                CommandSource.WebViewUi)).ErrorCode);
            Assert.Equal("invalid_payload", (await dispatcher.DispatchAsync(
                Envelope("a3", "alarm:snooze", """{"alarmId":5,"snoozeMinutes":61}"""),
                CommandSource.WebViewUi)).ErrorCode);
            Assert.Equal("invalid_payload", (await dispatcher.DispatchAsync(
                Envelope("a4", "alarm:snooze", """{"alarmId":5,"snoozeMinutes":"10"}"""),
                CommandSource.WebViewUi)).ErrorCode);

            // Valid snooze defaults snoozeMinutes to 5 when omitted and accepts 1..60.
            BridgeResponse snoozeDefault = await dispatcher.DispatchAsync(
                Envelope("a5", "alarm:snooze", """{"alarmId":11}"""),
                CommandSource.WebViewUi);
            Assert.True(snoozeDefault.Ok);

            BridgeResponse snoozeCustom = await dispatcher.DispatchAsync(
                Envelope("a6", "alarm:snooze", """{"alarmId":12,"snoozeMinutes":15}"""),
                CommandSource.WebViewUi);
            Assert.True(snoozeCustom.Ok);

            BridgeResponse dismiss = await dispatcher.DispatchAsync(
                Envelope("a7", "alarm:dismiss", """{"alarmId":11}"""),
                CommandSource.WebViewUi);
            Assert.True(dismiss.Ok);

            Assert.Equal([(11L, 5), (12L, 15)], alarmActions.Snoozed);
            Assert.Equal([11L], alarmActions.Dismissed);

            // Disposed dbGate converts ObjectDisposedException to OperationCanceledException without SemaphoreFullException.
            var disposedGate = new SemaphoreSlim(1, 1);
            disposedGate.Dispose();
            HostCommandDispatcher gatedDispatcher = CreateDispatcher(conn, paths, dbGate: disposedGate);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gatedDispatcher.DispatchAsync(
                Envelope("g1", "data:crud", """{"entity":"settings","action":"getAll"}"""),
                CommandSource.WebViewUi));
        }
    }

    [Fact]
    public async Task Dispatcher_BlocksInlineBackupImportOfShelfItemsFromUntrustedSources()
    {
        (SqliteConnection conn, AppStoragePaths paths) = await CreateInitializedDbAsync();
        await using (conn)
        {
            string localFile = Path.Combine(paths.BaseDir, "probe-target.txt");
            await File.WriteAllTextAsync(localFile, "top-secret-size-check");

            HostCommandDispatcher dispatcher = CreateDispatcher(conn, paths);
            string backupJson = JsonSerializer.Serialize(new
            {
                version = 1,
                shelfItems = new[] { new { filePath = localFile } },
            });

            foreach (CommandSource untrusted in new[] { CommandSource.WebViewUi, CommandSource.Phase2Assistant })
            {
                BridgeResponse resp = await dispatcher.DispatchAsync(
                    Envelope("imp-u", "app:importBackup", JsonSerializer.Serialize(new { json = backupJson })),
                    untrusted);

                Assert.True(resp.Ok);
                BackupImportResult result = Assert.IsType<BackupImportResult>(resp.Data);
                Assert.Equal(0, result.ImportedShelfItems);
                Assert.NotEmpty(result.SkippedReasons);
            }

            var shelfRepo = new ShelfClipboardRepository(conn, paths.ClipboardImagesDir);
            Assert.Empty(await shelfRepo.ListShelfItemsAsync());

            // HostInternal inline import is allowed to restore valid shelf items.
            BridgeResponse hostResp = await dispatcher.DispatchAsync(
                Envelope("imp-h", "app:importBackup", JsonSerializer.Serialize(new { json = backupJson })),
                CommandSource.HostInternal);
            Assert.True(hostResp.Ok);
            BackupImportResult hostResult = Assert.IsType<BackupImportResult>(hostResp.Data);
            Assert.Equal(1, hostResult.ImportedShelfItems);
            Assert.Single(await shelfRepo.ListShelfItemsAsync());
        }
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
        ISystemWindowActions? systemWindowActions = null,
        SemaphoreSlim? dbGate = null,
        IAlarmActions? alarmActions = null) =>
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
            paths.ClipboardImagesDir,
            dbGate,
            alarmActions);

    [Fact]
    public async Task Dispatcher_AcceptsSrtFormatForExportDocument()
    {
        (SqliteConnection conn, AppStoragePaths paths) = await CreateInitializedDbAsync();
        await using (conn)
        {
            HostCommandDispatcher dispatcher = CreateDispatcher(conn, paths);
            var fakeAi = new FakeAiExportHostService();
            dispatcher.BindAiHostService(fakeAi);

            BridgeResponse resp = await dispatcher.DispatchAsync(
                Envelope("exp-srt-1", "ai:exportDocument", """{"format":"srt","title":"subtitles","content":"1\r\n00:00:00,000 --> 00:00:02,000\r\nHalo"}"""),
                CommandSource.WebViewUi);

            Assert.True(resp.Ok);
            Assert.NotNull(fakeAi.LastExport);
            Assert.Equal("srt", fakeAi.LastExport!.Format);
            Assert.Equal("subtitles", fakeAi.LastExport.Title);
        }
    }

    private sealed class FakeAiExportHostService : IAiHostService
    {
        public MyPartner.Core.Ai.AiExportDocumentRequest? LastExport { get; private set; }

        public Task<object> StartPromptAsync(AiPromptDispatchRequest request, CommandSource source, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<string?> PromoteToStudioAsync(AiPromoteRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task CancelRequestAsync(string requestId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<MyPartner.Core.Ai.AiSnipCaptureResult> CaptureSnipAsync(string callerWindow, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<MyPartner.Core.Ai.AiSessionSummary>> ListSessionsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<MyPartner.Core.Ai.AiSessionSummary>>([]);
        public Task<MyPartner.Core.Ai.AiSessionDetail?> GetSessionAsync(string sessionId, CancellationToken cancellationToken = default) => Task.FromResult<MyPartner.Core.Ai.AiSessionDetail?>(null);
        public Task<bool> DeleteSessionAsync(string sessionId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<MyPartner.Core.Ai.AiSessionSummary?> RenameSessionAsync(string sessionId, string? title, bool? pinned, CancellationToken cancellationToken = default) => Task.FromResult<MyPartner.Core.Ai.AiSessionSummary?>(null);
        public Task<MyPartner.Core.Ai.AiExportResult> ExportDocumentAsync(MyPartner.Core.Ai.AiExportDocumentRequest request, CancellationToken cancellationToken = default)
        {
            LastExport = request;
            return Task.FromResult(new MyPartner.Core.Ai.AiExportResult(Cancelled: false, Success: true, SavedPath: @"C:\Temp\subtitles.srt", Format: request.Format));
        }
        public Task<MyPartner.Core.Ai.AiProviderStatusSnapshot> GetProviderStatusAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<string>> ListOllamaModelsAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<string>> ListProviderModelsAsync(string providerId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<MyPartner.Core.Ai.AiProviderSecretInfo> SaveProviderSecretAsync(string providerId, string apiKey, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> DeleteProviderSecretAsync(string providerId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<object> TestProviderConnectionAsync(string providerId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class FakeAlarmActions : IAlarmActions
    {
        public List<(long AlarmId, int Minutes)> Snoozed { get; } = [];
        public List<long> Dismissed { get; } = [];

        public Task SnoozeAlarmAsync(long alarmId, int snoozeMinutes, CancellationToken cancellationToken = default)
        {
            Snoozed.Add((alarmId, snoozeMinutes));
            return Task.CompletedTask;
        }

        public Task DismissAlarmAsync(long alarmId, CancellationToken cancellationToken = default)
        {
            Dismissed.Add(alarmId);
            return Task.CompletedTask;
        }
    }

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
        public string DefaultOutputId { get; private set; } = "dev-spk-1";
        public Task SetVolumeAsync(double normalizedVolume, CancellationToken cancellationToken = default) { LastVolume = normalizedVolume; return Task.CompletedTask; }
        public Task ToggleMuteAsync(CancellationToken cancellationToken = default) { MuteToggles++; return Task.CompletedTask; }
        public Task<IReadOnlyList<AudioOutputDeviceInfo>> ListOutputDevicesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AudioOutputDeviceInfo>>(
            [
                new("dev-spk-1", "Laptop Speakers", DefaultOutputId == "dev-spk-1", "speaker"),
                new("dev-bt-1", "Sony WH-1000XM5", DefaultOutputId == "dev-bt-1", "bluetooth"),
            ]);
        public Task<bool> SetDefaultOutputDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
        {
            DefaultOutputId = deviceId;
            return Task.FromResult(true);
        }
    }

    private sealed class FakeDisplayBrightnessService : IDisplayBrightnessService
    {
        public double? LastBrightness { get; private set; }
        public Task SetBrightnessAsync(double normalizedBrightness, CancellationToken cancellationToken = default) { LastBrightness = normalizedBrightness; return Task.CompletedTask; }
    }

    private sealed class FakeFileShelfActions : IFileShelfActions
    {
        public List<(FileShelfItem Item, FileOpenAction Action)> OpenedActions { get; } = [];
        public List<long> DraggedItemIds { get; } = [];
        public List<long> RevealedItemIds { get; } = [];
        public IReadOnlyList<string> PickedFilesToReturn { get; init; } = [];
        public Task StartDragOutAsync(FileShelfItem item, CancellationToken cancellationToken = default) { DraggedItemIds.Add(item.Id); return Task.CompletedTask; }
        public Task<FileOpenAction> OpenFileAsync(FileShelfItem item, FileOpenAction action, CancellationToken cancellationToken = default)
        {
            OpenedActions.Add((item, action));
            return Task.FromResult(action);
        }
        public Task RevealFileAsync(FileShelfItem item, CancellationToken cancellationToken = default) { RevealedItemIds.Add(item.Id); return Task.CompletedTask; }
        public Task<IReadOnlyList<string>> PickFilesAsync(CancellationToken cancellationToken = default) => Task.FromResult(PickedFilesToReturn);
    }

    private sealed class FakeSystemWindowActions : ISystemWindowActions
    {
        public IReadOnlyList<HitRectDip> LastHitRects { get; private set; } = [];
        public List<Uri> OpenedLinks { get; } = [];
        public List<long> CopiedClipboardIds { get; } = [];
        public List<bool> StartupStates { get; } = [];
        public int FocusRequestedCount { get; private set; }
        public int FocusReleasedCount { get; private set; }
        public int SettingsOpenedCount { get; private set; }
        public List<string> QuickActions { get; } = [];
        public Task SetHitRectsAsync(IReadOnlyList<HitRectDip> rects, CancellationToken cancellationToken = default) { LastHitRects = rects; return Task.CompletedTask; }
        public Task RequestFocusAsync(CancellationToken cancellationToken = default) { FocusRequestedCount++; return Task.CompletedTask; }
        public Task ReleaseFocusAsync(CancellationToken cancellationToken = default) { FocusReleasedCount++; return Task.CompletedTask; }
        public Task OpenSettingsWindowAsync(CancellationToken cancellationToken = default) { SettingsOpenedCount++; return Task.CompletedTask; }
        public Task<bool> SetStartupAsync(bool enabled, CancellationToken cancellationToken = default) { StartupStates.Add(enabled); return Task.FromResult(enabled); }
        public Task OpenExternalLinkAsync(Uri url, CancellationToken cancellationToken = default) { OpenedLinks.Add(url); return Task.CompletedTask; }
        public Task CopyClipboardItemAsync(ClipboardEntry entry, byte[]? imageBytes, CancellationToken cancellationToken = default) { CopiedClipboardIds.Add(entry.Id); return Task.CompletedTask; }
        public Task<string?> PickIcsFilePathAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> PickBackupImportPathAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> SaveBackupExportAsync(string jsonContent, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<QuickSystemActionResult> ExecuteQuickSystemActionAsync(string action, CancellationToken cancellationToken = default)
        {
            QuickActions.Add(action);
            return Task.FromResult(new QuickSystemActionResult(true, action, "OK", DarkModeEnabled: true));
        }
    }
}
