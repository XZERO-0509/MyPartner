using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using MyPartner.Core.Bridge;
using MyPartner.Core.Repositories;
using MyPartner.Core.Security;
using MyPartner.Core.Storage;
using MyPartner.Host.Interop;
using MyPartner.Host.Services;
using MyPartner.Host.WebView;
using Xunit;
using WpfWebView2 = Microsoft.Web.WebView2.Wpf.WebView2;

namespace MyPartner.Host.Tests.Services;

public sealed class HostCoordinatorTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions CamelCaseJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = null,
    };

    private string _tempDir = string.Empty;
    private SqliteConnection _connection = null!;
    private SettingsRepository _settingsRepo = null!;
    private ShelfClipboardRepository _shelfRepo = null!;
    private HostCommandDispatcher _dispatcher = null!;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mypartner-host-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        string dbPath = Path.Combine(_tempDir, "test.db");
        _connection = await MyPartnerDatabase.InitializeAsync(dbPath);
        _settingsRepo = new SettingsRepository(_connection);
        var prodRepo = new ProductivityRepository(_connection);
        var calRepo = new CalendarRepository(_connection);
        _shelfRepo = new ShelfClipboardRepository(_connection, Path.Combine(_tempDir, "clipboard"));
        var backupService = new BackupService(_connection);

        _dispatcher = new HostCommandDispatcher(
            _settingsRepo,
            prodRepo,
            calRepo,
            _shelfRepo,
            backupService,
            clipboardImagesDir: Path.Combine(_tempDir, "clipboard"));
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
                // Best-effort temp directory cleanup on Windows.
            }
        }
    }

    [Fact]
    public async Task DispatchFromSettings_BroadcastsUpdatedSettingsToIslandAndReappliesHost()
    {
        List<(string Target, string Type, string Json)> pushed = [];
        HostSettingsSnapshot? appliedSettings = null;

        var coordinator = new HostSessionCoordinator(
            _dispatcher,
            _settingsRepo,
            _shelfRepo,
            pushToIsland: (type, payload) => pushed.Add(("island", type, JsonSerializer.Serialize(payload, CamelCaseJson))),
            pushToSettings: (type, payload) => pushed.Add(("settings", type, JsonSerializer.Serialize(payload, CamelCaseJson))),
            getMonitors: () =>
            [
                new DisplayMonitorInfo(@"\\.\DISPLAY1", "Main", true, new nint(1), new(0, 0, 1920, 1080), new(0, 0, 1920, 1032), 96, 96)
            ],
            onSettingsChanged: s => appliedSettings = s);

        string msg = """{"id":"1","type":"data:crud","payload":{"entity":"settings","action":"set","key":"scalePercent","value":125}}""";
        BridgeResponse response = await coordinator.HandleWebMessageAsync(msg, originWindow: HostOriginWindow.Settings);

        Assert.True(response.Ok);
        Assert.NotNull(appliedSettings);
        Assert.Equal(125, appliedSettings!.ScalePercent);

        // Broadcasts live update to Island without echoing back to Settings on every slider tick
        Assert.Contains(pushed, p => p.Target == "island" && p.Type == "app:bootstrap" && p.Json.Contains("125"));
        Assert.DoesNotContain(pushed, p => p.Target == "settings" && p.Type == "app:bootstrap");
    }

    [Fact]
    public async Task HandleDroppedFilesAsync_DispatchesHostInternalShelfAddAndPushesShelfUpdated()
    {
        List<(string Type, string Json)> islandPushes = [];
        var coordinator = new HostSessionCoordinator(
            _dispatcher,
            _settingsRepo,
            _shelfRepo,
            pushToIsland: (type, payload) => islandPushes.Add((type, JsonSerializer.Serialize(payload, CamelCaseJson))),
            pushToSettings: (_, _) => { },
            getMonitors: () => [],
            onSettingsChanged: _ => { });

        string validFile = Path.Combine(_tempDir, "dropped-note.txt");
        await File.WriteAllTextAsync(validFile, "hello");

        int added = await coordinator.HandleDroppedFilesAsync(
            [validFile, @"\\server\share\evil.txt", Path.Combine(_tempDir, "missing.txt")]);

        Assert.Equal(1, added);
        IReadOnlyList<FileShelfItem> items = await _shelfRepo.ListShelfItemsAsync();
        Assert.Single(items);
        Assert.Equal("dropped-note.txt", items[0].DisplayName);
        Assert.Contains(islandPushes, p => p.Type == "shelf:updated" && p.Json.Contains("dropped-note.txt"));
    }

    [Fact]
    public async Task ImportBackup_BroadcastsFullBootstrapToBothWindows()
    {
        List<(string Target, string Type, string Json)> pushed = [];
        HostSettingsSnapshot? applied = null;

        var coordinator = new HostSessionCoordinator(
            _dispatcher,
            _settingsRepo,
            _shelfRepo,
            pushToIsland: (type, payload) => pushed.Add(("island", type, JsonSerializer.Serialize(payload, CamelCaseJson))),
            pushToSettings: (type, payload) => pushed.Add(("settings", type, JsonSerializer.Serialize(payload, CamelCaseJson))),
            getMonitors: () => [],
            onSettingsChanged: s => applied = s);

        string backupJson = JsonSerializer.Serialize(new
        {
            version = 1,
            exportedAt = DateTimeOffset.UtcNow,
            settings = new Dictionary<string, object> { ["style"] = "notch", ["scalePercent"] = 115 },
        });

        string envelope = JsonSerializer.Serialize(new
        {
            id = "imp-1",
            type = "app:importBackup",
            payload = new { json = backupJson },
        });

        BridgeResponse response = await coordinator.HandleWebMessageAsync(envelope, originWindow: HostOriginWindow.Settings);

        Assert.True(response.Ok);
        Assert.NotNull(applied);
        Assert.Equal("notch", applied!.Style);
        Assert.Equal(115, applied.ScalePercent);
        Assert.Contains(pushed, p => p.Target == "island" && p.Type == "app:bootstrap");
        Assert.Contains(pushed, p => p.Target == "settings" && p.Type == "app:bootstrap");
    }

    [Fact]
    public async Task SetStartup_PersistsSettingAndBroadcastsToIsland()
    {
        List<(string Target, string Type, string Json)> pushed = [];
        HostSettingsSnapshot? applied = null;

        var systemActions = new HostSystemActions(
            Dispatcher.CurrentDispatcher,
            _ => { },
            () => { },
            () => { },
            () => Task.CompletedTask,
            () => null);

        var dispatcher = new HostCommandDispatcher(
            _settingsRepo,
            new ProductivityRepository(_connection),
            new CalendarRepository(_connection),
            _shelfRepo,
            new BackupService(_connection),
            systemWindowActions: systemActions);

        var coordinator = new HostSessionCoordinator(
            dispatcher,
            _settingsRepo,
            _shelfRepo,
            pushToIsland: (type, payload) => pushed.Add(("island", type, JsonSerializer.Serialize(payload, CamelCaseJson))),
            pushToSettings: (type, payload) => pushed.Add(("settings", type, JsonSerializer.Serialize(payload, CamelCaseJson))),
            getMonitors: () => [],
            onSettingsChanged: s => applied = s);

        string msg = """{"id":"st-1","type":"app:setStartup","payload":{"enabled":true}}""";
        BridgeResponse response = await coordinator.HandleWebMessageAsync(msg, HostOriginWindow.Settings);

        Assert.True(response.Ok);
        Assert.NotNull(applied);
        Assert.True(applied!.StartupEnabled);
        Assert.Contains(pushed, p => p.Target == "island" && p.Type == "app:bootstrap" && p.Json.Contains("\"startupEnabled\":true"));
    }

    [Fact]
    public async Task HostSystemActions_RejectsUnsafeExternalLinks()
    {
        var systemActions = new HostSystemActions(
            Dispatcher.CurrentDispatcher,
            _ => { },
            () => { },
            () => { },
            () => Task.CompletedTask,
            () => null);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            systemActions.OpenExternalLinkAsync(new Uri("file:///C:/Windows/System32/cmd.exe")));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            systemActions.OpenExternalLinkAsync(new Uri("ms-settings:windowsupdate")));
    }

    [Fact]
    public void WebViewBridgeHost_ResolvesStrictVirtualHostInReleaseAndValidatesTrustedOrigin()
    {
        (Uri entryUri, string expectedOrigin, bool isDev) = WebViewBridgeHost.ResolveEntryTarget("island.html");

#if !DEBUG
        Assert.False(isDev);
        Assert.Equal("https://app.mypartner.local", expectedOrigin);
        Assert.Equal("https://app.mypartner.local/island.html", entryUri.AbsoluteUri);
#endif
        Assert.True(BridgeSecurityGuard.IsTrustedSource(entryUri.AbsoluteUri, expectedOrigin));
        Assert.False(BridgeSecurityGuard.IsTrustedSource("https://evil.example/island.html", expectedOrigin));
        Assert.False(BridgeSecurityGuard.IsTrustedSource("http://app.mypartner.local/island.html", expectedOrigin));
    }

    [Fact]
    public async Task ToggleDndFromHostAsync_PersistsTogglesAndBroadcastsToBothWindows()
    {
        List<(string Target, string Type, string Json)> pushed = [];
        List<HostSettingsSnapshot> appliedSnapshots = [];

        var coordinator = new HostSessionCoordinator(
            _dispatcher,
            _settingsRepo,
            _shelfRepo,
            pushToIsland: (type, payload) => pushed.Add(("island", type, JsonSerializer.Serialize(payload, CamelCaseJson))),
            pushToSettings: (type, payload) => pushed.Add(("settings", type, JsonSerializer.Serialize(payload, CamelCaseJson))),
            getMonitors: () => [],
            onSettingsChanged: s => appliedSnapshots.Add(s));

        await coordinator.ToggleDndFromHostAsync();
        Assert.True((await coordinator.LoadSettingsAsync()).DndMode);
        Assert.Single(appliedSnapshots);
        Assert.True(appliedSnapshots[0].DndMode);
        Assert.Contains(pushed, p => p.Target == "island" && p.Type == "island:command" && p.Json.Contains("\"setDnd\"") && p.Json.Contains("\"enabled\":true"));
        Assert.Contains(pushed, p => p.Target == "settings" && p.Type == "island:command" && p.Json.Contains("\"setDnd\"") && p.Json.Contains("\"enabled\":true"));

        pushed.Clear();
        await coordinator.ToggleDndFromHostAsync();
        Assert.False((await coordinator.LoadSettingsAsync()).DndMode);
        Assert.Equal(2, appliedSnapshots.Count);
        Assert.False(appliedSnapshots[1].DndMode);
        Assert.Contains(pushed, p => p.Target == "island" && p.Type == "island:command" && p.Json.Contains("\"setDnd\"") && p.Json.Contains("\"enabled\":false"));
        Assert.Contains(pushed, p => p.Target == "settings" && p.Type == "island:command" && p.Json.Contains("\"setDnd\"") && p.Json.Contains("\"enabled\":false"));

        await coordinator.ToggleDndFromHostAsync(explicitEnabled: true);
        Assert.True((await coordinator.LoadSettingsAsync()).DndMode);
    }

    [Fact]
    public async Task TogglePrivacyModeFromHostAsync_PersistsTogglesAndBroadcastsToBothWindows()
    {
        List<(string Target, string Type, string Json)> pushed = [];
        List<HostSettingsSnapshot> appliedSnapshots = [];

        var coordinator = new HostSessionCoordinator(
            _dispatcher,
            _settingsRepo,
            _shelfRepo,
            pushToIsland: (type, payload) => pushed.Add(("island", type, JsonSerializer.Serialize(payload, CamelCaseJson))),
            pushToSettings: (type, payload) => pushed.Add(("settings", type, JsonSerializer.Serialize(payload, CamelCaseJson))),
            getMonitors: () => [],
            onSettingsChanged: s => appliedSnapshots.Add(s));

        await coordinator.TogglePrivacyModeFromHostAsync();
        Assert.True((await coordinator.LoadSettingsAsync()).PrivacyMode);
        Assert.Single(appliedSnapshots);
        Assert.True(appliedSnapshots[0].PrivacyMode);
        Assert.Contains(pushed, p => p.Target == "island" && p.Type == "island:command" && p.Json.Contains("\"setPrivacyMode\"") && p.Json.Contains("\"enabled\":true"));
        Assert.Contains(pushed, p => p.Target == "settings" && p.Type == "island:command" && p.Json.Contains("\"setPrivacyMode\"") && p.Json.Contains("\"enabled\":true"));

        pushed.Clear();
        await coordinator.TogglePrivacyModeFromHostAsync();
        Assert.False((await coordinator.LoadSettingsAsync()).PrivacyMode);
        Assert.Equal(2, appliedSnapshots.Count);
        Assert.False(appliedSnapshots[1].PrivacyMode);
        Assert.Contains(pushed, p => p.Target == "island" && p.Type == "island:command" && p.Json.Contains("\"setPrivacyMode\"") && p.Json.Contains("\"enabled\":false"));
        Assert.Contains(pushed, p => p.Target == "settings" && p.Type == "island:command" && p.Json.Contains("\"setPrivacyMode\"") && p.Json.Contains("\"enabled\":false"));

        await coordinator.TogglePrivacyModeFromHostAsync(explicitEnabled: true);
        Assert.True((await coordinator.LoadSettingsAsync()).PrivacyMode);
    }

    [Fact]
    public async Task SettingsGetAll_SyncsBootstrapOnlyWhenRequestedFromSettingsWindow()
    {
        using JsonDocument styleDoc = JsonDocument.Parse("\"notch\"");
        await _settingsRepo.SetAsync("style", styleDoc.RootElement.Clone());

        List<(string Target, string Type, string Json)> pushed = [];
        var coordinator = new HostSessionCoordinator(
            _dispatcher,
            _settingsRepo,
            _shelfRepo,
            pushToIsland: (type, payload) => pushed.Add(("island", type, JsonSerializer.Serialize(payload, CamelCaseJson))),
            pushToSettings: (type, payload) => pushed.Add(("settings", type, JsonSerializer.Serialize(payload, CamelCaseJson))),
            getMonitors: () =>
            [
                new DisplayMonitorInfo(@"\\.\DISPLAY1", "Main", true, new nint(1), new(0, 0, 1920, 1080), new(0, 0, 1920, 1032), 96, 96)
            ],
            onSettingsChanged: _ => { });

        const string getAllMsg = """{"id":"get-1","type":"data:crud","payload":{"entity":"settings","action":"getAll"}}""";

        BridgeResponse islandResponse = await coordinator.HandleWebMessageAsync(getAllMsg, originWindow: HostOriginWindow.Island);
        Assert.True(islandResponse.Ok);
        Assert.Empty(pushed);

        BridgeResponse settingsResponse = await coordinator.HandleWebMessageAsync(getAllMsg, originWindow: HostOriginWindow.Settings);
        Assert.True(settingsResponse.Ok);
        Assert.Contains(pushed, p => p.Target == "settings" && p.Type == "app:bootstrap" && p.Json.Contains("\"notch\""));
        Assert.DoesNotContain(pushed, p => p.Target == "island");
    }

    [Fact]
    public async Task BlockingModalAndDragOut_DoNotHoldDbGateAcrossInteractiveUiWait()
    {
        using var dbGate = new SemaphoreSlim(1, 1);
        string sampleFile = Path.Combine(_tempDir, "notes.txt");
        await File.WriteAllTextAsync(sampleFile, "hello shelf");

        var blockingActions = new BlockingFileShelfActions();
        var prodRepo = new ProductivityRepository(_connection);
        var calRepo = new CalendarRepository(_connection);
        var backupService = new BackupService(_connection);

        var gatedDispatcher = new HostCommandDispatcher(
            _settingsRepo,
            prodRepo,
            calRepo,
            _shelfRepo,
            backupService,
            fileShelfActions: blockingActions,
            clipboardImagesDir: Path.Combine(_tempDir, "clipboard"),
            dbGate: dbGate);

        var coordinator = new HostSessionCoordinator(
            gatedDispatcher,
            _settingsRepo,
            _shelfRepo,
            pushToIsland: (_, _) => { },
            pushToSettings: (_, _) => { },
            getMonitors: () => [],
            onSettingsChanged: _ => { },
            dbGate: dbGate);

        // 1. Start modal shelf:pickFiles and wait until blocked inside UI file picker.
        Task<BridgeResponse> pickTask = coordinator.HandleWebMessageAsync(
            """{"id":"pick-1","type":"shelf:pickFiles","payload":{}}""",
            HostOriginWindow.Island);
        await blockingActions.PickEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // While modal dialog is open, concurrent SQLite requests MUST NOT be blocked by _dbGate!
        BridgeResponse concurrentSet = await coordinator.HandleWebMessageAsync(
            """{"id":"set-1","type":"data:crud","payload":{"entity":"settings","action":"set","key":"scalePercent","value":135}}""",
            HostOriginWindow.Settings).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(concurrentSet.Ok);

        blockingActions.PickRelease.SetResult([sampleFile]);
        BridgeResponse pickResult = await pickTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(pickResult.Ok);

        FileShelfItem pinnedItem = Assert.Single(await _shelfRepo.ListShelfItemsAsync());

        // 2. Start blocking OLE shelf:startDragOut and wait until blocked inside DoDragDrop.
        string dragMsg = JsonSerializer.Serialize(new
        {
            id = "drag-1",
            type = "shelf:startDragOut",
            payload = new { itemId = pinnedItem.Id },
        });
        Task<BridgeResponse> dragTask = coordinator.HandleWebMessageAsync(dragMsg, HostOriginWindow.Island);
        await blockingActions.DragEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // While DoDragDrop loop runs, concurrent SQLite requests MUST STILL proceed without waiting on _dbGate!
        BridgeResponse concurrentList = await coordinator.HandleWebMessageAsync(
            """{"id":"list-1","type":"data:crud","payload":{"entity":"checklist","action":"list"}}""",
            HostOriginWindow.Island).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(concurrentList.Ok);

        blockingActions.DragRelease.SetResult();
        BridgeResponse dragResult = await dragTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(dragResult.Ok);
    }

    [Fact]
    public async Task BuildBootstrap_IncludesTimersAlarmsAndAudioBrightness_AndRoutesAlarmSnoozeDismiss()
    {
        var prodRepo = new ProductivityRepository(_connection);
        var calRepo = new CalendarRepository(_connection);
        var backupService = new BackupService(_connection);

        DateTimeOffset now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
        TimerAlarmItem alarm = await prodRepo.CreateTimerAlarmAsync(
            kind: "alarm",
            label: "Morning Alarm",
            durationSec: null,
            targetTime: now.AddSeconds(-5),
            enabled: true);

        List<(string Type, object Payload)> pushes = [];
        using var scheduler = new SchedulerService(
            prodRepo,
            calRepo,
            (t, p) => pushes.Add((t, p)),
            chimePlayer: _ => { },
            utcNowProvider: () => now);
        await scheduler.EvaluateTickAsync(now);

        var dispatcher = new HostCommandDispatcher(
            _settingsRepo,
            prodRepo,
            calRepo,
            _shelfRepo,
            backupService,
            alarmActions: scheduler);

        var coordinator = new HostSessionCoordinator(
            dispatcher,
            _settingsRepo,
            _shelfRepo,
            pushToIsland: (t, p) => pushes.Add((t, p)),
            pushToSettings: (_, _) => { },
            getMonitors: () => [],
            onSettingsChanged: _ => { },
            getHostActivities: () => scheduler.GetCurrentActivitiesSnapshot(),
            productivityRepository: prodRepo,
            getAudioBrightnessState: () => new SystemAudioBrightnessPayload(42, true, null, BrightnessSupported: false));

        object bootstrapObj = await coordinator.BuildBootstrapPayloadAsync();
        JsonElement bootstrapJson = JsonSerializer.SerializeToElement(bootstrapObj, CamelCaseJson);
        Assert.Single(bootstrapJson.GetProperty("timersAlarms").EnumerateArray());
        Assert.Equal("Morning Alarm", bootstrapJson.GetProperty("timersAlarms")[0].GetProperty("label").GetString());
        Assert.Equal(42, bootstrapJson.GetProperty("audioBrightness").GetProperty("volumePercent").GetInt32());
        Assert.True(bootstrapJson.GetProperty("audioBrightness").GetProperty("isMuted").GetBoolean());
        Assert.False(bootstrapJson.GetProperty("audioBrightness").GetProperty("brightnessSupported").GetBoolean());

        // Snooze via bridge
        string snoozeMsg = JsonSerializer.Serialize(new { id = "snz-1", type = "alarm:snooze", payload = new { alarmId = alarm.Id, snoozeMinutes = 10 } });
        BridgeResponse snoozeResp = await coordinator.HandleWebMessageAsync(snoozeMsg, HostOriginWindow.Island);
        Assert.True(snoozeResp.Ok);
        TimerAlarmItem? snoozed = await prodRepo.GetTimerAlarmAsync(alarm.Id);
        Assert.NotNull(snoozed);
        Assert.Equal(now.AddMinutes(10), snoozed!.TargetTime);
        Assert.Contains(pushes, p => p.Type == "app:bootstrap" && JsonSerializer.Serialize(p.Payload, CamelCaseJson).Contains("timersAlarms"));

        // Dismiss via bridge
        string dismissMsg = JsonSerializer.Serialize(new { id = "dsm-1", type = "alarm:dismiss", payload = new { alarmId = alarm.Id } });
        BridgeResponse dismissResp = await coordinator.HandleWebMessageAsync(dismissMsg, HostOriginWindow.Island);
        Assert.True(dismissResp.Ok);
        TimerAlarmItem? dismissed = await prodRepo.GetTimerAlarmAsync(alarm.Id);
        Assert.NotNull(dismissed);
        Assert.False(dismissed!.Enabled);
    }

    [Fact]
    public async Task ReconcileStartupSetting_SyncsPackagedMismatchAndPreservesUnpackagedSetting()
    {
        using JsonDocument falseDoc = JsonDocument.Parse("false");
        await _settingsRepo.SetAsync("startupEnabled", falseDoc.RootElement.Clone());

        // 1. Packaged OS reports Enabled while SQLite has false -> reconciles SQLite to true.
        var packagedEnabledBackend = new StubStartupBackend(isAvailable: true, StartupTaskOutcome.Enabled);
        var packagedEnabledCoordinator = new HostSessionCoordinator(
            _dispatcher,
            _settingsRepo,
            _shelfRepo,
            pushToIsland: (_, _) => { },
            pushToSettings: (_, _) => { },
            getMonitors: () => [],
            onSettingsChanged: _ => { },
            startupTaskService: new StartupTaskService(packagedEnabledBackend));

        HostSettingsSnapshot reconciledBoot = await packagedEnabledCoordinator.ReconcileAndLoadSettingsAsync();
        Assert.True(reconciledBoot.StartupEnabled);
        Assert.True((await packagedEnabledCoordinator.LoadSettingsAsync()).StartupEnabled);

        // 2. Packaged OS reports DisabledByUser while SQLite has true -> BuildBootstrap reconciles SQLite to false.
        var packagedDisabledBackend = new StubStartupBackend(isAvailable: true, StartupTaskOutcome.DisabledByUser);
        var packagedDisabledCoordinator = new HostSessionCoordinator(
            _dispatcher,
            _settingsRepo,
            _shelfRepo,
            pushToIsland: (_, _) => { },
            pushToSettings: (_, _) => { },
            getMonitors: () => [],
            onSettingsChanged: _ => { },
            startupTaskService: new StartupTaskService(packagedDisabledBackend));

        object bootstrapObj = await packagedDisabledCoordinator.BuildBootstrapPayloadAsync();
        JsonElement bootstrapJson = JsonSerializer.SerializeToElement(bootstrapObj, CamelCaseJson);
        Assert.False(bootstrapJson.GetProperty("settings").GetProperty("startupEnabled").GetBoolean());
        Assert.False((await packagedDisabledCoordinator.LoadSettingsAsync()).StartupEnabled);

        // 3. Unpackaged keeps SQLite value gracefully without throwing or overwriting.
        using JsonDocument trueDoc = JsonDocument.Parse("true");
        await _settingsRepo.SetAsync("startupEnabled", trueDoc.RootElement.Clone());
        var unpackagedBackend = new StubStartupBackend(isAvailable: false, StartupTaskOutcome.UnpackagedOrUnavailable);
        var unpackagedCoordinator = new HostSessionCoordinator(
            _dispatcher,
            _settingsRepo,
            _shelfRepo,
            pushToIsland: (_, _) => { },
            pushToSettings: (_, _) => { },
            getMonitors: () => [],
            onSettingsChanged: _ => { },
            startupTaskService: new StartupTaskService(unpackagedBackend));

        HostSettingsSnapshot unpackagedLoaded = await unpackagedCoordinator.ReconcileAndLoadSettingsAsync();
        Assert.True(unpackagedLoaded.StartupEnabled);
    }

    [Fact]
    public async Task HandleDroppedFilesAsync_IgnoresFilesWhenShelfModuleIsDisabled()
    {
        using JsonDocument falseDoc = JsonDocument.Parse("false");
        await _settingsRepo.SetAsync("moduleShelfClipboardEnabled", falseDoc.RootElement.Clone());

        List<string> pushedTypes = [];
        var coordinator = new HostSessionCoordinator(
            _dispatcher,
            _settingsRepo,
            _shelfRepo,
            pushToIsland: (t, _) => pushedTypes.Add(t),
            pushToSettings: (_, _) => { },
            getMonitors: () => [],
            onSettingsChanged: _ => { });

        string validFile = Path.Combine(_tempDir, "blocked-drop.txt");
        await File.WriteAllTextAsync(validFile, "hello");

        int added = await coordinator.HandleDroppedFilesAsync([validFile]);
        Assert.Equal(0, added);
        Assert.Empty(await _shelfRepo.ListShelfItemsAsync());
        Assert.Empty(pushedTypes);
    }

    [Fact]
    public async Task ShutdownDrainAndDisposedDbGate_CompleteCleanlyWithoutObjectDisposedException()
    {
        using var shutdownCts = new CancellationTokenSource();
        var blockingActions = new BlockingFileShelfActions();
        var gatedDispatcher = new HostCommandDispatcher(
            _settingsRepo,
            new ProductivityRepository(_connection),
            new CalendarRepository(_connection),
            _shelfRepo,
            new BackupService(_connection),
            fileShelfActions: blockingActions);

        var coordinator = new HostSessionCoordinator(
            gatedDispatcher,
            _settingsRepo,
            _shelfRepo,
            pushToIsland: (_, _) => { },
            pushToSettings: (_, _) => { },
            getMonitors: () => [],
            onSettingsChanged: _ => { },
            shutdownToken: shutdownCts.Token);

        Task<BridgeResponse> inFlight = coordinator.HandleWebMessageAsync(
            """{"id":"p1","type":"shelf:pickFiles","payload":{}}""",
            HostOriginWindow.Island);
        await blockingActions.PickEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // Cancelling shared shutdown token cancels the in-flight operation and Drain completes cleanly.
        shutdownCts.Cancel();
        Assert.True(coordinator.Drain(TimeSpan.FromMilliseconds(1500)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => inFlight);

        // Disposed _dbGate never throws ObjectDisposedException or SemaphoreFullException across Coordinator & FileShelfService.
        var disposedGate = new SemaphoreSlim(1, 1);
        disposedGate.Dispose();
        var disposedCoordinator = new HostSessionCoordinator(
            _dispatcher,
            _settingsRepo,
            _shelfRepo,
            pushToIsland: (_, _) => { },
            pushToSettings: (_, _) => { },
            getMonitors: () => [],
            onSettingsChanged: _ => { },
            dbGate: disposedGate);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => disposedCoordinator.LoadSettingsAsync());

        var shelfService = new FileShelfService(
            _shelfRepo,
            Dispatcher.CurrentDispatcher,
            () => null,
            () => null,
            dbGate: disposedGate);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => shelfService.RemoveItemAsync(1));

        // WebViewBridgeHost drains active message tasks before disposing _disposeCts on STA UI thread.
        Exception? staException = null;
        using var staDone = new ManualResetEventSlim(false);
        var staThread = new Thread(() =>
        {
            try
            {
                var enteredMsg = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var releaseMsg = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using var wv = new WpfWebView2();
                var bridgeHost = new WebViewBridgeHost(
                    wv,
                    _tempDir,
                    "island.html",
                    transparentBackground: true,
                    handleWebMessageAsync: async (_, ct) =>
                    {
                        enteredMsg.TrySetResult();
                        await releaseMsg.Task.WaitAsync(ct).ConfigureAwait(false);
                        return BridgeResponse.Success("1", "data:crud");
                    });

                Task trackedTask = bridgeHost.TrackAndHandleWebMessageAsync("""{"id":"1","type":"data:crud","payload":{}}""");
                Assert.True(enteredMsg.Task.Wait(TimeSpan.FromSeconds(10)));

                bridgeHost.Dispose();
                Assert.True(trackedTask.Wait(TimeSpan.FromSeconds(10)));
            }
            catch (Exception ex)
            {
                staException = ex;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
                staDone.Set();
            }
        });
        staThread.SetApartmentState(ApartmentState.STA);
        staThread.IsBackground = true;
        staThread.Start();
        Assert.True(staDone.Wait(TimeSpan.FromSeconds(30)));
        Assert.Null(staException);
    }

    [Fact]
    public void WebViewBridgeAndClipboardFastShutdown_CompleteWithoutBlockingOnInFlightTasks()
    {
        var clipboard = new ClipboardWatcherService(_shelfRepo, Path.Combine(_tempDir, "clip-fast"), (_, _) => { });
        var clipSw = System.Diagnostics.Stopwatch.StartNew();
        clipboard.Dispose(skipSystemEventsUnsubscribe: true, fastShutdown: true);
        clipSw.Stop();
        Assert.True(clipSw.ElapsedMilliseconds < 200, $"Expected Clipboard fast shutdown < 200ms, took {clipSw.ElapsedMilliseconds}ms.");

        var enteredMsg = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var neverCompletes = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        long disposeElapsedMs = -1;
        Exception? staException = null;
        using var staDone = new ManualResetEventSlim(false);
        var staThread = new Thread(() =>
        {
            try
            {
                using var wv = new WpfWebView2();
                var bridgeHost = new WebViewBridgeHost(
                    wv,
                    _tempDir,
                    "island.html",
                    transparentBackground: true,
                    handleWebMessageAsync: async (_, _) =>
                    {
                        enteredMsg.TrySetResult();
                        await neverCompletes.Task.ConfigureAwait(false);
                        return BridgeResponse.Success("1", "data:crud");
                    });

                _ = bridgeHost.TrackAndHandleWebMessageAsync("""{"id":"1","type":"data:crud","payload":{}}""");
                Assert.True(enteredMsg.Task.Wait(TimeSpan.FromSeconds(10)));

                var sw = System.Diagnostics.Stopwatch.StartNew();
                bridgeHost.Dispose(fastShutdown: true);
                sw.Stop();
                disposeElapsedMs = sw.ElapsedMilliseconds;
            }
            catch (Exception ex)
            {
                staException = ex;
            }
            finally
            {
                neverCompletes.TrySetResult();
                Dispatcher.CurrentDispatcher.InvokeShutdown();
                staDone.Set();
            }
        });
        staThread.SetApartmentState(ApartmentState.STA);
        staThread.IsBackground = true;
        staThread.Start();
        Assert.True(staDone.Wait(TimeSpan.FromSeconds(30)));
        Assert.Null(staException);
        Assert.InRange(disposeElapsedMs, 0, 250);
    }

    [Fact]
    public async Task BuildSettingsBootstrapPayloadAsync_OmitsClipboardAndShelfData()
    {
        await _shelfRepo.AddClipboardTextAsync("secret-clipboard-token");
        string sampleFile = Path.Combine(_tempDir, "doc.txt");
        await File.WriteAllTextAsync(sampleFile, "hello");
        await _shelfRepo.AddShelfItemAsync(sampleFile);

        var coordinator = new HostSessionCoordinator(
            _dispatcher,
            _settingsRepo,
            _shelfRepo,
            pushToIsland: (_, _) => { },
            pushToSettings: (_, _) => { },
            getMonitors: () => [],
            onSettingsChanged: _ => { });

        object settingsBootstrap = await coordinator.BuildSettingsBootstrapPayloadAsync();
        JsonElement doc = JsonSerializer.SerializeToElement(settingsBootstrap, CamelCaseJson);
        Assert.True(doc.TryGetProperty("settings", out _));
        Assert.True(doc.TryGetProperty("monitors", out _));
        Assert.False(doc.TryGetProperty("clipboardEntries", out _));
        Assert.False(doc.TryGetProperty("shelfItems", out _));
    }

    [Fact]
    public async Task HandleWebMessageAsync_EnforcesWindowRoleLeastPrivilege()
    {
        var coordinator = new HostSessionCoordinator(
            _dispatcher,
            _settingsRepo,
            _shelfRepo,
            pushToIsland: (_, _) => { },
            pushToSettings: (_, _) => { },
            getMonitors: () => [],
            onSettingsChanged: _ => { });

        // Island cannot invoke Settings-only administrative commands.
        foreach (string adminCmd in new[] { "app:setStartup", "app:exportBackup", "app:importBackup", "app:openAppLocation", "app:runUpdate" })
        {
            string msg = JsonSerializer.Serialize(new { id = "adm-1", type = adminCmd, payload = new { } });
            BridgeResponse resp = await coordinator.HandleWebMessageAsync(msg, HostOriginWindow.Island);
            Assert.False(resp.Ok);
            Assert.Equal("unauthorized_window", resp.ErrorCode);
        }

        // Settings cannot invoke Island-only shell/media/clipboard copy commands.
        foreach (string islandCmd in new[] { "shelf:openFile", "clipboard:copyItem", "app:openExternalLink" })
        {
            string msg = JsonSerializer.Serialize(new { id = "isl-1", type = islandCmd, payload = new { } });
            BridgeResponse resp = await coordinator.HandleWebMessageAsync(msg, HostOriginWindow.Settings);
            Assert.False(resp.Ok);
            Assert.Equal("unauthorized_window", resp.ErrorCode);
        }
    }

    [Fact]
    public void WebViewBridgeHost_IsAllowedWebResourceUri_BlocksUntrustedOrigins()
    {
        const string expected = WebViewBridgeHost.VirtualOrigin;
        Assert.True(WebViewBridgeHost.IsAllowedWebResourceUri($"{expected}/assets/app.js", expected));
        Assert.True(WebViewBridgeHost.IsAllowedWebResourceUri("data:image/png;base64,AAAA", expected));
        Assert.True(WebViewBridgeHost.IsAllowedWebResourceUri("blob:https://app.mypartner.local/123", expected));
        Assert.False(WebViewBridgeHost.IsAllowedWebResourceUri("https://evil.example/payload.js", expected));
        Assert.False(WebViewBridgeHost.IsAllowedWebResourceUri("file:///C:/Windows/win.ini", expected));
        Assert.False(WebViewBridgeHost.IsAllowedWebResourceUri("ws://localhost:5173/hmr", expected, allowLoopbackWebSocket: false));
        Assert.True(WebViewBridgeHost.IsAllowedWebResourceUri("ws://localhost:5173/hmr", expected, allowLoopbackWebSocket: true));
    }

    [Fact]
    public async Task AppLocationAndUpdateCommands_ValidateTargetsAndResolveRecordedInstallInfo()
    {
        // Create fake repo & staged bin dir with install-info.json
        string fakeRepo = Path.Combine(_tempDir, "FakeRepo");
        Directory.CreateDirectory(Path.Combine(fakeRepo, "packaging"));
        await File.WriteAllTextAsync(Path.Combine(fakeRepo, "MyPartner.sln"), "");
        await File.WriteAllTextAsync(Path.Combine(fakeRepo, "update.cmd"), "@echo off");
        await File.WriteAllTextAsync(Path.Combine(fakeRepo, "packaging", "Update-MyPartner.ps1"), "# stub");

        string stagedBin = Path.Combine(_tempDir, "StagedInstall");
        Directory.CreateDirectory(stagedBin);
        string infoJson = JsonSerializer.Serialize(new
        {
            repoRoot = fakeRepo,
            installDir = stagedBin,
            mode = "sparse",
        });
        await File.WriteAllTextAsync(Path.Combine(stagedBin, "install-info.json"), infoJson);

        (string? resolvedRepo, string? resolvedInstallDir) = HostSystemActions.ResolveRepoRoot(stagedBin);
        Assert.Equal(Path.GetFullPath(fakeRepo), resolvedRepo);
        Assert.Equal(stagedBin, resolvedInstallDir);

        // Dispatcher & Settings-window authorization + payload allowlist validation
        var systemActions = new StubAppLocationSystemActions();
        var calRepo = new CalendarRepository(_connection);
        var prodRepo = new ProductivityRepository(_connection);
        var backupService = new BackupService(_connection);
        var dispatcher = new HostCommandDispatcher(
            _settingsRepo,
            prodRepo,
            calRepo,
            _shelfRepo,
            backupService,
            systemWindowActions: systemActions);

        var coordinator = new HostSessionCoordinator(
            dispatcher,
            _settingsRepo,
            _shelfRepo,
            pushToIsland: (_, _) => { },
            pushToSettings: (_, _) => { },
            getMonitors: () => [],
            onSettingsChanged: _ => { });

        BridgeResponse installResp = await coordinator.HandleWebMessageAsync(
            """{"id":"loc-1","type":"app:openAppLocation","payload":{"target":"install"}}""",
            HostOriginWindow.Settings);
        Assert.True(installResp.Ok);
        Assert.Equal("install", systemActions.LastTarget);

        BridgeResponse dataResp = await coordinator.HandleWebMessageAsync(
            """{"id":"loc-2","type":"app:openAppLocation","payload":{"target":"data"}}""",
            HostOriginWindow.Settings);
        Assert.True(dataResp.Ok);
        Assert.Equal("data", systemActions.LastTarget);

        BridgeResponse invalidTarget = await coordinator.HandleWebMessageAsync(
            """{"id":"loc-3","type":"app:openAppLocation","payload":{"target":"../Windows"}}""",
            HostOriginWindow.Settings);
        Assert.False(invalidTarget.Ok);
        Assert.Equal("invalid_payload", invalidTarget.ErrorCode);

        BridgeResponse updateResp = await coordinator.HandleWebMessageAsync(
            """{"id":"upd-1","type":"app:runUpdate","payload":{}}""",
            HostOriginWindow.Settings);
        Assert.True(updateResp.Ok);
        Assert.True(systemActions.RunUpdateCalled);
    }

    [Fact]
    public void IsCommandAllowedForWindow_EnforcesPhase2APrivilegeBoundaries()
    {
        // Island can trigger quick AI/translate/snip & open studio, but never modify API secrets or run exports/backups
        Assert.True(HostSessionCoordinator.IsCommandAllowedForWindow("app:openAiStudio", HostOriginWindow.Island));
        Assert.True(HostSessionCoordinator.IsCommandAllowedForWindow("ai:sendPrompt", HostOriginWindow.Island));
        Assert.True(HostSessionCoordinator.IsCommandAllowedForWindow("ai:promoteToStudio", HostOriginWindow.Island));
        Assert.False(HostSessionCoordinator.IsCommandAllowedForWindow("ai:saveProviderSecret", HostOriginWindow.Island));
        Assert.False(HostSessionCoordinator.IsCommandAllowedForWindow("ai:exportDocument", HostOriginWindow.Island));
        Assert.False(HostSessionCoordinator.IsCommandAllowedForWindow("app:exportBackup", HostOriginWindow.Island));

        // AiStudio can manage sessions, export docs, control chrome, and trigger data:crud actions,
        // but cannot touch raw provider API keys or backup exports.
        Assert.True(HostSessionCoordinator.IsCommandAllowedForWindow("ai:listSessions", HostOriginWindow.AiStudio));
        Assert.True(HostSessionCoordinator.IsCommandAllowedForWindow("ai:exportDocument", HostOriginWindow.AiStudio));
        Assert.True(HostSessionCoordinator.IsCommandAllowedForWindow("studio:windowControl", HostOriginWindow.AiStudio));
        Assert.True(HostSessionCoordinator.IsCommandAllowedForWindow("data:crud", HostOriginWindow.AiStudio));
        Assert.False(HostSessionCoordinator.IsCommandAllowedForWindow("ai:saveProviderSecret", HostOriginWindow.AiStudio));
        Assert.False(HostSessionCoordinator.IsCommandAllowedForWindow("ai:deleteProviderSecret", HostOriginWindow.AiStudio));
        Assert.False(HostSessionCoordinator.IsCommandAllowedForWindow("app:exportBackup", HostOriginWindow.AiStudio));

        // Settings exclusively owns secret persistence & connection testing
        Assert.True(HostSessionCoordinator.IsCommandAllowedForWindow("ai:saveProviderSecret", HostOriginWindow.Settings));
        Assert.True(HostSessionCoordinator.IsCommandAllowedForWindow("ai:deleteProviderSecret", HostOriginWindow.Settings));
        Assert.True(HostSessionCoordinator.IsCommandAllowedForWindow("ai:testProviderConnection", HostOriginWindow.Settings));
        Assert.True(HostSessionCoordinator.IsCommandAllowedForWindow("ai:listProviderModels", HostOriginWindow.Settings));
        Assert.True(HostSessionCoordinator.IsCommandAllowedForWindow("ai:listProviderModels", HostOriginWindow.AiStudio));
        Assert.False(HostSessionCoordinator.IsCommandAllowedForWindow("ai:listProviderModels", HostOriginWindow.Island));

        // Weather & Notebook topic collection boundaries
        Assert.True(HostSessionCoordinator.IsCommandAllowedForWindow("weather:get", HostOriginWindow.Island));
        Assert.True(HostSessionCoordinator.IsCommandAllowedForWindow("weather:get", HostOriginWindow.AiStudio));
        Assert.True(HostSessionCoordinator.IsCommandAllowedForWindow("weather:setLocation", HostOriginWindow.Settings));
        Assert.True(HostSessionCoordinator.IsCommandAllowedForWindow("notebook:create", HostOriginWindow.AiStudio));
        Assert.True(HostSessionCoordinator.IsCommandAllowedForWindow("notebook:pickFiles", HostOriginWindow.AiStudio));
        Assert.False(HostSessionCoordinator.IsCommandAllowedForWindow("notebook:delete", HostOriginWindow.Island));

        // v3.0 Paket All-Rounder commands: Island only (least-privilege)
        string[] v3IslandCommands =
        [
            "media:openLyricsStage",
            "audio:listAppSessions",
            "audio:setAppSessionVolume",
            "audio:setAppSessionMute",
            "shelf:startLanShare",
            "shelf:stopLanShare",
            "shelf:getLanShareStatus",
        ];
        foreach (string cmd in v3IslandCommands)
        {
            Assert.True(HostSessionCoordinator.IsCommandAllowedForWindow(cmd, HostOriginWindow.Island));
            Assert.False(HostSessionCoordinator.IsCommandAllowedForWindow(cmd, HostOriginWindow.Settings));
            Assert.False(HostSessionCoordinator.IsCommandAllowedForWindow(cmd, HostOriginWindow.AiStudio));
        }
    }

    [Fact]
    public async Task StudioWindowControl_SetThemeDispatchesOnlyFromAiStudio()
    {
        var calRepo = new CalendarRepository(_connection);
        var prodRepo = new ProductivityRepository(_connection);
        var backupService = new BackupService(_connection);
        var stubStudioActions = new StubStudioWindowActions();
        var dispatcher = new HostCommandDispatcher(
            _settingsRepo,
            prodRepo,
            calRepo,
            _shelfRepo,
            backupService);
        dispatcher.BindStudioWindowActions(stubStudioActions);

        var coordinator = new HostSessionCoordinator(
            dispatcher,
            _settingsRepo,
            _shelfRepo,
            pushToIsland: (_, _) => { },
            pushToSettings: (_, _) => { },
            getMonitors: () => [],
            onSettingsChanged: _ => { });

        BridgeResponse okResp = await coordinator.HandleWebMessageAsync(
            """{"id":"th-1","type":"studio:windowControl","payload":{"action":"setTheme","value":"dark"}}""",
            HostOriginWindow.AiStudio);
        Assert.True(okResp.Ok);
        Assert.Equal("setTheme", stubStudioActions.LastAction);
        Assert.Equal("dark", stubStudioActions.LastValue);

        BridgeResponse deniedResp = await coordinator.HandleWebMessageAsync(
            """{"id":"th-2","type":"studio:windowControl","payload":{"action":"setTheme","value":"light"}}""",
            HostOriginWindow.Island);
        Assert.False(deniedResp.Ok);
        Assert.Equal("unauthorized_window", deniedResp.ErrorCode);
    }

    private sealed class StubStudioWindowActions : IStudioWindowActions
    {
        public string? LastAction { get; private set; }
        public string? LastValue { get; private set; }

        public Task ApplyWindowControlAsync(
            string action,
            string? stringValue = null,
            bool? boolValue = null,
            CancellationToken cancellationToken = default)
        {
            LastAction = action;
            LastValue = stringValue;
            return Task.CompletedTask;
        }
    }

    private sealed class StubAppLocationSystemActions : ISystemWindowActions
    {
        public string? LastTarget { get; private set; }
        public bool RunUpdateCalled { get; private set; }

        public Task SetHitRectsAsync(IReadOnlyList<MyPartner.Core.Island.HitRectDip> rects, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RequestFocusAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ReleaseFocusAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task OpenSettingsWindowAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> SetStartupAsync(bool enabled, CancellationToken cancellationToken = default) => Task.FromResult(enabled);
        public Task OpenExternalLinkAsync(Uri url, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task CopyClipboardItemAsync(ClipboardEntry entry, byte[]? imageBytes, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<string?> PickIcsFilePathAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> PickBackupImportPathAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> SaveBackupExportAsync(string jsonContent, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        public Task<AppLocationResult> OpenAppLocationAsync(string target, CancellationToken cancellationToken = default)
        {
            LastTarget = target;
            return Task.FromResult(new AppLocationResult(target, @"C:\Demo\MyPartner", target == "install"));
        }

        public Task<AppUpdateLaunchResult> RunUpdateAsync(CancellationToken cancellationToken = default)
        {
            RunUpdateCalled = true;
            return Task.FromResult(new AppUpdateLaunchResult(true, "started", @"C:\Demo\MyPartner"));
        }
    }

    private sealed class StubStartupBackend(bool isAvailable, StartupTaskOutcome outcome) : IStartupTaskBackend
    {
        public Task<StartupTaskStatus> GetStatusAsync(string taskId, CancellationToken cancellationToken)
        {
            bool enabled = outcome is StartupTaskOutcome.Enabled or StartupTaskOutcome.EnabledByPolicy;
            return Task.FromResult(new StartupTaskStatus(isAvailable, enabled, outcome, null));
        }

        public Task<StartupToggleResult> SetEnabledAsync(string taskId, bool enabled, CancellationToken cancellationToken) =>
            Task.FromResult(new StartupToggleResult(isAvailable, enabled, outcome, null));
    }

    private sealed class BlockingFileShelfActions : IFileShelfActions
    {
        public TaskCompletionSource PickEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<IReadOnlyList<string>> PickRelease { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource DragEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource DragRelease { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<IReadOnlyList<string>> PickFilesAsync(CancellationToken cancellationToken = default)
        {
            PickEntered.TrySetResult();
            return await PickRelease.Task.WaitAsync(cancellationToken);
        }

        public async Task StartDragOutAsync(FileShelfItem item, CancellationToken cancellationToken = default)
        {
            DragEntered.TrySetResult();
            await DragRelease.Task.WaitAsync(cancellationToken);
        }

        public Task<FileOpenAction> OpenFileAsync(FileShelfItem item, FileOpenAction action, CancellationToken cancellationToken = default) =>
            Task.FromResult(action);

        public Task RevealFileAsync(FileShelfItem item, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
