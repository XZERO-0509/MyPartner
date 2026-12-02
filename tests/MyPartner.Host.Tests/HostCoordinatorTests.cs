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
            () => null,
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
            () => null,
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
}
