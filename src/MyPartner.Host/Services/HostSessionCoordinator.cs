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
/// and HostInternal file-drop registration onto the File Shelf.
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

    public HostSessionCoordinator(
        HostCommandDispatcher dispatcher,
        SettingsRepository settingsRepository,
        ShelfClipboardRepository shelfClipboardRepository,
        Action<string, object> pushToIsland,
        Action<string, object> pushToSettings,
        Func<IReadOnlyList<DisplayMonitorInfo>> getMonitors,
        Action<HostSettingsSnapshot> onSettingsChanged)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _settingsRepository = settingsRepository ?? throw new ArgumentNullException(nameof(settingsRepository));
        _shelfClipboardRepository = shelfClipboardRepository ?? throw new ArgumentNullException(nameof(shelfClipboardRepository));
        _pushToIsland = pushToIsland ?? throw new ArgumentNullException(nameof(pushToIsland));
        _pushToSettings = pushToSettings ?? throw new ArgumentNullException(nameof(pushToSettings));
        _getMonitors = getMonitors ?? throw new ArgumentNullException(nameof(getMonitors));
        _onSettingsChanged = onSettingsChanged ?? throw new ArgumentNullException(nameof(onSettingsChanged));
    }

    public async Task<HostSettingsSnapshot> LoadSettingsAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyDictionary<string, JsonElement> raw = await _settingsRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        return HostSettingsSnapshot.FromDictionary(raw);
    }

    public async Task<object> BuildBootstrapPayloadAsync(CancellationToken cancellationToken = default)
    {
        HostSettingsSnapshot settings = await LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<DisplayMonitorInfo> monitors = _getMonitors();
        IReadOnlyList<FileShelfItem> shelfItems = await _shelfClipboardRepository.ListShelfItemsAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<ClipboardEntry> clipboardEntries = await _shelfClipboardRepository.ListClipboardEntriesAsync(cancellationToken).ConfigureAwait(false);

        return new
        {
            settings,
            monitors = monitors.Select(static m => m.ToBridgeDescriptor()).ToArray(),
            activities = Array.Empty<object>(),
            shelfItems,
            clipboardEntries,
        };
    }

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
    public async Task<int> HandleDroppedFilesAsync(
        IEnumerable<string>? filePaths,
        CancellationToken cancellationToken = default)
    {
        if (filePaths is null)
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
            IReadOnlyList<FileShelfItem> items = await _shelfClipboardRepository.ListShelfItemsAsync(cancellationToken).ConfigureAwait(false);
            _pushToIsland("shelf:updated", new { items });
        }

        return addedCount;
    }

    public async Task TogglePrivacyModeFromHostAsync(bool? explicitEnabled = null, CancellationToken cancellationToken = default)
    {
        HostSettingsSnapshot current = await LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
        bool next = explicitEnabled ?? !current.PrivacyMode;
        await PersistSettingAndBroadcastCommandAsync(
            key: "privacyMode",
            value: next,
            commandName: "setPrivacyMode",
            enabled: next,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task ToggleDndFromHostAsync(bool? explicitEnabled = null, CancellationToken cancellationToken = default)
    {
        HostSettingsSnapshot current = await LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
        bool next = explicitEnabled ?? !current.DndMode;
        await PersistSettingAndBroadcastCommandAsync(
            key: "dndMode",
            value: next,
            commandName: "setDnd",
            enabled: next,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task PersistSettingAndBroadcastCommandAsync(
        string key,
        bool value,
        string commandName,
        bool enabled,
        CancellationToken cancellationToken)
    {
        using JsonDocument doc = JsonDocument.Parse(value ? "true" : "false");
        await _settingsRepository.SetAsync(key, doc.RootElement.Clone(), cancellationToken).ConfigureAwait(false);

        HostSettingsSnapshot updated = await LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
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
                    await BroadcastSettingsUpdateAsync(originWindow, cancellationToken).ConfigureAwait(false);
                }
                else if (entity == "settings" && action == "getAll" && originWindow == HostOriginWindow.Settings)
                {
                    object bootstrap = await BuildBootstrapPayloadAsync(cancellationToken).ConfigureAwait(false);
                    _pushToSettings("app:bootstrap", bootstrap);
                }
                else if (entity == "shelf" && action == "add")
                {
                    IReadOnlyList<FileShelfItem> items = await _shelfClipboardRepository.ListShelfItemsAsync(cancellationToken).ConfigureAwait(false);
                    _pushToIsland("shelf:updated", new { items });
                }

                break;
            }
            case "app:setStartup":
            {
                bool applied = ExtractBoolResult(response.Data, "enabled", fallback: false);
                using JsonDocument doc = JsonDocument.Parse(applied ? "true" : "false");
                await _settingsRepository.SetAsync("startupEnabled", doc.RootElement.Clone(), cancellationToken).ConfigureAwait(false);
                await BroadcastSettingsUpdateAsync(originWindow, cancellationToken).ConfigureAwait(false);
                break;
            }
            case "app:importBackup":
            {
                if (IsCancelledResponse(response.Data))
                {
                    return;
                }

                HostSettingsSnapshot snapshot = await LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
                _onSettingsChanged(snapshot);

                object fullBootstrap = await BuildBootstrapPayloadAsync(cancellationToken).ConfigureAwait(false);
                _pushToIsland("app:bootstrap", fullBootstrap);
                _pushToSettings("app:bootstrap", fullBootstrap);
                break;
            }
            case "shelf:pickFiles" or "shelf:removeItem":
            {
                IReadOnlyList<FileShelfItem> items = await _shelfClipboardRepository.ListShelfItemsAsync(cancellationToken).ConfigureAwait(false);
                _pushToIsland("shelf:updated", new { items });
                break;
            }
            case "clipboard:togglePin" or "clipboard:deleteItem" or "clipboard:clearUnpinned":
            {
                IReadOnlyList<ClipboardEntry> items = await _shelfClipboardRepository.ListClipboardEntriesAsync(cancellationToken).ConfigureAwait(false);
                _pushToIsland("clipboard:updated", new { items });
                break;
            }
        }
    }

    private async Task BroadcastSettingsUpdateAsync(HostOriginWindow originWindow, CancellationToken cancellationToken)
    {
        HostSettingsSnapshot snapshot = await LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
        _onSettingsChanged(snapshot);

        var monitors = _getMonitors().Select(static m => m.ToBridgeDescriptor()).ToArray();
        var payload = new { settings = snapshot, monitors };

        _pushToIsland("app:bootstrap", payload);
        if (originWindow != HostOriginWindow.Settings)
        {
            _pushToSettings("app:bootstrap", payload);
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
