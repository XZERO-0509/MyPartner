using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using MyPartner.Core.Calendar;
using MyPartner.Core.Island;
using MyPartner.Core.Repositories;
using MyPartner.Core.Security;

namespace MyPartner.Core.Bridge;

/// <summary>
/// Central validated command dispatcher shared by the WebView2 UI bridge and Phase 2 J.A.R.V.I.S. tools.
/// </summary>
public sealed class HostCommandDispatcher
{
    private const int MaxHitRects = 256;

    private readonly SettingsRepository _settingsRepository;
    private readonly ProductivityRepository _productivityRepository;
    private readonly CalendarRepository _calendarRepository;
    private readonly ShelfClipboardRepository _shelfClipboardRepository;
    private readonly BackupService _backupService;
    private readonly string? _clipboardImagesDir;

    private IMediaControlService? _mediaControlService;
    private IAudioControlService? _audioControlService;
    private IDisplayBrightnessService? _displayBrightnessService;
    private IFileShelfActions? _fileShelfActions;
    private ISystemWindowActions? _systemWindowActions;

    public HostCommandDispatcher(
        SettingsRepository settingsRepository,
        ProductivityRepository productivityRepository,
        CalendarRepository calendarRepository,
        ShelfClipboardRepository shelfClipboardRepository,
        BackupService backupService,
        IMediaControlService? mediaControlService = null,
        IAudioControlService? audioControlService = null,
        IDisplayBrightnessService? displayBrightnessService = null,
        IFileShelfActions? fileShelfActions = null,
        ISystemWindowActions? systemWindowActions = null,
        string? clipboardImagesDir = null)
    {
        _settingsRepository = settingsRepository ?? throw new ArgumentNullException(nameof(settingsRepository));
        _productivityRepository = productivityRepository ?? throw new ArgumentNullException(nameof(productivityRepository));
        _calendarRepository = calendarRepository ?? throw new ArgumentNullException(nameof(calendarRepository));
        _shelfClipboardRepository = shelfClipboardRepository ?? throw new ArgumentNullException(nameof(shelfClipboardRepository));
        _backupService = backupService ?? throw new ArgumentNullException(nameof(backupService));
        _mediaControlService = mediaControlService;
        _audioControlService = audioControlService;
        _displayBrightnessService = displayBrightnessService;
        _fileShelfActions = fileShelfActions;
        _systemWindowActions = systemWindowActions;
        _clipboardImagesDir = string.IsNullOrWhiteSpace(clipboardImagesDir) ? null : Path.GetFullPath(clipboardImagesDir);
    }

    public void BindMediaControlService(IMediaControlService service) =>
        _mediaControlService = service ?? throw new ArgumentNullException(nameof(service));

    public void BindAudioControlService(IAudioControlService service) =>
        _audioControlService = service ?? throw new ArgumentNullException(nameof(service));

    public void BindDisplayBrightnessService(IDisplayBrightnessService service) =>
        _displayBrightnessService = service ?? throw new ArgumentNullException(nameof(service));

    public void BindFileShelfActions(IFileShelfActions actions) =>
        _fileShelfActions = actions ?? throw new ArgumentNullException(nameof(actions));

    public void BindSystemWindowActions(ISystemWindowActions actions) =>
        _systemWindowActions = actions ?? throw new ArgumentNullException(nameof(actions));

