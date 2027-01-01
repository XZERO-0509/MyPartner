using System.Collections.Concurrent;
using System.Diagnostics;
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
    AiStudio,
}

/// <summary>
/// Coordinates WebView IPC dispatch, live settings/data synchronization between Island and Settings windows,
/// serialized SQLite access, startup reconciliation, shutdown draining, and HostInternal file-drop registration onto the File Shelf.
/// </summary>
internal sealed class HostSessionCoordinator
{
    private readonly HostCommandDispatcher _dispatcher;
    private readonly SettingsRepository _settingsRepository;
    private readonly ShelfClipboardRepository _shelfClipboardRepository;
    private readonly ProductivityRepository? _productivityRepository;
    private readonly StartupTaskService? _startupTaskService;
    private readonly Action<string, object> _pushToIsland;
    private readonly Action<string, object> _pushToSettings;
    private readonly Action<string, object>? _pushToAiStudio;
    private readonly Func<IReadOnlyList<DisplayMonitorInfo>> _getMonitors;
    private readonly Action<HostSettingsSnapshot> _onSettingsChanged;
    private readonly SemaphoreSlim? _dbGate;
    private readonly Action<string, bool>? _onPomodoroLogged;
    private readonly Action? _onScheduleDataChanged;
    private readonly Func<IReadOnlyList<HostLiveActivityPayload>>? _getHostActivities;
    private readonly Func<SystemAudioBrightnessPayload?>? _getAudioBrightnessState;
    private readonly Func<CancellationToken, Task<object?>>? _getAiStatusSnapshotAsync;
    private readonly Func<CancellationToken, Task<object?>>? _listAiSessionsAsync;
    private readonly Func<object?>? _getWeatherSnapshot;
    private readonly CancellationToken _shutdownToken;
    private readonly ConcurrentDictionary<int, Task> _inFlightOperations = new();
    private int _nextOpId;
    private HostSettingsSnapshot _currentSettings = HostSettingsSnapshot.Default;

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
        Func<IReadOnlyList<HostLiveActivityPayload>>? getHostActivities = null,
        ProductivityRepository? productivityRepository = null,
        StartupTaskService? startupTaskService = null,
        Func<SystemAudioBrightnessPayload?>? getAudioBrightnessState = null,
        CancellationToken shutdownToken = default,
        Action<string, object>? pushToAiStudio = null,
        Func<CancellationToken, Task<object?>>? getAiStatusSnapshotAsync = null,
        Func<CancellationToken, Task<object?>>? listAiSessionsAsync = null,
        Func<object?>? getWeatherSnapshot = null)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _settingsRepository = settingsRepository ?? throw new ArgumentNullException(nameof(settingsRepository));
        _shelfClipboardRepository = shelfClipboardRepository ?? throw new ArgumentNullException(nameof(shelfClipboardRepository));
        _pushToIsland = pushToIsland ?? throw new ArgumentNullException(nameof(pushToIsland));
        _pushToSettings = pushToSettings ?? throw new ArgumentNullException(nameof(pushToSettings));
        _pushToAiStudio = pushToAiStudio;
        _getMonitors = getMonitors ?? throw new ArgumentNullException(nameof(getMonitors));
        _onSettingsChanged = onSettingsChanged ?? throw new ArgumentNullException(nameof(onSettingsChanged));
        _dbGate = dbGate;
        _onPomodoroLogged = onPomodoroLogged;
        _onScheduleDataChanged = onScheduleDataChanged;
        _getHostActivities = getHostActivities;
        _productivityRepository = productivityRepository;
        _startupTaskService = startupTaskService;
        _getAudioBrightnessState = getAudioBrightnessState;
        _getAiStatusSnapshotAsync = getAiStatusSnapshotAsync;
        _listAiSessionsAsync = listAiSessionsAsync;
        _getWeatherSnapshot = getWeatherSnapshot;
        _shutdownToken = shutdownToken;
    }

    public HostSettingsSnapshot CurrentSettings => Volatile.Read(ref _currentSettings);

    public Task<HostSettingsSnapshot> LoadSettingsAsync(CancellationToken cancellationToken = default) =>
        RunTrackedAsync(
            ct => RunWithDbGateAsync(() => LoadSettingsCoreAsync(ct), ct),
            cancellationToken);

    public Task<HostSettingsSnapshot> ReconcileAndLoadSettingsAsync(CancellationToken cancellationToken = default) =>
        RunTrackedAsync(async ct =>
        {
            StartupTaskStatus? startupStatus = await TryGetStartupStatusAsync(ct).ConfigureAwait(false);
            return await RunWithDbGateAsync(async () =>
            {
                HostSettingsSnapshot loaded = await LoadSettingsCoreAsync(ct).ConfigureAwait(false);
                return await ReconcileStartupSettingCoreAsync(startupStatus, loaded, ct).ConfigureAwait(false);
            }, ct).ConfigureAwait(false);
        }, cancellationToken);

    public Task<object> BuildBootstrapPayloadAsync(CancellationToken cancellationToken = default) =>
        RunTrackedAsync(async ct =>
        {
            StartupTaskStatus? startupStatus = await TryGetStartupStatusAsync(ct).ConfigureAwait(false);
            return await RunWithDbGateAsync(
                () => BuildBootstrapPayloadCoreAsync(startupStatus, ct),
                ct).ConfigureAwait(false);
        }, cancellationToken);

    public Task<object> BuildSettingsBootstrapPayloadAsync(CancellationToken cancellationToken = default) =>
        RunTrackedAsync(async ct =>
        {
            StartupTaskStatus? startupStatus = await TryGetStartupStatusAsync(ct).ConfigureAwait(false);
            return await RunWithDbGateAsync(
                () => BuildSettingsBootstrapPayloadCoreAsync(startupStatus, ct),
                ct).ConfigureAwait(false);
        }, cancellationToken);

    public Task<object> BuildAiStudioBootstrapPayloadAsync(
        string? initialView = null,
        string? initialSessionId = null,
        string? initialText = null,
        CancellationToken cancellationToken = default) =>
        RunTrackedAsync(async ct =>
        {
            HostSettingsSnapshot settings = await RunWithDbGateAsync(
                () => LoadSettingsCoreAsync(ct),
                ct).ConfigureAwait(false);
            object? aiStatus = _getAiStatusSnapshotAsync is not null
                ? await _getAiStatusSnapshotAsync(ct).ConfigureAwait(false)
                : null;
            object? sessions = _listAiSessionsAsync is not null
                ? await _listAiSessionsAsync(ct).ConfigureAwait(false)
                : Array.Empty<object>();

            object? weather = _getWeatherSnapshot?.Invoke();

            return (object)new
            {
                settings,
                aiStatus,
                sessions,
                weather,
                initialView,
                initialSessionId,
                initialText,
            };
        }, cancellationToken);

    internal static bool IsCommandAllowedForWindow(string commandType, HostOriginWindow originWindow) =>
        originWindow switch
        {
            HostOriginWindow.Island => commandType is
                "island:setHitRects" or
                "island:requestFocus" or
                "island:releaseFocus" or
                "media:control" or
                "media:openLyricsStage" or
                "audio:setVolume" or
                "audio:toggleMute" or
                "audio:listOutputs" or
                "audio:setDefaultOutput" or
                "audio:listAppSessions" or
                "audio:setAppSessionVolume" or
                "audio:setAppSessionMute" or
                "system:quickAction" or
                "display:setBrightness" or
                "shelf:startDragOut" or
                "shelf:openFile" or
                "shelf:revealFile" or
                "shelf:removeItem" or
                "shelf:pickFiles" or
                "shelf:startLanShare" or
                "shelf:stopLanShare" or
                "shelf:getLanShareStatus" or
                "clipboard:copyItem" or
                "clipboard:togglePin" or
                "clipboard:deleteItem" or
                "clipboard:clearUnpinned" or
                "data:crud" or
                "calendar:importIcs" or
                "calendar:scanDocument" or
                "alarm:snooze" or
                "alarm:dismiss" or
                "app:openSettingsWindow" or
                "app:openAiStudio" or
                "app:openExternalLink" or
                "app:getUpdateState" or
                "app:checkUpdate" or
                "app:installUpdate" or
                "app:deferUpdate" or
                "ai:sendPrompt" or
                "ai:translate" or
                "ai:promoteToStudio" or
                "ai:cancelRequest" or
                "ai:captureSnip" or
                "ai:getProviderStatus" or
                "weather:get" or
                "weather:searchCities" or
                "weather:setLocation" or
                "notebook:list" or
                "captions:getState" or
                "captions:start" or
                "captions:stop" or
                "captions:sendTest",
            HostOriginWindow.Settings => commandType is
                "data:crud" or
                "app:setStartup" or
                "app:exportBackup" or
                "app:importBackup" or
                "app:openAppLocation" or
                "app:runUpdate" or
                "app:getUpdateState" or
                "app:checkUpdate" or
                "app:installUpdate" or
                "app:deferUpdate" or
                "app:openAiStudio" or
                "calendar:importIcs" or
                "clipboard:clearUnpinned" or
                "shelf:removeItem" or
                "ai:getProviderStatus" or
                "ai:listOllamaModels" or
                "ai:listProviderModels" or
                "ai:saveProviderSecret" or
                "ai:deleteProviderSecret" or
                "ai:testProviderConnection" or
                "weather:get" or
                "weather:searchCities" or
                "weather:setLocation",
            HostOriginWindow.AiStudio => commandType is
                "data:crud" or
                "app:openExternalLink" or
                "app:openSettingsWindow" or
                "calendar:importIcs" or
                "calendar:scanDocument" or
                "ai:sendPrompt" or
                "ai:translate" or
                "ai:cancelRequest" or
                "ai:captureSnip" or
                "ai:listSessions" or
                "ai:getSession" or
                "ai:deleteSession" or
                "ai:renameSession" or
                "ai:exportDocument" or
                "ai:getProviderStatus" or
                "ai:listOllamaModels" or
                "ai:listProviderModels" or
                "studio:windowControl" or
                "weather:get" or
                "weather:searchCities" or
                "weather:setLocation" or
                "notebook:list" or
                "notebook:get" or
                "notebook:create" or
                "notebook:update" or
                "notebook:delete" or
                "notebook:pickFiles" or
                "notebook:addNote" or
                "notebook:updateNote" or
                "notebook:addLink" or
                "notebook:deleteSource" or
                "notebook:openSource" or
                "notebook:revealSource" or
                "notebook:pickCover" or
                "notebook:readPreview" or
                "captions:getState" or
                "captions:start" or
                "captions:stop" or
                "captions:updateConfig" or
                "captions:downloadModel" or
                "captions:deleteModel" or
                "captions:saveApiKey" or
                "captions:clearHistory" or
                "captions:sendTest",
            _ => false,
        };

    public Task<BridgeResponse> HandleWebMessageAsync(
        string rawJson,
        HostOriginWindow originWindow,
        CancellationToken cancellationToken = default) =>
        RunTrackedAsync(async ct =>
        {
            if (!BridgeEnvelope.TryParse(rawJson, out BridgeEnvelope? envelope, out string? error) || envelope is null)
            {
                return BridgeResponse.Failure(null, "bridge:error", "invalid_envelope", error ?? "Invalid bridge message.");
            }

            if (!IsCommandAllowedForWindow(envelope.Type, originWindow))
            {
                return BridgeResponse.Failure(
                    envelope.Id,
                    envelope.Type,
                    "unauthorized_window",
                    $"Command '{envelope.Type}' is not permitted from the {originWindow} window.");
            }

            BridgeResponse response = await _dispatcher.DispatchAsync(envelope, CommandSource.WebViewUi, ct).ConfigureAwait(false);
            if (!response.Ok)
            {
                return response;
            }

            await HandlePostDispatchSyncAsync(envelope, response, originWindow, ct).ConfigureAwait(false);
            return response;
        }, cancellationToken);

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

        return RunTrackedAsync(ct => HandleDroppedFilesCoreAsync(filePaths, ct), cancellationToken);
    }

    public Task TogglePrivacyModeFromHostAsync(bool? explicitEnabled = null, CancellationToken cancellationToken = default) =>
        RunTrackedAsync(
            ct => RunWithDbGateAsync(async () =>
            {
                HostSettingsSnapshot current = await LoadSettingsCoreAsync(ct).ConfigureAwait(false);
                bool next = explicitEnabled ?? !current.PrivacyMode;
                await PersistSettingAndBroadcastCommandCoreAsync(
                    key: "privacyMode",
                    value: next,
                    commandName: "setPrivacyMode",
                    enabled: next,
                    ct).ConfigureAwait(false);
            }, ct),
            cancellationToken);

    public Task ToggleDndFromHostAsync(bool? explicitEnabled = null, CancellationToken cancellationToken = default) =>
        RunTrackedAsync(
            ct => RunWithDbGateAsync(async () =>
            {
                HostSettingsSnapshot current = await LoadSettingsCoreAsync(ct).ConfigureAwait(false);
                bool next = explicitEnabled ?? !current.DndMode;
                await PersistSettingAndBroadcastCommandCoreAsync(
                    key: "dndMode",
                    value: next,
                    commandName: "setDnd",
                    enabled: next,
                    ct).ConfigureAwait(false);
            }, ct),
            cancellationToken);

    /// <summary>
    /// Waits up to <paramref name="timeout"/> for any in-flight coordinator operations to drain during shutdown.
    /// </summary>
    public bool Drain(TimeSpan timeout)
    {
        if (_inFlightOperations.IsEmpty)
        {
            return true;
        }

        var sw = Stopwatch.StartNew();
        while (!_inFlightOperations.IsEmpty)
        {
            Task[] pending = [.. _inFlightOperations.Values];
            if (pending.Length == 0)
            {
                return true;
            }

            TimeSpan remaining = timeout - sw.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                return false;
            }

            try
            {
                if (!Task.WhenAll(pending).Wait(remaining))
                {
                    return false;
                }
            }
            catch (Exception ex) when (ex is AggregateException or OperationCanceledException or ObjectDisposedException)
            {
                // Operation ended via cancellation or disposal.
            }
        }

        return true;
    }

    private async Task<HostSettingsSnapshot> LoadSettingsCoreAsync(CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, JsonElement> raw = await _settingsRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        HostSettingsSnapshot loaded = HostSettingsSnapshot.FromDictionary(raw);
        Volatile.Write(ref _currentSettings, loaded);
        return loaded;
    }

    private async Task<StartupTaskStatus?> TryGetStartupStatusAsync(CancellationToken cancellationToken)
    {
        if (_startupTaskService is null)
        {
            return null;
        }

        try
        {
            return await _startupTaskService.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"StartupTaskService probe failed gracefully: {ex.Message}");
            return null;
        }
    }

    private async Task<HostSettingsSnapshot> ReconcileStartupSettingCoreAsync(
        StartupTaskStatus? startupStatus,
        HostSettingsSnapshot settings,
        CancellationToken cancellationToken)
    {
        if (startupStatus is not { IsPackaged: true })
        {
            return settings;
        }

        if (settings.StartupEnabled == startupStatus.IsEnabled)
        {
            return settings;
        }

        using JsonDocument doc = JsonDocument.Parse(startupStatus.IsEnabled ? "true" : "false");
        await _settingsRepository.SetAsync("startupEnabled", doc.RootElement.Clone(), cancellationToken).ConfigureAwait(false);
        HostSettingsSnapshot reconciled = settings with { StartupEnabled = startupStatus.IsEnabled };
        Volatile.Write(ref _currentSettings, reconciled);
        return reconciled;
    }

    private async Task<object> BuildSettingsBootstrapPayloadCoreAsync(
        StartupTaskStatus? startupStatus,
        CancellationToken cancellationToken)
    {
        HostSettingsSnapshot settings = await LoadSettingsCoreAsync(cancellationToken).ConfigureAwait(false);
        HostSettingsSnapshot reconciled = await ReconcileStartupSettingCoreAsync(startupStatus, settings, cancellationToken).ConfigureAwait(false);
        if (!ReferenceEquals(reconciled, settings) && reconciled.StartupEnabled != settings.StartupEnabled)
        {
            _onSettingsChanged(reconciled);
        }

        settings = reconciled;
        IReadOnlyList<DisplayMonitorInfo> monitors = _getMonitors();
        return new
        {
            settings,
            monitors = monitors.Select(static m => m.ToBridgeDescriptor()).ToArray(),
        };
    }

    private async Task<object> BuildBootstrapPayloadCoreAsync(
        StartupTaskStatus? startupStatus,
        CancellationToken cancellationToken)
    {
        HostSettingsSnapshot settings = await LoadSettingsCoreAsync(cancellationToken).ConfigureAwait(false);
        HostSettingsSnapshot reconciled = await ReconcileStartupSettingCoreAsync(startupStatus, settings, cancellationToken).ConfigureAwait(false);
        if (!ReferenceEquals(reconciled, settings) && reconciled.StartupEnabled != settings.StartupEnabled)
        {
            _onSettingsChanged(reconciled);
        }

        settings = reconciled;
        IReadOnlyList<DisplayMonitorInfo> monitors = _getMonitors();
        IReadOnlyList<FileShelfItem> shelfItems = await _shelfClipboardRepository.ListShelfItemsAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<ClipboardEntry> clipboardEntries = await _shelfClipboardRepository.ListClipboardEntriesAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<TimerAlarmItem> timersAlarms = _productivityRepository is not null
            ? await _productivityRepository.ListTimersAlarmsAsync(cancellationToken).ConfigureAwait(false)
            : [];
        object activities = _getHostActivities?.Invoke() is { Count: > 0 } hostActs
            ? hostActs
            : Array.Empty<object>();
        SystemAudioBrightnessPayload? audioBrightness = _getAudioBrightnessState?.Invoke();
        object? weather = _getWeatherSnapshot?.Invoke();

        return new
        {
            settings,
            monitors = monitors.Select(static m => m.ToBridgeDescriptor()).ToArray(),
            activities,
            shelfItems,
            clipboardEntries,
            timersAlarms,
            audioBrightness,
            weather,
        };
    }

    private async Task<int> HandleDroppedFilesCoreAsync(
        IEnumerable<string> filePaths,
        CancellationToken cancellationToken)
    {
        HostSettingsSnapshot current = await RunWithDbGateAsync(
            () => LoadSettingsCoreAsync(cancellationToken),
            cancellationToken).ConfigureAwait(false);
        if (!current.ModuleShelfClipboardEnabled)
        {
            return 0;
        }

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
        _pushToAiStudio?.Invoke("island:command", cmdPayload);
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
                    HostSettingsSnapshot snapshot = await RunWithDbGateAsync(
                        () => LoadSettingsCoreAsync(cancellationToken),
                        cancellationToken).ConfigureAwait(false);
                    PublishSettingsBootstrap(snapshot, originWindow);
                }
                else if (entity == "settings" && action == "getAll" && originWindow == HostOriginWindow.Settings)
                {
                    StartupTaskStatus? startupStatus = await TryGetStartupStatusAsync(cancellationToken).ConfigureAwait(false);
                    object bootstrap = await RunWithDbGateAsync(
                        () => BuildSettingsBootstrapPayloadCoreAsync(startupStatus, cancellationToken),
                        cancellationToken).ConfigureAwait(false);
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
                    if (entity is "timerAlarm" or "timersAlarms" && _productivityRepository is not null)
                    {
                        IReadOnlyList<TimerAlarmItem> items = await RunWithDbGateAsync(
                            () => _productivityRepository.ListTimersAlarmsAsync(cancellationToken),
                            cancellationToken).ConfigureAwait(false);
                        _pushToIsland("app:bootstrap", new { timersAlarms = items });
                    }
                }

                else if (entity is "scratchpad" or "notes" && originWindow == HostOriginWindow.AiStudio)
                {
                    _pushToIsland("data:updated", new { entity = "notes" });
                }
                else if (entity == "checklist" && originWindow == HostOriginWindow.AiStudio)
                {
                    _pushToIsland("data:updated", new { entity = "checklist" });
                }

                break;
            }
            case "alarm:snooze" or "alarm:dismiss":
            {
                if (_productivityRepository is not null)
                {
                    IReadOnlyList<TimerAlarmItem> items = await RunWithDbGateAsync(
                        () => _productivityRepository.ListTimersAlarmsAsync(cancellationToken),
                        cancellationToken).ConfigureAwait(false);
                    _pushToIsland("app:bootstrap", new { timersAlarms = items });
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

                StartupTaskStatus? startupStatus = await TryGetStartupStatusAsync(cancellationToken).ConfigureAwait(false);
                (HostSettingsSnapshot snapshot, object fullBootstrap) = await RunWithDbGateAsync(async () =>
                {
                    HostSettingsSnapshot loaded = await LoadSettingsCoreAsync(cancellationToken).ConfigureAwait(false);
                    loaded = await ReconcileStartupSettingCoreAsync(startupStatus, loaded, cancellationToken).ConfigureAwait(false);
                    object bootstrap = await BuildBootstrapPayloadCoreAsync(startupStatus, cancellationToken).ConfigureAwait(false);
                    return (loaded, bootstrap);
                }, cancellationToken).ConfigureAwait(false);

                _onSettingsChanged(snapshot);
                _onScheduleDataChanged?.Invoke();

                object settingsBootstrap = new
                {
                    settings = snapshot,
                    monitors = _getMonitors().Select(static m => m.ToBridgeDescriptor()).ToArray(),
                };
                _pushToIsland("app:bootstrap", fullBootstrap);
                _pushToSettings("app:bootstrap", settingsBootstrap);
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
            case "weather:setLocation":
            {
                HostSettingsSnapshot snapshot = await RunWithDbGateAsync(
                    () => LoadSettingsCoreAsync(cancellationToken),
                    cancellationToken).ConfigureAwait(false);
                PublishSettingsBootstrap(snapshot, skipWindow: null);
                break;
            }
        }
    }

    private void PublishSettingsBootstrap(HostSettingsSnapshot snapshot, HostOriginWindow? skipWindow)
    {
        Volatile.Write(ref _currentSettings, snapshot);
        _onSettingsChanged(snapshot);

        var monitors = _getMonitors().Select(static m => m.ToBridgeDescriptor()).ToArray();
        var payload = new { settings = snapshot, monitors };

        _pushToIsland("app:bootstrap", payload);
        if (skipWindow != HostOriginWindow.Settings)
        {
            _pushToSettings("app:bootstrap", payload);
        }

        if (skipWindow != HostOriginWindow.AiStudio)
        {
            _pushToAiStudio?.Invoke("app:bootstrap", payload);
        }
    }

    private async Task<T> RunTrackedAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        int opId = Interlocked.Increment(ref _nextOpId);
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _inFlightOperations[opId] = tcs.Task;
        CancellationTokenSource? linkedCts = null;

        try
        {
            CancellationToken effectiveToken = _shutdownToken;
            if (cancellationToken.CanBeCanceled)
            {
                linkedCts = _shutdownToken.CanBeCanceled
                    ? CancellationTokenSource.CreateLinkedTokenSource(_shutdownToken, cancellationToken)
                    : null;
                effectiveToken = linkedCts?.Token ?? cancellationToken;
            }

            effectiveToken.ThrowIfCancellationRequested();
            return await operation(effectiveToken).ConfigureAwait(false);
        }
        finally
        {
            _ = _inFlightOperations.TryRemove(opId, out _);
            tcs.TrySetResult();
            linkedCts?.Dispose();
        }
    }

    private Task RunTrackedAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken) =>
        RunTrackedAsync(
            async ct =>
            {
                await operation(ct).ConfigureAwait(false);
                return true;
            },
            cancellationToken);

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
                    // Gate disposed concurrently during shutdown.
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
                    // Gate disposed concurrently during shutdown.
                }
            }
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
