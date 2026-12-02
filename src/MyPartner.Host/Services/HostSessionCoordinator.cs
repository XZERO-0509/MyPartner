using System.IO;
using System.Text.Json;
using MyPartner.Core.Bridge;
using MyPartner.Core.Repositories;
using MyPartner.Core.Security;
using MyPartner.Host.Interop;

namespace MyPartner.Host.Services;

internal enum HostOriginWindow
{
    Island,
    Settings,
}

/// <summary>
/// Coordinates WebView IPC dispatch, live settings/data synchronization between Island and Settings windows,
/// serialized SQLite access, and HostInternal file-drop registration onto the File Shelf.
/// </summary>
internal sealed class HostSessionCoordinator
{
    private readonly HostCommandDispatcher _dispatcher;
    private readonly SettingsRepository _settingsRepository;
    private readonly ShelfClipboardRepository _shelfClipboardRepository;
    private readonly Action<string, object> _pushToIsland;
    private readonly Action<string, object> _pushToSettings;
    private readonly Func<IReadOnlyList<DisplayMonitorInfo>> _getMonitors;
    private readonly Action<HostSettingsSnapshot> _onSettingsChanged;
    private readonly SemaphoreSlim? _dbGate;
    private readonly Action<string, bool>? _onPomodoroLogged;
    private readonly Action? _onScheduleDataChanged;
    private readonly Func<IReadOnlyList<HostLiveActivityPayload>>? _getHostActivities;