    /// <summary>
    /// Validates and routes <paramref name="envelope"/> against <see cref="BridgeSecurityGuard"/>
    /// and the registered repositories and native service interfaces.
    /// </summary>
    public async Task<BridgeResponse> DispatchAsync(
        BridgeEnvelope envelope,
        CommandSource source,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (!Enum.IsDefined(source))
        {
            throw new ArgumentOutOfRangeException(nameof(source), "Unsupported command source.");
        }

        if (!BridgeSecurityGuard.IsAllowedCommand(envelope.Type))
        {
            return BridgeResponse.Failure(
                envelope.Id,
                envelope.Type,
                "forbidden_command",
                $"Command '{envelope.Type}' is not in the host allowlist.");
        }

        if (envelope.Payload.ValueKind != JsonValueKind.Object)
        {
            return BridgeResponse.Failure(
                envelope.Id,
                envelope.Type,
                "invalid_payload",
                "Command payload must be a JSON object.");
        }

        try
        {
            return envelope.Type switch
            {
                "island:setHitRects" => await HandleSetHitRectsAsync(envelope, cancellationToken).ConfigureAwait(false),
                "island:requestFocus" => await HandleSystemWindowUnitAsync(envelope, a => a.RequestFocusAsync(cancellationToken)).ConfigureAwait(false),
                "island:releaseFocus" => await HandleSystemWindowUnitAsync(envelope, a => a.ReleaseFocusAsync(cancellationToken)).ConfigureAwait(false),
                "media:control" => await HandleMediaControlAsync(envelope, cancellationToken).ConfigureAwait(false),
                "audio:setVolume" => await HandleSetVolumeAsync(envelope, cancellationToken).ConfigureAwait(false),
                "audio:toggleMute" => await HandleToggleMuteAsync(envelope, cancellationToken).ConfigureAwait(false),
                "display:setBrightness" => await HandleSetBrightnessAsync(envelope, cancellationToken).ConfigureAwait(false),
                "shelf:startDragOut" or "shelf:openFile" or "shelf:revealFile" or "shelf:removeItem" or "shelf:pickFiles"
                    => await HandleShelfCommandAsync(envelope, cancellationToken).ConfigureAwait(false),
                "clipboard:copyItem" or "clipboard:togglePin" or "clipboard:deleteItem" or "clipboard:clearUnpinned"
                    => await HandleClipboardCommandAsync(envelope, cancellationToken).ConfigureAwait(false),
                "data:crud" => await HandleDataCrudAsync(envelope, cancellationToken).ConfigureAwait(false),
                "calendar:importIcs" => await HandleImportIcsAsync(envelope, cancellationToken).ConfigureAwait(false),
                "app:openSettingsWindow" or "app:setStartup" or "app:exportBackup" or "app:importBackup" or "app:openExternalLink"
                    => await HandleAppCommandAsync(envelope, cancellationToken).ConfigureAwait(false),
                _ => BridgeResponse.Failure(envelope.Id, envelope.Type, "forbidden_command", "Unsupported command."),
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException or JsonException or IOException)
        {
            return BridgeResponse.Failure(envelope.Id, envelope.Type, "invalid_payload", ex.Message);
        }
    }

    private async Task<BridgeResponse> HandleSetHitRectsAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        if (_systemWindowActions is null)
        {
            return ServiceUnavailable(envelope, nameof(ISystemWindowActions));
        }

        if (!envelope.Payload.TryGetProperty("rects", out JsonElement rectsElem) ||
            rectsElem.ValueKind != JsonValueKind.Array)
        {
            return InvalidPayload(envelope, "Expected 'rects' array in payload.");
        }

        if (rectsElem.GetArrayLength() > MaxHitRects)
        {
            return InvalidPayload(envelope, $"Hit-test rectangle count cannot exceed {MaxHitRects}.");
        }

        List<HitRectDip> rects = new(rectsElem.GetArrayLength());
        foreach (JsonElement item in rectsElem.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object ||
                !TryGetDouble(item, "x", out double x) ||
                !TryGetDouble(item, "y", out double y) ||
                !TryGetDouble(item, "width", out double width) ||
                !TryGetDouble(item, "height", out double height))
            {
                return InvalidPayload(envelope, "Each hit rect must specify finite numeric x, y, width, and height.");
            }

            if (width < 0 || height < 0)
            {
                return InvalidPayload(envelope, "Hit rect dimensions cannot be negative.");
            }

            double cornerRadius = 0;
            if (TryGetDouble(item, "cornerRadius", out double cr) || TryGetDouble(item, "radius", out cr))
            {
                if (cr < 0)
                {
                    return InvalidPayload(envelope, "Hit rect corner radius cannot be negative.");
                }

                cornerRadius = cr;
            }

            rects.Add(new HitRectDip(x, y, width, height, cornerRadius));
        }

        await _systemWindowActions.SetHitRectsAsync(rects, cancellationToken).ConfigureAwait(false);
        return BridgeResponse.Success(envelope.Id, envelope.Type, new { count = rects.Count });
    }

    private async Task<BridgeResponse> HandleSystemWindowUnitAsync(
        BridgeEnvelope envelope,
        Func<ISystemWindowActions, Task> action)
    {
        if (_systemWindowActions is null)
        {
            return ServiceUnavailable(envelope, nameof(ISystemWindowActions));
        }

        await action(_systemWindowActions).ConfigureAwait(false);
        return BridgeResponse.Success(envelope.Id, envelope.Type);
    }

    private async Task<BridgeResponse> HandleMediaControlAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        if (_mediaControlService is null)
        {
            return ServiceUnavailable(envelope, nameof(IMediaControlService));
        }

        if (!TryGetRequiredString(envelope.Payload, "action", out string action))
        {
            return InvalidPayload(envelope, "Missing required string 'action'.");
        }

        switch (action)
        {
            case "playPause":
                await _mediaControlService.PlayPauseAsync(cancellationToken).ConfigureAwait(false);
                break;
            case "next":
                await _mediaControlService.NextAsync(cancellationToken).ConfigureAwait(false);
                break;
            case "previous":
                await _mediaControlService.PreviousAsync(cancellationToken).ConfigureAwait(false);
                break;
            case "seek":
                if (!TryGetDouble(envelope.Payload, "positionSec", out double pos) &&
                    !TryGetDouble(envelope.Payload, "positionSeconds", out pos))
                {
                    return InvalidPayload(envelope, "Seek action requires numeric 'positionSec'.");
                }

                if (pos < 0)
                {
                    return InvalidPayload(envelope, "Seek position cannot be negative.");
                }

                await _mediaControlService.SeekAsync(pos, cancellationToken).ConfigureAwait(false);
                break;
            default:
                return InvalidPayload(envelope, $"Unsupported media action '{action}'.");
        }

        return BridgeResponse.Success(envelope.Id, envelope.Type);
    }

    private async Task<BridgeResponse> HandleSetVolumeAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        if (_audioControlService is null)
        {
            return ServiceUnavailable(envelope, nameof(IAudioControlService));
        }

        if (!TryGetDouble(envelope.Payload, "volume", out double volume) || volume < 0.0 || volume > 1.0)
        {
            return InvalidPayload(envelope, "Volume must be a finite number in [0.0, 1.0].");
        }

        await _audioControlService.SetVolumeAsync(volume, cancellationToken).ConfigureAwait(false);
        return BridgeResponse.Success(envelope.Id, envelope.Type, new { volume });
    }

    private async Task<BridgeResponse> HandleToggleMuteAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        if (_audioControlService is null)
        {
            return ServiceUnavailable(envelope, nameof(IAudioControlService));
        }

        await _audioControlService.ToggleMuteAsync(cancellationToken).ConfigureAwait(false);
        return BridgeResponse.Success(envelope.Id, envelope.Type);
    }

    private async Task<BridgeResponse> HandleSetBrightnessAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        if (_displayBrightnessService is null)
        {
            return ServiceUnavailable(envelope, nameof(IDisplayBrightnessService));
        }

        if ((!TryGetDouble(envelope.Payload, "brightness", out double brightness) &&
             !TryGetDouble(envelope.Payload, "level", out brightness)) ||
            brightness < 0.0 || brightness > 1.0)
        {
            return InvalidPayload(envelope, "Brightness must be a finite number in [0.0, 1.0].");
        }

        await _displayBrightnessService.SetBrightnessAsync(brightness, cancellationToken).ConfigureAwait(false);
        return BridgeResponse.Success(envelope.Id, envelope.Type, new { brightness });
    }

    private async Task<BridgeResponse> HandleShelfCommandAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        if (envelope.Type == "shelf:removeItem")
        {
            if (!TryGetPositiveInt64(envelope.Payload, "itemId", out long removeId))
            {
                return InvalidPayload(envelope, "Missing valid positive 'itemId'.");
            }

            bool removed = await _shelfClipboardRepository.RemoveShelfItemAsync(removeId, cancellationToken).ConfigureAwait(false);
            return BridgeResponse.Success(envelope.Id, envelope.Type, new { removed });
        }

        if (_fileShelfActions is null)
        {
            return ServiceUnavailable(envelope, nameof(IFileShelfActions));
        }

        if (envelope.Type == "shelf:pickFiles")
        {
            IReadOnlyList<string> pickedPaths = await _fileShelfActions.PickFilesAsync(cancellationToken).ConfigureAwait(false);
            List<FileShelfItem> added = [];
            List<string> skipped = [];

            foreach (string rawPath in pickedPaths)
            {
                PathValidationResult check = FilePathValidator.ValidateLocalPath(rawPath);
                if (!check.IsValid)
                {
                    skipped.Add(check.RejectionReason ?? "Invalid local file path.");
                    continue;
                }

                added.Add(await _shelfClipboardRepository.AddShelfItemAsync(check.CanonicalPath, cancellationToken).ConfigureAwait(false));
            }

            return BridgeResponse.Success(envelope.Id, envelope.Type, new { items = added, skipped });
        }

        if (!TryGetPositiveInt64(envelope.Payload, "itemId", out long itemId))
        {
            return InvalidPayload(envelope, "Missing valid positive 'itemId'.");
        }

        FileShelfItem? item = await _shelfClipboardRepository.GetShelfItemByIdAsync(itemId, cancellationToken).ConfigureAwait(false);
        if (item is null)
        {
            return BridgeResponse.Failure(envelope.Id, envelope.Type, "not_found", $"Shelf item {itemId} was not found.");
        }

        PathValidationResult validation = FilePathValidator.ValidateLocalPath(item.FilePath);
        if (!validation.IsValid)
        {
            return BridgeResponse.Failure(envelope.Id, envelope.Type, "forbidden_path", validation.RejectionReason ?? "Invalid stored file path.");
        }

        FileShelfItem canonicalItem = item with { FilePath = validation.CanonicalPath };

        switch (envelope.Type)
        {
            case "shelf:startDragOut":
                await _fileShelfActions.StartDragOutAsync(canonicalItem, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type);
            case "shelf:openFile":
                FileOpenAction openAction = FilePathValidator.DetermineOpenAction(canonicalItem.FilePath);
                FileOpenAction executedAction = await _fileShelfActions.OpenFileAsync(canonicalItem, openAction, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, new { action = executedAction.ToString() });
            case "shelf:revealFile":
                await _fileShelfActions.RevealFileAsync(canonicalItem, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type);
            default:
                return InvalidPayload(envelope, "Unsupported shelf command.");
        }
    }

    private async Task<BridgeResponse> HandleClipboardCommandAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        switch (envelope.Type)
        {
            case "clipboard:clearUnpinned":
            {
                int deleted = await _shelfClipboardRepository.ClearUnpinnedClipboardAsync(_clipboardImagesDir, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, new { deleted });
            }
            case "clipboard:togglePin":
            {
                if (!TryGetPositiveInt64(envelope.Payload, "itemId", out long itemId))
                {
                    return InvalidPayload(envelope, "Missing valid positive 'itemId'.");
                }

                ClipboardEntry? updated = await _shelfClipboardRepository.ToggleClipboardPinAsync(itemId, cancellationToken).ConfigureAwait(false);
                return updated is null
                    ? BridgeResponse.Failure(envelope.Id, envelope.Type, "not_found", $"Clipboard entry {itemId} was not found.")
                    : BridgeResponse.Success(envelope.Id, envelope.Type, updated);
            }
            case "clipboard:deleteItem":
            {
                if (!TryGetPositiveInt64(envelope.Payload, "itemId", out long itemId))
                {
                    return InvalidPayload(envelope, "Missing valid positive 'itemId'.");
                }

                bool deleted = await _shelfClipboardRepository.DeleteClipboardEntryAsync(itemId, _clipboardImagesDir, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, new { deleted });
            }
            case "clipboard:copyItem":
            {
                if (_systemWindowActions is null)
                {
                    return ServiceUnavailable(envelope, nameof(ISystemWindowActions));
                }

                if (!TryGetPositiveInt64(envelope.Payload, "itemId", out long itemId))
                {
                    return InvalidPayload(envelope, "Missing valid positive 'itemId'.");
                }

                ClipboardEntry? entry = await _shelfClipboardRepository.GetClipboardEntryAsync(itemId, cancellationToken).ConfigureAwait(false);
                if (entry is null)
                {
                    return BridgeResponse.Failure(envelope.Id, envelope.Type, "not_found", $"Clipboard entry {itemId} was not found.");
                }

                byte[]? imageBytes = null;
                if (entry.ContentType == "image" && !string.IsNullOrWhiteSpace(_clipboardImagesDir))
                {
                    imageBytes = await _shelfClipboardRepository.ReadClipboardImageBytesAsync(itemId, _clipboardImagesDir, cancellationToken).ConfigureAwait(false);
                }

                await _systemWindowActions.CopyClipboardItemAsync(entry, imageBytes, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type);
            }
            default:
                return InvalidPayload(envelope, "Unsupported clipboard command.");
        }
    }

    private async Task<BridgeResponse> HandleDataCrudAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        if (!TryGetRequiredString(envelope.Payload, "entity", out string entity) ||
            !TryGetRequiredString(envelope.Payload, "action", out string action))
        {
            return InvalidPayload(envelope, "data:crud requires string 'entity' and 'action'.");
        }

        return entity switch
        {
            "settings" => await HandleSettingsCrudAsync(envelope, action, cancellationToken).ConfigureAwait(false),
            "checklist" => await HandleChecklistCrudAsync(envelope, action, cancellationToken).ConfigureAwait(false),
            "pomodoro" => await HandlePomodoroCrudAsync(envelope, action, cancellationToken).ConfigureAwait(false),
            "timerAlarm" or "timersAlarms" => await HandleTimerAlarmCrudAsync(envelope, action, cancellationToken).ConfigureAwait(false),
            "scratchpad" => await HandleScratchpadCrudAsync(envelope, action, cancellationToken).ConfigureAwait(false),
            "calendar" => await HandleCalendarCrudAsync(envelope, action, cancellationToken).ConfigureAwait(false),
            "shelf" => await HandleShelfCrudAsync(envelope, action, cancellationToken).ConfigureAwait(false),
            "clipboard" => await HandleClipboardCrudAsync(envelope, action, cancellationToken).ConfigureAwait(false),
            _ => InvalidPayload(envelope, $"Unsupported CRUD entity '{entity}'."),
        };
    }

    private async Task<BridgeResponse> HandleSettingsCrudAsync(BridgeEnvelope envelope, string action, CancellationToken cancellationToken)
    {
        switch (action)
        {
            case "getAll":
                return BridgeResponse.Success(envelope.Id, envelope.Type, await _settingsRepository.GetAllAsync(cancellationToken).ConfigureAwait(false));
            case "get":
                if (!TryGetRequiredString(envelope.Payload, "key", out string getKey))
                {
                    return InvalidPayload(envelope, "Missing setting 'key'.");
                }

                return BridgeResponse.Success(envelope.Id, envelope.Type, await _settingsRepository.GetAsync(getKey, cancellationToken).ConfigureAwait(false));
            case "set":
                if (!TryGetRequiredString(envelope.Payload, "key", out string setKey) ||
                    !envelope.Payload.TryGetProperty("value", out JsonElement val))
                {
                    return InvalidPayload(envelope, "Settings 'set' requires 'key' and 'value'.");
                }

                await _settingsRepository.SetAsync(setKey, val, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type);
            case "delete":
                if (!TryGetRequiredString(envelope.Payload, "key", out string delKey))
                {
                    return InvalidPayload(envelope, "Missing setting 'key'.");
                }

                bool deleted = await _settingsRepository.DeleteAsync(delKey, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, new { deleted });
            default:
                return InvalidPayload(envelope, $"Unsupported settings action '{action}'.");
        }
    }

    private async Task<BridgeResponse> HandleChecklistCrudAsync(BridgeEnvelope envelope, string action, CancellationToken cancellationToken)
    {
        switch (action)
        {
            case "list":
                return BridgeResponse.Success(envelope.Id, envelope.Type, await _productivityRepository.ListChecklistItemsAsync(cancellationToken).ConfigureAwait(false));
            case "create" or "add":
            {
                if (!TryGetRequiredString(envelope.Payload, "text", out string text))
                {
                    return InvalidPayload(envelope, "Checklist item requires non-empty 'text'.");
                }

                int? sortOrder = TryGetInt32(envelope.Payload, "sortOrder", out int order) ? order : null;
                ChecklistItem created = await _productivityRepository.AddChecklistItemAsync(text, sortOrder, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, created);
            }
            case "update":
            {
                if (!TryGetPositiveInt64(envelope.Payload, "id", out long id) ||
                    !TryGetRequiredString(envelope.Payload, "text", out string text) ||
                    !TryGetBool(envelope.Payload, "completed", out bool completed) ||
                    !TryGetInt32(envelope.Payload, "sortOrder", out int sortOrder))
                {
                    return InvalidPayload(envelope, "Checklist update requires 'id', 'text', 'completed', and 'sortOrder'.");
                }

                ChecklistItem? updated = await _productivityRepository.UpdateChecklistItemAsync(id, text, completed, sortOrder, cancellationToken).ConfigureAwait(false);
                return updated is null
                    ? BridgeResponse.Failure(envelope.Id, envelope.Type, "not_found", $"Checklist item {id} was not found.")
                    : BridgeResponse.Success(envelope.Id, envelope.Type, updated);
            }
            case "delete":
            {
                if (!TryGetPositiveInt64(envelope.Payload, "id", out long id))
                {
                    return InvalidPayload(envelope, "Checklist delete requires valid positive 'id'.");
                }

                bool deleted = await _productivityRepository.DeleteChecklistItemAsync(id, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, new { deleted });
            }
            case "setFocus":
            {
                if (!TryGetPositiveInt64(envelope.Payload, "id", out long id))
                {
                    return InvalidPayload(envelope, "Checklist setFocus requires valid positive 'id'.");
                }

                ChecklistItem? focused = await _productivityRepository.SetFocusTaskAsync(id, cancellationToken).ConfigureAwait(false);
                return focused is null
                    ? BridgeResponse.Failure(envelope.Id, envelope.Type, "not_found", $"Checklist item {id} was not found.")
                    : BridgeResponse.Success(envelope.Id, envelope.Type, focused);
            }
            default:
                return InvalidPayload(envelope, $"Unsupported checklist action '{action}'.");
        }
    }

    private async Task<BridgeResponse> HandlePomodoroCrudAsync(BridgeEnvelope envelope, string action, CancellationToken cancellationToken)
    {
        switch (action)
        {
            case "list":
                return BridgeResponse.Success(envelope.Id, envelope.Type, await _productivityRepository.ListSessionsAsync(cancellationToken).ConfigureAwait(false));
            case "stats":
            {
                DateTimeOffset? now = TryGetDateTimeOffset(envelope.Payload, "now", out DateTimeOffset parsedNow) ? parsedNow : null;
                return BridgeResponse.Success(envelope.Id, envelope.Type, await _productivityRepository.GetStatsAsync(now, cancellationToken).ConfigureAwait(false));
            }
            case "log" or "create":
            {
                if (!TryGetRequiredString(envelope.Payload, "phase", out string phase) ||
                    !TryGetInt32(envelope.Payload, "durationSec", out int durationSec) ||
                    !TryGetBool(envelope.Payload, "completed", out bool completed))
                {
                    return InvalidPayload(envelope, "Pomodoro log requires 'phase', 'durationSec', and 'completed'.");
                }

                long? taskId = TryGetPositiveInt64(envelope.Payload, "taskId", out long tid) ? tid : null;
                DateTimeOffset startedAt = TryGetDateTimeOffset(envelope.Payload, "startedAt", out DateTimeOffset s) ? s : DateTimeOffset.UtcNow;
                DateTimeOffset? endedAt = TryGetDateTimeOffset(envelope.Payload, "endedAt", out DateTimeOffset e) ? e : null;

                PomodoroSession logged = await _productivityRepository.LogSessionAsync(
                    taskId, phase, durationSec, completed, startedAt, endedAt, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, logged);
            }
            default:
                return InvalidPayload(envelope, $"Unsupported pomodoro action '{action}'.");
        }
    }

    private async Task<BridgeResponse> HandleTimerAlarmCrudAsync(BridgeEnvelope envelope, string action, CancellationToken cancellationToken)
    {
        switch (action)
        {
            case "list":
                return BridgeResponse.Success(envelope.Id, envelope.Type, await _productivityRepository.ListTimersAlarmsAsync(cancellationToken).ConfigureAwait(false));
            case "get":
                if (!TryGetPositiveInt64(envelope.Payload, "id", out long getId))
                {
                    return InvalidPayload(envelope, "Missing valid positive 'id'.");
                }

                return BridgeResponse.Success(envelope.Id, envelope.Type, await _productivityRepository.GetTimerAlarmAsync(getId, cancellationToken).ConfigureAwait(false));
            case "create":
            {
                if (!TryGetRequiredString(envelope.Payload, "kind", out string kind))
                {
                    return InvalidPayload(envelope, "Timer/alarm create requires 'kind'.");
                }

                string label = TryGetOptionalString(envelope.Payload, "label") ?? string.Empty;
                int? durationSec = TryGetInt32(envelope.Payload, "durationSec", out int dur) ? dur : null;
                DateTimeOffset? targetTime = TryGetDateTimeOffset(envelope.Payload, "targetTime", out DateTimeOffset tt) ? tt : null;
                string? recurrenceJson = TryGetOptionalString(envelope.Payload, "recurrenceJson");
                bool enabled = !TryGetBool(envelope.Payload, "enabled", out bool en) || en;

                TimerAlarmItem created = await _productivityRepository.CreateTimerAlarmAsync(
                    kind, label, durationSec, targetTime, recurrenceJson, enabled, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, created);
            }
            case "update":
            {
                if (!TryGetPositiveInt64(envelope.Payload, "id", out long id) ||
                    !TryGetBool(envelope.Payload, "enabled", out bool enabled))
                {
                    return InvalidPayload(envelope, "Timer/alarm update requires 'id' and 'enabled'.");
                }

                string label = TryGetOptionalString(envelope.Payload, "label") ?? string.Empty;
                int? durationSec = TryGetInt32(envelope.Payload, "durationSec", out int dur) ? dur : null;
                DateTimeOffset? targetTime = TryGetDateTimeOffset(envelope.Payload, "targetTime", out DateTimeOffset tt) ? tt : null;
                string? recurrenceJson = TryGetOptionalString(envelope.Payload, "recurrenceJson");

                TimerAlarmItem? updated = await _productivityRepository.UpdateTimerAlarmAsync(
                    id, label, durationSec, targetTime, recurrenceJson, enabled, cancellationToken).ConfigureAwait(false);
                return updated is null
                    ? BridgeResponse.Failure(envelope.Id, envelope.Type, "not_found", $"Timer/alarm {id} was not found.")
                    : BridgeResponse.Success(envelope.Id, envelope.Type, updated);
            }
            case "delete":
            {
                if (!TryGetPositiveInt64(envelope.Payload, "id", out long id))
                {
                    return InvalidPayload(envelope, "Missing valid positive 'id'.");
                }

                bool deleted = await _productivityRepository.DeleteTimerAlarmAsync(id, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, new { deleted });
            }
            default:
                return InvalidPayload(envelope, $"Unsupported timerAlarm action '{action}'.");
        }
    }

    private async Task<BridgeResponse> HandleScratchpadCrudAsync(BridgeEnvelope envelope, string action, CancellationToken cancellationToken)
    {
        switch (action)
        {
            case "list":
                return BridgeResponse.Success(envelope.Id, envelope.Type, await _productivityRepository.ListScratchpadNotesAsync(cancellationToken).ConfigureAwait(false));
            case "get":
                if (!TryGetPositiveInt64(envelope.Payload, "id", out long getId))
                {
                    return InvalidPayload(envelope, "Missing valid positive 'id'.");
                }

                return BridgeResponse.Success(envelope.Id, envelope.Type, await _productivityRepository.GetScratchpadNoteAsync(getId, cancellationToken).ConfigureAwait(false));
            case "create":
            {
                string title = TryGetOptionalString(envelope.Payload, "title") ?? string.Empty;
                string content = TryGetOptionalString(envelope.Payload, "content") ?? string.Empty;
                bool pinned = TryGetBool(envelope.Payload, "pinned", out bool p) && p;

                ScratchpadNote created = await _productivityRepository.CreateScratchpadNoteAsync(title, content, pinned, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, created);
            }
            case "update":
            {
                if (!TryGetPositiveInt64(envelope.Payload, "id", out long id))
                {
                    return InvalidPayload(envelope, "Missing valid positive 'id'.");
                }

                string title = TryGetOptionalString(envelope.Payload, "title") ?? string.Empty;
                string content = TryGetOptionalString(envelope.Payload, "content") ?? string.Empty;
                bool pinned = TryGetBool(envelope.Payload, "pinned", out bool p) && p;

                ScratchpadNote? updated = await _productivityRepository.UpdateScratchpadNoteAsync(id, title, content, pinned, cancellationToken).ConfigureAwait(false);
                return updated is null
                    ? BridgeResponse.Failure(envelope.Id, envelope.Type, "not_found", $"Scratchpad note {id} was not found.")
                    : BridgeResponse.Success(envelope.Id, envelope.Type, updated);
            }
            case "delete":
            {
                if (!TryGetPositiveInt64(envelope.Payload, "id", out long id))
                {
                    return InvalidPayload(envelope, "Missing valid positive 'id'.");
                }

                bool deleted = await _productivityRepository.DeleteScratchpadNoteAsync(id, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, new { deleted });
            }
            default:
                return InvalidPayload(envelope, $"Unsupported scratchpad action '{action}'.");
        }
    }

    private async Task<BridgeResponse> HandleCalendarCrudAsync(BridgeEnvelope envelope, string action, CancellationToken cancellationToken)
    {
        switch (action)
        {
            case "list" or "occurrences":
            {
                DateTimeOffset from = TryGetDateTimeOffset(envelope.Payload, "from", out DateTimeOffset f)
                    ? f
                    : DateTimeOffset.UtcNow.AddDays(-7);
                DateTimeOffset to = TryGetDateTimeOffset(envelope.Payload, "to", out DateTimeOffset t)
                    ? t
                    : DateTimeOffset.UtcNow.AddDays(30);

                IReadOnlyList<CalendarEvent> events = await _calendarRepository.ListRangeAsync(from, to, cancellationToken).ConfigureAwait(false);
                if (action == "list")
                {
                    return BridgeResponse.Success(envelope.Id, envelope.Type, events);
                }

                List<CalendarOccurrence> occurrences = [];
                foreach (CalendarEvent ev in events)
                {
                    occurrences.AddRange(RecurrenceEngine.ExpandOccurrences(ev, from, to));
                }

                occurrences.Sort(static (a, b) => a.StartAt.CompareTo(b.StartAt));
                return BridgeResponse.Success(envelope.Id, envelope.Type, occurrences);
            }
            case "get":
                if (!TryGetPositiveInt64(envelope.Payload, "id", out long getId))
                {
                    return InvalidPayload(envelope, "Missing valid positive 'id'.");
                }

                return BridgeResponse.Success(envelope.Id, envelope.Type, await _calendarRepository.GetByIdAsync(getId, cancellationToken).ConfigureAwait(false));
            case "upsert" or "create" or "update":
            {
                if (!TryGetRequiredString(envelope.Payload, "title", out string title) ||
                    !TryGetDateTimeOffset(envelope.Payload, "startAt", out DateTimeOffset startAt) ||
                    !TryGetDateTimeOffset(envelope.Payload, "endAt", out DateTimeOffset endAt))
                {
                    return InvalidPayload(envelope, "Calendar upsert requires 'title', 'startAt', and 'endAt'.");
                }

                long id = TryGetPositiveInt64(envelope.Payload, "id", out long parsedId) ? parsedId : 0;
                string notes = TryGetOptionalString(envelope.Payload, "notes") ?? string.Empty;
                string recurrence = TryGetOptionalString(envelope.Payload, "recurrence") ?? "none";
                int reminderMinutes = TryGetInt32(envelope.Payload, "reminderMinutes", out int rem) ? rem : 15;
                string source = TryGetOptionalString(envelope.Payload, "source") ?? "local";
                string? externalUid = TryGetOptionalString(envelope.Payload, "externalUid");

                CalendarEvent saved = await _calendarRepository.UpsertAsync(
                    new CalendarEvent(id, title, notes, startAt, endAt, recurrence, reminderMinutes, source, externalUid),
                    cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, saved);
            }
            case "delete":
            {
                if (!TryGetPositiveInt64(envelope.Payload, "id", out long id))
                {
                    return InvalidPayload(envelope, "Missing valid positive 'id'.");
                }

                bool deleted = await _calendarRepository.DeleteAsync(id, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, new { deleted });
            }
            default:
                return InvalidPayload(envelope, $"Unsupported calendar action '{action}'.");
        }
    }

    private async Task<BridgeResponse> HandleShelfCrudAsync(BridgeEnvelope envelope, string action, CancellationToken cancellationToken)
    {
        switch (action)
        {
            case "list":
                return BridgeResponse.Success(envelope.Id, envelope.Type, await _shelfClipboardRepository.ListShelfItemsAsync(cancellationToken).ConfigureAwait(false));
            case "add":
                if (!TryGetRequiredString(envelope.Payload, "filePath", out string filePath))
                {
                    return InvalidPayload(envelope, "Shelf add requires 'filePath'.");
                }

                FileShelfItem item = await _shelfClipboardRepository.AddShelfItemAsync(filePath, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, item);
            default:
                return InvalidPayload(envelope, $"Unsupported shelf CRUD action '{action}'.");
        }
    }

    private async Task<BridgeResponse> HandleClipboardCrudAsync(BridgeEnvelope envelope, string action, CancellationToken cancellationToken)
    {
        return action switch
        {
            "list" => BridgeResponse.Success(envelope.Id, envelope.Type, await _shelfClipboardRepository.ListClipboardEntriesAsync(cancellationToken).ConfigureAwait(false)),
            _ => InvalidPayload(envelope, $"Unsupported clipboard CRUD action '{action}'."),
        };
    }

    private async Task<BridgeResponse> HandleImportIcsAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        IcsParseResult parsed;

        string? filePath = TryGetOptionalString(envelope.Payload, "filePath");
        string? icsContent = TryGetOptionalString(envelope.Payload, "icsContent");

        if (!string.IsNullOrWhiteSpace(filePath))
        {
            parsed = await ParseIcsFromValidatedFileAsync(filePath, cancellationToken).ConfigureAwait(false);
        }
        else if (!string.IsNullOrWhiteSpace(icsContent))
        {
            byte[] utf8Bytes = Encoding.UTF8.GetBytes(icsContent);
            if (utf8Bytes.Length > IcsParser.DefaultMaxBytes)
            {
                return InvalidPayload(envelope, $"ICS payload exceeds the {IcsParser.DefaultMaxBytes} byte limit.");
            }

            await using MemoryStream ms = new(utf8Bytes, writable: false);
            parsed = IcsParser.ParseStream(ms);
        }
        else
        {
            if (_systemWindowActions is null)
            {
                return ServiceUnavailable(envelope, nameof(ISystemWindowActions));
            }

            string? pickedPath = await _systemWindowActions.PickIcsFilePathAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(pickedPath))
            {
                return BridgeResponse.Success(envelope.Id, envelope.Type, new { importedCount = 0, cancelled = true });
            }

            parsed = await ParseIcsFromValidatedFileAsync(pickedPath, cancellationToken).ConfigureAwait(false);
        }

        int importedCount = await _calendarRepository.BulkImportIcsEventsAsync(parsed.Events, cancellationToken).ConfigureAwait(false);
        return BridgeResponse.Success(
            envelope.Id,
            envelope.Type,
            new
            {
                importedCount,
                truncated = parsed.Truncated,
                warnings = parsed.Warnings,
            });
    }

    private async Task<IcsParseResult> ParseIcsFromValidatedFileAsync(string rawPath, CancellationToken cancellationToken)
    {
        PathValidationResult validation = FilePathValidator.ValidateLocalPath(rawPath);
        if (!validation.IsValid)
        {
            throw new ArgumentException(validation.RejectionReason ?? "Invalid ICS file path.");
        }

        if (!File.Exists(validation.CanonicalPath))
        {
            throw new FileNotFoundException("ICS file was not found.", validation.CanonicalPath);
        }

        await using FileStream stream = new(
            validation.CanonicalPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 16_384,
            useAsync: true);
        cancellationToken.ThrowIfCancellationRequested();
        return IcsParser.ParseStream(stream);
    }

    private async Task<BridgeResponse> HandleAppCommandAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        switch (envelope.Type)
        {
            case "app:openSettingsWindow":
                return await HandleSystemWindowUnitAsync(envelope, a => a.OpenSettingsWindowAsync(cancellationToken)).ConfigureAwait(false);

            case "app:setStartup":
                if (_systemWindowActions is null)
                {
                    return ServiceUnavailable(envelope, nameof(ISystemWindowActions));
                }

                if (!TryGetBool(envelope.Payload, "enabled", out bool enabled))
                {
                    return InvalidPayload(envelope, "app:setStartup requires boolean 'enabled'.");
                }

                bool applied = await _systemWindowActions.SetStartupAsync(enabled, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, new { enabled = applied });

            case "app:exportBackup":
            {
                string json = await _backupService.ExportJsonAsync(cancellationToken).ConfigureAwait(false);
                string? filePath = TryGetOptionalString(envelope.Payload, "filePath");

                if (!string.IsNullOrWhiteSpace(filePath))
                {
                    PathValidationResult validation = FilePathValidator.ValidateLocalPath(filePath);
                    if (!validation.IsValid)
                    {
                        return BridgeResponse.Failure(envelope.Id, envelope.Type, "forbidden_path", validation.RejectionReason ?? "Invalid backup path.");
                    }

                    await File.WriteAllTextAsync(validation.CanonicalPath, json, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
                    return BridgeResponse.Success(envelope.Id, envelope.Type, new { savedPath = validation.CanonicalPath, json });
                }

                string? savedPath = _systemWindowActions is not null
                    ? await _systemWindowActions.SaveBackupExportAsync(json, cancellationToken).ConfigureAwait(false)
                    : null;

                return BridgeResponse.Success(envelope.Id, envelope.Type, new { savedPath, json });
            }

            case "app:importBackup":
            {
                string? json = TryGetOptionalString(envelope.Payload, "json");
                if (string.IsNullOrWhiteSpace(json))
                {
                    string? filePath = TryGetOptionalString(envelope.Payload, "filePath");
                    if (string.IsNullOrWhiteSpace(filePath))
                    {
                        if (_systemWindowActions is null)
                        {
                            return ServiceUnavailable(envelope, nameof(ISystemWindowActions));
                        }

                        filePath = await _systemWindowActions.PickBackupImportPathAsync(cancellationToken).ConfigureAwait(false);
                        if (string.IsNullOrWhiteSpace(filePath))
                        {
                            return BridgeResponse.Success(envelope.Id, envelope.Type, new { cancelled = true });
                        }
                    }

                    PathValidationResult validation = FilePathValidator.ValidateLocalPath(filePath);
                    if (!validation.IsValid)
                    {
                        return BridgeResponse.Failure(envelope.Id, envelope.Type, "forbidden_path", validation.RejectionReason ?? "Invalid backup path.");
                    }

                    FileInfo info = new(validation.CanonicalPath);
                    if (!info.Exists)
                    {
                        return BridgeResponse.Failure(envelope.Id, envelope.Type, "not_found", "Backup file was not found.");
                    }

                    if (info.Length > BackupService.DefaultMaxJsonBytes)
                    {
                        return InvalidPayload(envelope, $"Backup file exceeds {BackupService.DefaultMaxJsonBytes} byte limit.");
                    }

                    json = await File.ReadAllTextAsync(validation.CanonicalPath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
                }

                BackupImportResult importResult = await _backupService.ImportJsonAsync(json, cancellationToken).ConfigureAwait(false);
                return importResult.Success
                    ? BridgeResponse.Success(envelope.Id, envelope.Type, importResult)
                    : BridgeResponse.Failure(envelope.Id, envelope.Type, "invalid_backup", importResult.ErrorMessage ?? "Backup import failed.");
            }

            case "app:openExternalLink":
            {
                if (_systemWindowActions is null)
                {
                    return ServiceUnavailable(envelope, nameof(ISystemWindowActions));
                }

                string? url = TryGetOptionalString(envelope.Payload, "url");
                if (!BridgeSecurityGuard.IsAllowedExternalLink(url))
                {
                    return BridgeResponse.Failure(
                        envelope.Id,
                        envelope.Type,
                        "forbidden_url",
                        "External link must use an http:// or https:// URL with a valid host.");
                }

                await _systemWindowActions.OpenExternalLinkAsync(new Uri(url!, UriKind.Absolute), cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type);
            }

            default:
                return InvalidPayload(envelope, "Unsupported app command.");
        }
    }

    private static BridgeResponse InvalidPayload(BridgeEnvelope envelope, string message) =>
        BridgeResponse.Failure(envelope.Id, envelope.Type, "invalid_payload", message);

    private static BridgeResponse ServiceUnavailable(BridgeEnvelope envelope, string serviceName) =>
        BridgeResponse.Failure(envelope.Id, envelope.Type, "service_unavailable", $"Required host service '{serviceName}' is not registered.");

    private static bool TryGetRequiredString(JsonElement obj, string property, out string value)
    {
        value = string.Empty;
        if (!obj.TryGetProperty(property, out JsonElement elem) || elem.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        string? raw = elem.GetString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        value = raw;
        return true;
    }

    private static string? TryGetOptionalString(JsonElement obj, string property)
    {
        if (!obj.TryGetProperty(property, out JsonElement elem) || elem.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return elem.GetString();
    }

    private static bool TryGetPositiveInt64(JsonElement obj, string property, out long value)
    {
        value = 0;
        return obj.TryGetProperty(property, out JsonElement elem) &&
               elem.ValueKind == JsonValueKind.Number &&
               elem.TryGetInt64(out value) &&
               value > 0;
    }

    private static bool TryGetInt32(JsonElement obj, string property, out int value)
    {
        value = 0;
        return obj.TryGetProperty(property, out JsonElement elem) &&
               elem.ValueKind == JsonValueKind.Number &&
               elem.TryGetInt32(out value);
    }

    private static bool TryGetDouble(JsonElement obj, string property, out double value)
    {
        value = 0;
        return obj.TryGetProperty(property, out JsonElement elem) &&
               elem.ValueKind == JsonValueKind.Number &&
               elem.TryGetDouble(out value) &&
               double.IsFinite(value);
    }

    private static bool TryGetBool(JsonElement obj, string property, out bool value)
    {
        value = false;
        if (!obj.TryGetProperty(property, out JsonElement elem))
        {
            return false;
        }

        if (elem.ValueKind == JsonValueKind.True)
        {
            value = true;
            return true;
        }

        if (elem.ValueKind == JsonValueKind.False)
        {
            value = false;
            return true;
        }

        return false;
    }

    private static bool TryGetDateTimeOffset(JsonElement obj, string property, out DateTimeOffset value)
    {
        value = default;
        if (!obj.TryGetProperty(property, out JsonElement elem) || elem.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        string? raw = elem.GetString();
        return !string.IsNullOrWhiteSpace(raw) &&
               DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out value);
    }
}