    public HostSessionCoordinator(
        HostCommandDispatcher dispatcher,
        SettingsRepository settingsRepository,
        ShelfClipboardRepository shelfClipboardRepository,
        Action<string, object> pushToIsland,
        Action<string, object> pushToSettings,
        Func<IReadOnlyList<DisplayMonitorInfo>> getMonitors,
        Action<HostSettingsSnapshot> onSettingsChanged,
        SemaphoreSlim? dbGate = null,
        Action<string, bool>? onPomodoroLogged = null,
        Action? onScheduleDataChanged = null,
        Func<IReadOnlyList<HostLiveActivityPayload>>? getHostActivities = null)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _settingsRepository = settingsRepository ?? throw new ArgumentNullException(nameof(settingsRepository));
        _shelfClipboardRepository = shelfClipboardRepository ?? throw new ArgumentNullException(nameof(shelfClipboardRepository));
        _pushToIsland = pushToIsland ?? throw new ArgumentNullException(nameof(pushToIsland));
        _pushToSettings = pushToSettings ?? throw new ArgumentNullException(nameof(pushToSettings));
        _getMonitors = getMonitors ?? throw new ArgumentNullException(nameof(getMonitors));
        _onSettingsChanged = onSettingsChanged ?? throw new ArgumentNullException(nameof(onSettingsChanged));
        _dbGate = dbGate;
        _onPomodoroLogged = onPomodoroLogged;
        _onScheduleDataChanged = onScheduleDataChanged;
        _getHostActivities = getHostActivities;
    }

    public Task<HostSettingsSnapshot> LoadSettingsAsync(CancellationToken cancellationToken = default) =>
        RunWithDbGateAsync(() => LoadSettingsCoreAsync(cancellationToken), cancellationToken);

    public Task<object> BuildBootstrapPayloadAsync(CancellationToken cancellationToken = default) =>
        RunWithDbGateAsync(() => BuildBootstrapPayloadCoreAsync(cancellationToken), cancellationToken);

    public async Task<BridgeResponse> HandleWebMessageAsync(
        string rawJson,
        HostOriginWindow originWindow,
        CancellationToken cancellationToken = default)
    {
        if (!BridgeEnvelope.TryParse(rawJson, out BridgeEnvelope? envelope, out string? error) || envelope is null)
        {
            return BridgeResponse.Failure(null, "bridge:error", "invalid_envelope", error ?? "Invalid bridge message.");
        }

        BridgeResponse response = await _dispatcher.DispatchAsync(envelope, CommandSource.WebViewUi, cancellationToken).ConfigureAwait(false);
        if (!response.Ok)
        {
            return response;
        }

        await HandlePostDispatchSyncAsync(envelope, response, originWindow, cancellationToken).ConfigureAwait(false);
        return response;
    }

    /// <summary>
    /// Validates dropped OS file paths and pins each valid local file to the File Shelf
    /// strictly via <see cref="CommandSource.HostInternal"/>.
    /// </summary>
    public Task<int> HandleDroppedFilesAsync(
        IEnumerable<string>? filePaths,
        CancellationToken cancellationToken = default)
    {
        if (filePaths is null)
        {
            return Task.FromResult(0);
        }

        return HandleDroppedFilesCoreAsync(filePaths, cancellationToken);
    }

    public Task TogglePrivacyModeFromHostAsync(bool? explicitEnabled = null, CancellationToken cancellationToken = default) =>
        RunWithDbGateAsync(async () =>
        {
            HostSettingsSnapshot current = await LoadSettingsCoreAsync(cancellationToken).ConfigureAwait(false);
            bool next = explicitEnabled ?? !current.PrivacyMode;
            await PersistSettingAndBroadcastCommandCoreAsync(
                key: "privacyMode",
                value: next,
                commandName: "setPrivacyMode",
                enabled: next,
                cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task ToggleDndFromHostAsync(bool? explicitEnabled = null, CancellationToken cancellationToken = default) =>
        RunWithDbGateAsync(async () =>
        {
            HostSettingsSnapshot current = await LoadSettingsCoreAsync(cancellationToken).ConfigureAwait(false);
            bool next = explicitEnabled ?? !current.DndMode;
            await PersistSettingAndBroadcastCommandCoreAsync(
                key: "dndMode",
                value: next,
                commandName: "setDnd",
                enabled: next,
                cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    private async Task<HostSettingsSnapshot> LoadSettingsCoreAsync(CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, JsonElement> raw = await _settingsRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        return HostSettingsSnapshot.FromDictionary(raw);
    }

    private async Task<object> BuildBootstrapPayloadCoreAsync(CancellationToken cancellationToken)
    {
        HostSettingsSnapshot settings = await LoadSettingsCoreAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<DisplayMonitorInfo> monitors = _getMonitors();
        IReadOnlyList<FileShelfItem> shelfItems = await _shelfClipboardRepository.ListShelfItemsAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<ClipboardEntry> clipboardEntries = await _shelfClipboardRepository.ListClipboardEntriesAsync(cancellationToken).ConfigureAwait(false);
        object activities = _getHostActivities?.Invoke() is { Count: > 0 } hostActs
            ? hostActs
            : Array.Empty<object>();

        return new
        {
            settings,
            monitors = monitors.Select(static m => m.ToBridgeDescriptor()).ToArray(),
            activities,
            shelfItems,
            clipboardEntries,
        };
    }

    private async Task<int> HandleDroppedFilesCoreAsync(
        IEnumerable<string> filePaths,
        CancellationToken cancellationToken)
    {
        int addedCount = 0;
        foreach (string rawPath in filePaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                continue;
            }

            PathValidationResult validation = FilePathValidator.ValidateLocalPath(rawPath);
            if (!validation.IsValid || !File.Exists(validation.CanonicalPath))
            {
                continue;
            }

            using JsonDocument payloadDoc = JsonDocument.Parse(
                JsonSerializer.Serialize(new
                {
                    entity = "shelf",
                    action = "add",
                    filePath = validation.CanonicalPath,
                }));

            var envelope = new BridgeEnvelope(null, "data:crud", payloadDoc.RootElement.Clone());
            BridgeResponse res = await _dispatcher.DispatchAsync(envelope, CommandSource.HostInternal, cancellationToken).ConfigureAwait(false);
            if (res.Ok)
            {
                addedCount++;
            }
        }

        if (addedCount > 0)
        {
            IReadOnlyList<FileShelfItem> items = await RunWithDbGateAsync(
                () => _shelfClipboardRepository.ListShelfItemsAsync(cancellationToken),
                cancellationToken).ConfigureAwait(false);
            _pushToIsland("shelf:updated", new { items });
        }

        return addedCount;
    }

    private async Task PersistSettingAndBroadcastCommandCoreAsync(
        string key,
        bool value,
        string commandName,
        bool enabled,
        CancellationToken cancellationToken)
    {
        using JsonDocument doc = JsonDocument.Parse(value ? "true" : "false");
        await _settingsRepository.SetAsync(key, doc.RootElement.Clone(), cancellationToken).ConfigureAwait(false);

        HostSettingsSnapshot updated = await LoadSettingsCoreAsync(cancellationToken).ConfigureAwait(false);
        _onSettingsChanged(updated);

        var cmdPayload = new { command = commandName, enabled };
        _pushToIsland("island:command", cmdPayload);
        _pushToSettings("island:command", cmdPayload);
    }

    private async Task HandlePostDispatchSyncAsync(
        BridgeEnvelope envelope,
        BridgeResponse response,
        HostOriginWindow originWindow,
        CancellationToken cancellationToken)
    {
        switch (envelope.Type)
        {
            case "data:crud":
            {
                string? entity = TryReadString(envelope.Payload, "entity");
                string? action = TryReadString(envelope.Payload, "action");

                if (entity == "settings" && action is "set" or "delete")
                {
                    HostSettingsSnapshot snapshot = await LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
                    PublishSettingsBootstrap(snapshot, originWindow);
                }
                else if (entity == "settings" && action == "getAll" && originWindow == HostOriginWindow.Settings)
                {
                    object bootstrap = await BuildBootstrapPayloadAsync(cancellationToken).ConfigureAwait(false);
                    _pushToSettings("app:bootstrap", bootstrap);
                }
                else if (entity == "shelf" && action == "add")
                {
                    IReadOnlyList<FileShelfItem> items = await RunWithDbGateAsync(
                        () => _shelfClipboardRepository.ListShelfItemsAsync(cancellationToken),
                        cancellationToken).ConfigureAwait(false);
                    _pushToIsland("shelf:updated", new { items });
                }
                else if (entity == "pomodoro" && action is "log" or "create")
                {
                    string phase = TryReadString(envelope.Payload, "phase") ?? "focus";
                    bool completed = envelope.Payload.TryGetProperty("completed", out JsonElement compElem) &&
                                     compElem.ValueKind == JsonValueKind.True;
                    _onPomodoroLogged?.Invoke(phase, completed);
                }
                else if ((entity is "timerAlarm" or "timersAlarms" or "calendar") &&
                         action is "create" or "update" or "upsert" or "delete")
                {
                    _onScheduleDataChanged?.Invoke();
                }

                break;
            }
            case "calendar:importIcs":
            {
                _onScheduleDataChanged?.Invoke();
                break;
            }
            case "app:setStartup":
            {
                bool applied = ExtractBoolResult(response.Data, "enabled", fallback: false);
                HostSettingsSnapshot snapshot = await RunWithDbGateAsync(async () =>
                {
                    using JsonDocument doc = JsonDocument.Parse(applied ? "true" : "false");
                    await _settingsRepository.SetAsync("startupEnabled", doc.RootElement.Clone(), cancellationToken).ConfigureAwait(false);
                    return await LoadSettingsCoreAsync(cancellationToken).ConfigureAwait(false);
                }, cancellationToken).ConfigureAwait(false);

                PublishSettingsBootstrap(snapshot, originWindow);
                break;
            }
            case "app:importBackup":
            {
                if (IsCancelledResponse(response.Data))
                {
                    return;
                }

                (HostSettingsSnapshot snapshot, object fullBootstrap) = await RunWithDbGateAsync(async () =>
                {
                    HostSettingsSnapshot loaded = await LoadSettingsCoreAsync(cancellationToken).ConfigureAwait(false);
                    object bootstrap = await BuildBootstrapPayloadCoreAsync(cancellationToken).ConfigureAwait(false);
                    return (loaded, bootstrap);
                }, cancellationToken).ConfigureAwait(false);

                _onSettingsChanged(snapshot);
                _onScheduleDataChanged?.Invoke();

                _pushToIsland("app:bootstrap", fullBootstrap);
                _pushToSettings("app:bootstrap", fullBootstrap);
                break;
            }
            case "shelf:pickFiles" or "shelf:removeItem":
            {
                IReadOnlyList<FileShelfItem> items = await RunWithDbGateAsync(
                    () => _shelfClipboardRepository.ListShelfItemsAsync(cancellationToken),
                    cancellationToken).ConfigureAwait(false);
                _pushToIsland("shelf:updated", new { items });
                break;
            }
            case "clipboard:togglePin" or "clipboard:deleteItem" or "clipboard:clearUnpinned":
            {
                IReadOnlyList<ClipboardEntry> items = await RunWithDbGateAsync(
                    () => _shelfClipboardRepository.ListClipboardEntriesAsync(cancellationToken),
                    cancellationToken).ConfigureAwait(false);
                _pushToIsland("clipboard:updated", new { items });
                break;
            }
        }
    }

    private void PublishSettingsBootstrap(HostSettingsSnapshot snapshot, HostOriginWindow originWindow)
    {
        _onSettingsChanged(snapshot);

        var monitors = _getMonitors().Select(static m => m.ToBridgeDescriptor()).ToArray();
        var payload = new { settings = snapshot, monitors };

        _pushToIsland("app:bootstrap", payload);
        if (originWindow != HostOriginWindow.Settings)
        {
            _pushToSettings("app:bootstrap", payload);
        }
    }

    private async Task<T> RunWithDbGateAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken)
    {
        if (_dbGate is null)
        {
            return await operation().ConfigureAwait(false);
        }

        await _dbGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await operation().ConfigureAwait(false);
        }
        finally
        {
            _dbGate.Release();
        }
    }

    private async Task RunWithDbGateAsync(Func<Task> operation, CancellationToken cancellationToken)
    {
        if (_dbGate is null)
        {
            await operation().ConfigureAwait(false);
            return;
        }

        await _dbGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await operation().ConfigureAwait(false);
        }
        finally
        {
            _dbGate.Release();
        }
    }

    private static string? TryReadString(JsonElement obj, string property)
    {
        if (obj.ValueKind == JsonValueKind.Object &&
            obj.TryGetProperty(property, out JsonElement elem) &&
            elem.ValueKind == JsonValueKind.String)
        {
            return elem.GetString();
        }

        return null;
    }

    private static bool ExtractBoolResult(object? data, string propertyName, bool fallback)
    {
        if (data is null)
        {
            return fallback;
        }

        JsonElement serialized = JsonSerializer.SerializeToElement(data, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        });
        if (serialized.ValueKind == JsonValueKind.Object &&
            serialized.TryGetProperty(propertyName, out JsonElement prop))
        {
            if (prop.ValueKind == JsonValueKind.True)
            {
                return true;
            }

            if (prop.ValueKind == JsonValueKind.False)
            {
                return false;
            }
        }

        return fallback;
    }

    private static bool IsCancelledResponse(object? data) =>
        ExtractBoolResult(data, "cancelled", fallback: false);
}
