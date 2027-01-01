using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using MyPartner.Core.Ai;
using MyPartner.Core.Calendar;
using MyPartner.Core.Captions;
using MyPartner.Core.Island;
using MyPartner.Core.Repositories;
using MyPartner.Core.Security;
using MyPartner.Core.Updates;
using MyPartner.Core.Weather;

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
    private readonly SemaphoreSlim? _dbGate;

    private IMediaControlService? _mediaControlService;
    private IAudioControlService? _audioControlService;
    private IDisplayBrightnessService? _displayBrightnessService;
    private IFileShelfActions? _fileShelfActions;
    private ISystemWindowActions? _systemWindowActions;
    private IAlarmActions? _alarmActions;
    private IScheduleDocumentScanner? _scheduleDocumentScanner;
    private IAiHostService? _aiHostService;
    private IStudioWindowActions? _studioWindowActions;
    private IWeatherHostService? _weatherHostService;
    private INotebookHostService? _notebookHostService;
    private ILiveCaptionService? _liveCaptionService;
    private IAppUpdateService? _appUpdateService;
    private ILocalFileDropService? _localFileDropService;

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
        string? clipboardImagesDir = null,
        SemaphoreSlim? dbGate = null,
        IAlarmActions? alarmActions = null)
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
        _dbGate = dbGate;
        _alarmActions = alarmActions;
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

    public void BindAlarmActions(IAlarmActions actions) =>
        _alarmActions = actions ?? throw new ArgumentNullException(nameof(actions));

    public void BindScheduleDocumentScanner(IScheduleDocumentScanner scanner) =>
        _scheduleDocumentScanner = scanner ?? throw new ArgumentNullException(nameof(scanner));

    public void BindAiHostService(IAiHostService aiHostService) =>
        _aiHostService = aiHostService ?? throw new ArgumentNullException(nameof(aiHostService));

    public void BindStudioWindowActions(IStudioWindowActions studioWindowActions) =>
        _studioWindowActions = studioWindowActions ?? throw new ArgumentNullException(nameof(studioWindowActions));

    public void BindWeatherHostService(IWeatherHostService weatherHostService) =>
        _weatherHostService = weatherHostService ?? throw new ArgumentNullException(nameof(weatherHostService));

    public void BindNotebookHostService(INotebookHostService notebookHostService) =>
        _notebookHostService = notebookHostService ?? throw new ArgumentNullException(nameof(notebookHostService));

    public void BindLiveCaptionService(ILiveCaptionService liveCaptionService) =>
        _liveCaptionService = liveCaptionService ?? throw new ArgumentNullException(nameof(liveCaptionService));

    public void BindAppUpdateService(IAppUpdateService appUpdateService) =>
        _appUpdateService = appUpdateService ?? throw new ArgumentNullException(nameof(appUpdateService));

    public void BindLocalFileDropService(ILocalFileDropService localFileDropService) =>
        _localFileDropService = localFileDropService ?? throw new ArgumentNullException(nameof(localFileDropService));

    /// <summary>
    /// Validates and routes <paramref name="envelope"/> against <see cref="BridgeSecurityGuard"/>,
    /// <paramref name="source"/> privilege boundaries, and registered repositories/services.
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
                "media:openLyricsStage" => await HandleSystemWindowUnitAsync(envelope, a => a.OpenLyricsStageAsync(cancellationToken)).ConfigureAwait(false),
                "audio:setVolume" => await HandleSetVolumeAsync(envelope, cancellationToken).ConfigureAwait(false),
                "audio:toggleMute" => await HandleToggleMuteAsync(envelope, cancellationToken).ConfigureAwait(false),
                "audio:listOutputs" => await HandleListAudioOutputsAsync(envelope, cancellationToken).ConfigureAwait(false),
                "audio:setDefaultOutput" => await HandleSetDefaultAudioOutputAsync(envelope, cancellationToken).ConfigureAwait(false),
                "audio:listAppSessions" => await HandleListAppAudioSessionsAsync(envelope, cancellationToken).ConfigureAwait(false),
                "audio:setAppSessionVolume" => await HandleSetAppSessionVolumeAsync(envelope, cancellationToken).ConfigureAwait(false),
                "audio:setAppSessionMute" => await HandleSetAppSessionMuteAsync(envelope, cancellationToken).ConfigureAwait(false),
                "system:quickAction" => await HandleQuickSystemActionAsync(envelope, cancellationToken).ConfigureAwait(false),
                "display:setBrightness" => await HandleSetBrightnessAsync(envelope, cancellationToken).ConfigureAwait(false),
                "shelf:startDragOut" or "shelf:openFile" or "shelf:revealFile" or "shelf:removeItem" or "shelf:pickFiles"
                    => await HandleShelfCommandAsync(envelope, cancellationToken).ConfigureAwait(false),
                "shelf:startLanShare" or "shelf:stopLanShare" or "shelf:getLanShareStatus"
                    => await HandleLanShareCommandAsync(envelope, cancellationToken).ConfigureAwait(false),
                "clipboard:copyItem" or "clipboard:togglePin" or "clipboard:deleteItem" or "clipboard:clearUnpinned"
                    => await HandleClipboardCommandAsync(envelope, cancellationToken).ConfigureAwait(false),
                "data:crud" => await RunWithDbGateAsync(() => HandleDataCrudAsync(envelope, source, cancellationToken), cancellationToken).ConfigureAwait(false),
                "calendar:importIcs" => await HandleImportIcsAsync(envelope, source, cancellationToken).ConfigureAwait(false),
                "calendar:scanDocument" => await HandleScanDocumentAsync(envelope, cancellationToken).ConfigureAwait(false),
                "alarm:snooze" or "alarm:dismiss" => await HandleAlarmCommandAsync(envelope, cancellationToken).ConfigureAwait(false),
                "app:openSettingsWindow" or "app:openAiStudio" or "app:setStartup" or "app:exportBackup" or "app:importBackup" or "app:openExternalLink" or "app:openAppLocation" or "app:runUpdate" or
                "app:getUpdateState" or "app:checkUpdate" or "app:installUpdate" or "app:deferUpdate"
                    => await HandleAppCommandAsync(envelope, source, cancellationToken).ConfigureAwait(false),
                "ai:sendPrompt" or "ai:translate" or "ai:promoteToStudio" or "ai:cancelRequest" or "ai:captureSnip" or
                "ai:listSessions" or "ai:getSession" or "ai:deleteSession" or "ai:renameSession" or "ai:exportDocument" or
                "ai:getProviderStatus" or "ai:listOllamaModels" or "ai:listProviderModels" or "ai:saveProviderSecret" or "ai:deleteProviderSecret" or "ai:testProviderConnection"
                    => await HandleAiCommandAsync(envelope, source, cancellationToken).ConfigureAwait(false),
                "studio:windowControl"
                    => await HandleStudioWindowControlAsync(envelope, cancellationToken).ConfigureAwait(false),
                "weather:get" or "weather:searchCities" or "weather:setLocation"
                    => await HandleWeatherCommandAsync(envelope, cancellationToken).ConfigureAwait(false),
                "notebook:list" or "notebook:get" or "notebook:create" or "notebook:update" or "notebook:delete" or
                "notebook:pickFiles" or "notebook:addNote" or "notebook:updateNote" or "notebook:addLink" or
                "notebook:deleteSource" or "notebook:openSource" or "notebook:revealSource" or "notebook:pickCover" or "notebook:readPreview"
                    => await HandleNotebookCommandAsync(envelope, cancellationToken).ConfigureAwait(false),
                "captions:getState" or "captions:start" or "captions:stop" or "captions:updateConfig" or
                "captions:downloadModel" or "captions:deleteModel" or "captions:saveApiKey" or
                "captions:clearHistory" or "captions:sendTest"
                    => await HandleCaptionCommandAsync(envelope, cancellationToken).ConfigureAwait(false),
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

            if (!TryGetOptionalNonNegativeDoubleStrict(item, "cornerRadius", out double? cr) ||
                !TryGetOptionalNonNegativeDoubleStrict(item, "radius", out double? rAlias) ||
                !TryGetOptionalBoolStrict(item, "flatTop", out bool? flatTopOpt) ||
                !TryGetOptionalNonNegativeDoubleStrict(item, "notchEarDip", out double? earDipOpt) ||
                !TryGetOptionalBoolStrict(item, "isIdle", out bool? isIdleOpt) ||
                !TryGetOptionalBoolStrict(item, "isExpanded", out bool? isExpandedOpt))
            {
                return InvalidPayload(envelope, "Hit rect corner radius, flatTop, notchEarDip, isIdle, and isExpanded must have valid types.");
            }

            double cornerRadius = cr ?? rAlias ?? 0.0;
            bool flatTop = flatTopOpt ?? false;
            double notchEarDip = Math.Clamp(earDipOpt ?? 0.0, 0.0, 40.0);
            rects.Add(new HitRectDip(x, y, width, height, cornerRadius, flatTop, notchEarDip, isIdleOpt, isExpandedOpt));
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

    private async Task<BridgeResponse> HandleListAudioOutputsAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        if (_audioControlService is null)
        {
            return ServiceUnavailable(envelope, nameof(IAudioControlService));
        }

        IReadOnlyList<AudioOutputDeviceInfo> devices = await _audioControlService.ListOutputDevicesAsync(cancellationToken).ConfigureAwait(false);
        return BridgeResponse.Success(envelope.Id, envelope.Type, new { devices });
    }

    private async Task<BridgeResponse> HandleSetDefaultAudioOutputAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        if (_audioControlService is null)
        {
            return ServiceUnavailable(envelope, nameof(IAudioControlService));
        }

        if (!TryGetRequiredString(envelope.Payload, "deviceId", out string deviceId))
        {
            return InvalidPayload(envelope, "Missing required string 'deviceId'.");
        }

        bool switched = await _audioControlService.SetDefaultOutputDeviceAsync(deviceId, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<AudioOutputDeviceInfo> devices = await _audioControlService.ListOutputDevicesAsync(cancellationToken).ConfigureAwait(false);
        return BridgeResponse.Success(envelope.Id, envelope.Type, new { switched, devices });
    }

    private async Task<BridgeResponse> HandleListAppAudioSessionsAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        if (_audioControlService is null)
        {
            return ServiceUnavailable(envelope, nameof(IAudioControlService));
        }

        IReadOnlyList<AppAudioSessionInfo> sessions = await _audioControlService.ListAppSessionsAsync(cancellationToken).ConfigureAwait(false);
        return BridgeResponse.Success(envelope.Id, envelope.Type, new { sessions });
    }

    private async Task<BridgeResponse> HandleSetAppSessionVolumeAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        if (_audioControlService is null)
        {
            return ServiceUnavailable(envelope, nameof(IAudioControlService));
        }

        if (!TryGetRequiredString(envelope.Payload, "sessionId", out string sessionId) || sessionId.Length > 512)
        {
            return InvalidPayload(envelope, "Missing or invalid 'sessionId' (max 512 chars).");
        }

        if (!TryGetDouble(envelope.Payload, "volume", out double volume) || volume < 0.0 || volume > 1.0)
        {
            return InvalidPayload(envelope, "Volume must be a finite number in [0.0, 1.0].");
        }

        bool updated = await _audioControlService.SetAppSessionVolumeAsync(sessionId, volume, cancellationToken).ConfigureAwait(false);
        return BridgeResponse.Success(envelope.Id, envelope.Type, new { updated, sessionId, volume });
    }

    private async Task<BridgeResponse> HandleSetAppSessionMuteAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        if (_audioControlService is null)
        {
            return ServiceUnavailable(envelope, nameof(IAudioControlService));
        }

        if (!TryGetRequiredString(envelope.Payload, "sessionId", out string sessionId) || sessionId.Length > 512)
        {
            return InvalidPayload(envelope, "Missing or invalid 'sessionId' (max 512 chars).");
        }

        if (!TryGetOptionalBoolStrict(envelope.Payload, "muted", out bool? mutedOpt) || mutedOpt is null)
        {
            return InvalidPayload(envelope, "Missing required boolean 'muted'.");
        }

        bool updated = await _audioControlService.SetAppSessionMuteAsync(sessionId, mutedOpt.Value, cancellationToken).ConfigureAwait(false);
        return BridgeResponse.Success(envelope.Id, envelope.Type, new { updated, sessionId, muted = mutedOpt.Value });
    }

    private async Task<BridgeResponse> HandleLanShareCommandAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        if (_localFileDropService is null)
        {
            return ServiceUnavailable(envelope, nameof(ILocalFileDropService));
        }

        switch (envelope.Type)
        {
            case "shelf:getLanShareStatus":
                return BridgeResponse.Success(envelope.Id, envelope.Type, _localFileDropService.GetStatus());

            case "shelf:stopLanShare":
                LanShareStatus stopped = await _localFileDropService.StopShareAsync(cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, stopped);

            case "shelf:startLanShare":
            {
                if (!TryGetPositiveInt64(envelope.Payload, "itemId", out long itemId))
                {
                    return InvalidPayload(envelope, "Missing valid positive 'itemId'.");
                }

                FileShelfItem? item = await RunWithDbGateAsync(
                    () => _shelfClipboardRepository.GetShelfItemByIdAsync(itemId, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
                if (item is null)
                {
                    return BridgeResponse.Failure(envelope.Id, envelope.Type, "not_found", $"Shelf item {itemId} was not found.");
                }

                PathValidationResult validation = FilePathValidator.ValidateLocalPath(item.FilePath);
                if (!validation.IsValid)
                {
                    return BridgeResponse.Failure(envelope.Id, envelope.Type, "forbidden_path", validation.RejectionReason ?? "Invalid stored file path.");
                }

                LanShareStatus started = await _localFileDropService
                    .StartShareAsync(item with { FilePath = validation.CanonicalPath }, cancellationToken)
                    .ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, started);
            }

            default:
                return InvalidPayload(envelope, "Unsupported LAN share command.");
        }
    }

    private async Task<BridgeResponse> HandleQuickSystemActionAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        if (_systemWindowActions is null)
        {
            return ServiceUnavailable(envelope, nameof(ISystemWindowActions));
        }

        if (!TryGetRequiredString(envelope.Payload, "action", out string action))
        {
            return InvalidPayload(envelope, "Missing required string 'action'.");
        }

        if (action is not ("lockPc" or "sleepPc" or "toggleDarkMode" or "openSoundSettings"))
        {
            return InvalidPayload(envelope, $"Unsupported quick system action '{action}'.");
        }

        QuickSystemActionResult result = await _systemWindowActions.ExecuteQuickSystemActionAsync(action, cancellationToken).ConfigureAwait(false);
        return BridgeResponse.Success(envelope.Id, envelope.Type, result);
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
        bool supported = _displayBrightnessService is not IDisplayBrightnessCapabilities caps || caps.IsBrightnessSupported;
        return BridgeResponse.Success(envelope.Id, envelope.Type, new { brightness, supported });
    }

    private async Task<BridgeResponse> HandleShelfCommandAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        if (envelope.Type == "shelf:removeItem")
        {
            if (!TryGetPositiveInt64(envelope.Payload, "itemId", out long removeId))
            {
                return InvalidPayload(envelope, "Missing valid positive 'itemId'.");
            }

            bool removed = await RunWithDbGateAsync(
                () => _shelfClipboardRepository.RemoveShelfItemAsync(removeId, cancellationToken),
                cancellationToken).ConfigureAwait(false);
            return BridgeResponse.Success(envelope.Id, envelope.Type, new { removed });
        }

        if (_fileShelfActions is null)
        {
            return ServiceUnavailable(envelope, nameof(IFileShelfActions));
        }

        if (envelope.Type == "shelf:pickFiles")
        {
            IReadOnlyList<string> pickedPaths = await _fileShelfActions.PickFilesAsync(cancellationToken).ConfigureAwait(false);
            List<string> canonicalPaths = [];
            List<string> skipped = [];

            foreach (string rawPath in pickedPaths)
            {
                PathValidationResult check = FilePathValidator.ValidateLocalPath(rawPath);
                if (!check.IsValid)
                {
                    skipped.Add(check.RejectionReason ?? "Invalid local file path.");
                    continue;
                }

                canonicalPaths.Add(check.CanonicalPath);
            }

            List<FileShelfItem> added = canonicalPaths.Count > 0
                ? await RunWithDbGateAsync(async () =>
                {
                    List<FileShelfItem> items = new(canonicalPaths.Count);
                    foreach (string canonical in canonicalPaths)
                    {
                        items.Add(await _shelfClipboardRepository.AddShelfItemAsync(canonical, cancellationToken).ConfigureAwait(false));
                    }

                    return items;
                }, cancellationToken).ConfigureAwait(false)
                : [];

            return BridgeResponse.Success(envelope.Id, envelope.Type, new { items = added, skipped });
        }

        if (!TryGetPositiveInt64(envelope.Payload, "itemId", out long itemId))
        {
            return InvalidPayload(envelope, "Missing valid positive 'itemId'.");
        }

        FileShelfItem? item = await RunWithDbGateAsync(
            () => _shelfClipboardRepository.GetShelfItemByIdAsync(itemId, cancellationToken),
            cancellationToken).ConfigureAwait(false);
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
                int deleted = await RunWithDbGateAsync(
                    () => _shelfClipboardRepository.ClearUnpinnedClipboardAsync(_clipboardImagesDir, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, new { deleted });
            }
            case "clipboard:togglePin":
            {
                if (!TryGetPositiveInt64(envelope.Payload, "itemId", out long itemId))
                {
                    return InvalidPayload(envelope, "Missing valid positive 'itemId'.");
                }

                ClipboardEntry? updated = await RunWithDbGateAsync(
                    () => _shelfClipboardRepository.ToggleClipboardPinAsync(itemId, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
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

                bool deleted = await RunWithDbGateAsync(
                    () => _shelfClipboardRepository.DeleteClipboardEntryAsync(itemId, _clipboardImagesDir, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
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

                (ClipboardEntry? entry, byte[]? imageBytes) = await RunWithDbGateAsync(async () =>
                {
                    ClipboardEntry? found = await _shelfClipboardRepository.GetClipboardEntryAsync(itemId, cancellationToken).ConfigureAwait(false);
                    if (found is null)
                    {
                        return ((ClipboardEntry?)null, (byte[]?)null);
                    }

                    byte[]? bytes = null;
                    if (found.ContentType == "image" && !string.IsNullOrWhiteSpace(_clipboardImagesDir))
                    {
                        bytes = await _shelfClipboardRepository.ReadClipboardImageBytesAsync(itemId, _clipboardImagesDir, cancellationToken).ConfigureAwait(false);
                    }

                    return (found, bytes);
                }, cancellationToken).ConfigureAwait(false);

                if (entry is null)
                {
                    return BridgeResponse.Failure(envelope.Id, envelope.Type, "not_found", $"Clipboard entry {itemId} was not found.");
                }

                await _systemWindowActions.CopyClipboardItemAsync(entry, imageBytes, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type);
            }
            default:
                return InvalidPayload(envelope, "Unsupported clipboard command.");
        }
    }

    private async Task<BridgeResponse> HandleDataCrudAsync(
        BridgeEnvelope envelope,
        CommandSource source,
        CancellationToken cancellationToken)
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
            "scratchpad" or "notes" => await HandleScratchpadCrudAsync(envelope, action, cancellationToken).ConfigureAwait(false),
            "calendar" => await HandleCalendarCrudAsync(envelope, action, cancellationToken).ConfigureAwait(false),
            "shelf" => await HandleShelfCrudAsync(envelope, action, source, cancellationToken).ConfigureAwait(false),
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

                if (setKey.Length > SettingsRepository.MaxKeyLength)
                {
                    return InvalidPayload(envelope, $"Setting key exceeds {SettingsRepository.MaxKeyLength} characters.");
                }

                if (Encoding.UTF8.GetByteCount(val.GetRawText()) > SettingsRepository.MaxValueJsonBytes)
                {
                    return InvalidPayload(envelope, $"Setting value exceeds {SettingsRepository.MaxValueJsonBytes} bytes.");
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
                if (!TryGetRequiredString(envelope.Payload, "text", out string text) ||
                    !TryGetOptionalInt32Strict(envelope.Payload, "sortOrder", out int? sortOrder))
                {
                    return InvalidPayload(envelope, "Checklist create requires non-empty 'text' and optional integer 'sortOrder'.");
                }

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
                if (!TryGetOptionalDateTimeOffsetStrict(envelope.Payload, "now", out DateTimeOffset? now))
                {
                    return InvalidPayload(envelope, "Pomodoro stats 'now' must be a valid ISO-8601 timestamp.");
                }

                return BridgeResponse.Success(envelope.Id, envelope.Type, await _productivityRepository.GetStatsAsync(now, cancellationToken).ConfigureAwait(false));
            }
            case "log" or "create":
            {
                if (!TryGetRequiredString(envelope.Payload, "phase", out string phase) ||
                    !TryGetInt32(envelope.Payload, "durationSec", out int durationSec) ||
                    durationSec < 0 ||
                    !TryGetBool(envelope.Payload, "completed", out bool completed) ||
                    !TryGetOptionalPositiveInt64Strict(envelope.Payload, "taskId", out long? taskId) ||
                    !TryGetOptionalDateTimeOffsetStrict(envelope.Payload, "startedAt", out DateTimeOffset? startedAtOpt) ||
                    !TryGetOptionalDateTimeOffsetStrict(envelope.Payload, "endedAt", out DateTimeOffset? endedAt))
                {
                    return InvalidPayload(envelope, "Pomodoro log has missing or invalid fields.");
                }

                DateTimeOffset startedAt = startedAtOpt ?? DateTimeOffset.UtcNow;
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
                if (!TryGetRequiredString(envelope.Payload, "kind", out string kind) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "label", out string? labelOpt) ||
                    !TryGetOptionalInt32Strict(envelope.Payload, "durationSec", out int? durationSec) ||
                    (durationSec.HasValue && durationSec.Value < 0) ||
                    !TryGetOptionalDateTimeOffsetStrict(envelope.Payload, "targetTime", out DateTimeOffset? targetTime) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "recurrenceJson", out string? recurrenceJson) ||
                    !TryGetOptionalBoolStrict(envelope.Payload, "enabled", out bool? enabledOpt))
                {
                    return InvalidPayload(envelope, "Timer/alarm create has missing or invalid fields.");
                }

                if (HasExplicitNull(envelope.Payload, "enabled"))
                {
                    return InvalidPayload(envelope, "Timer/alarm 'enabled' must be a boolean.");
                }

                TimerAlarmItem created = await _productivityRepository.CreateTimerAlarmAsync(
                    kind,
                    labelOpt ?? string.Empty,
                    durationSec,
                    targetTime,
                    recurrenceJson,
                    enabledOpt ?? true,
                    cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, created);
            }
            case "update":
            {
                if (!TryGetPositiveInt64(envelope.Payload, "id", out long id))
                {
                    return InvalidPayload(envelope, "Timer/alarm update requires valid positive 'id'.");
                }

                TimerAlarmItem? existing = await _productivityRepository.GetTimerAlarmAsync(id, cancellationToken).ConfigureAwait(false);
                if (existing is null)
                {
                    return BridgeResponse.Failure(envelope.Id, envelope.Type, "not_found", $"Timer/alarm {id} was not found.");
                }

                if (!TryGetOptionalStringStrict(envelope.Payload, "label", out string? labelOpt) ||
                    HasExplicitNull(envelope.Payload, "label") ||
                    !TryGetOptionalInt32Strict(envelope.Payload, "durationSec", out int? durationSecOpt) ||
                    (durationSecOpt.HasValue && durationSecOpt.Value < 0) ||
                    !TryGetOptionalDateTimeOffsetStrict(envelope.Payload, "targetTime", out DateTimeOffset? targetTimeOpt) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "recurrenceJson", out string? recurrenceJsonOpt) ||
                    !TryGetOptionalBoolStrict(envelope.Payload, "enabled", out bool? enabledOpt) ||
                    HasExplicitNull(envelope.Payload, "enabled"))
                {
                    return InvalidPayload(envelope, "Timer/alarm update contains invalid field types.");
                }

                string label = HasProperty(envelope.Payload, "label") ? labelOpt! : existing.Label;
                int? durationSec = HasProperty(envelope.Payload, "durationSec") ? durationSecOpt : existing.DurationSec;
                DateTimeOffset? targetTime = HasProperty(envelope.Payload, "targetTime") ? targetTimeOpt : existing.TargetTime;
                string? recurrenceJson = HasProperty(envelope.Payload, "recurrenceJson") ? recurrenceJsonOpt : existing.RecurrenceJson;
                bool enabled = enabledOpt ?? existing.Enabled;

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
                if (!TryGetOptionalStringStrict(envelope.Payload, "title", out string? titleOpt) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "content", out string? contentOpt) ||
                    !TryGetOptionalBoolStrict(envelope.Payload, "pinned", out bool? pinnedOpt) ||
                    HasExplicitNull(envelope.Payload, "pinned"))
                {
                    return InvalidPayload(envelope, "Scratchpad create contains invalid field types.");
                }

                ScratchpadNote created = await _productivityRepository.CreateScratchpadNoteAsync(
                    titleOpt ?? string.Empty,
                    contentOpt ?? string.Empty,
                    pinnedOpt ?? false,
                    cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, created);
            }
            case "update":
            {
                if (!TryGetPositiveInt64(envelope.Payload, "id", out long id))
                {
                    return InvalidPayload(envelope, "Missing valid positive 'id'.");
                }

                ScratchpadNote? existing = await _productivityRepository.GetScratchpadNoteAsync(id, cancellationToken).ConfigureAwait(false);
                if (existing is null)
                {
                    return BridgeResponse.Failure(envelope.Id, envelope.Type, "not_found", $"Scratchpad note {id} was not found.");
                }

                if (!TryGetOptionalStringStrict(envelope.Payload, "title", out string? titleOpt) ||
                    HasExplicitNull(envelope.Payload, "title") ||
                    !TryGetOptionalStringStrict(envelope.Payload, "content", out string? contentOpt) ||
                    HasExplicitNull(envelope.Payload, "content") ||
                    !TryGetOptionalBoolStrict(envelope.Payload, "pinned", out bool? pinnedOpt) ||
                    HasExplicitNull(envelope.Payload, "pinned"))
                {
                    return InvalidPayload(envelope, "Scratchpad update contains invalid field types.");
                }

                string title = HasProperty(envelope.Payload, "title") ? titleOpt! : existing.Title;
                string content = HasProperty(envelope.Payload, "content") ? contentOpt! : existing.Content;
                bool pinned = pinnedOpt ?? existing.Pinned;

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
                if (!TryGetOptionalDateTimeOffsetStrict(envelope.Payload, "from", out DateTimeOffset? fromOpt) ||
                    !TryGetOptionalDateTimeOffsetStrict(envelope.Payload, "to", out DateTimeOffset? toOpt))
                {
                    return InvalidPayload(envelope, "Calendar query 'from' and 'to' must be valid ISO-8601 timestamps.");
                }

                DateTimeOffset from = fromOpt ?? DateTimeOffset.UtcNow.AddDays(-7);
                DateTimeOffset to = toOpt ?? DateTimeOffset.UtcNow.AddDays(30);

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
            case "create":
            {
                if (envelope.Payload.TryGetProperty("id", out JsonElement idElem) && idElem.ValueKind != JsonValueKind.Null)
                {
                    return InvalidPayload(envelope, "Calendar 'create' must not specify 'id'; use 'update' for existing events.");
                }

                return await UpsertCalendarEventFromPayloadAsync(envelope, existing: null, explicitId: 0, cancellationToken).ConfigureAwait(false);
            }
            case "update":
            {
                if (!TryGetPositiveInt64(envelope.Payload, "id", out long id))
                {
                    return InvalidPayload(envelope, "Calendar 'update' requires a valid positive 'id'.");
                }

                CalendarEvent? existing = await _calendarRepository.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
                if (existing is null)
                {
                    return BridgeResponse.Failure(envelope.Id, envelope.Type, "not_found", $"Calendar event {id} was not found.");
                }

                return await UpsertCalendarEventFromPayloadAsync(envelope, existing, id, cancellationToken).ConfigureAwait(false);
            }
            case "upsert":
            {
                if (!TryGetOptionalPositiveInt64Strict(envelope.Payload, "id", out long? idOpt))
                {
                    return InvalidPayload(envelope, "Calendar 'upsert' id must be a positive integer when provided.");
                }

                CalendarEvent? existing = null;
                if (idOpt.HasValue)
                {
                    existing = await _calendarRepository.GetByIdAsync(idOpt.Value, cancellationToken).ConfigureAwait(false);
                    if (existing is null)
                    {
                        return BridgeResponse.Failure(envelope.Id, envelope.Type, "not_found", $"Calendar event {idOpt.Value} was not found.");
                    }
                }

                return await UpsertCalendarEventFromPayloadAsync(envelope, existing, idOpt ?? 0, cancellationToken).ConfigureAwait(false);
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

    private async Task<BridgeResponse> UpsertCalendarEventFromPayloadAsync(
        BridgeEnvelope envelope,
        CalendarEvent? existing,
        long explicitId,
        CancellationToken cancellationToken)
    {
        if (!TryGetOptionalStringStrict(envelope.Payload, "title", out string? titleOpt) ||
            HasExplicitNull(envelope.Payload, "title") ||
            !TryGetOptionalDateTimeOffsetStrict(envelope.Payload, "startAt", out DateTimeOffset? startAtOpt) ||
            HasExplicitNull(envelope.Payload, "startAt") ||
            !TryGetOptionalDateTimeOffsetStrict(envelope.Payload, "endAt", out DateTimeOffset? endAtOpt) ||
            HasExplicitNull(envelope.Payload, "endAt") ||
            !TryGetOptionalStringStrict(envelope.Payload, "notes", out string? notesOpt) ||
            !TryGetOptionalStringStrict(envelope.Payload, "recurrence", out string? recurrenceOpt) ||
            !TryGetOptionalInt32Strict(envelope.Payload, "reminderMinutes", out int? reminderOpt) ||
            (reminderOpt.HasValue && reminderOpt.Value < 0) ||
            !TryGetOptionalStringStrict(envelope.Payload, "source", out string? sourceOpt) ||
            !TryGetOptionalStringStrict(envelope.Payload, "externalUid", out string? externalUidOpt))
        {
            return InvalidPayload(envelope, "Calendar event payload contains invalid field types.");
        }

        string title = HasProperty(envelope.Payload, "title")
            ? titleOpt!
            : existing?.Title ?? string.Empty;
        if (string.IsNullOrWhiteSpace(title))
        {
            return InvalidPayload(envelope, "Calendar event requires a non-empty 'title'.");
        }

        DateTimeOffset? startAt = startAtOpt ?? existing?.StartAt;
        DateTimeOffset? endAt = endAtOpt ?? existing?.EndAt;
        if (!startAt.HasValue || !endAt.HasValue)
        {
            return InvalidPayload(envelope, "Calendar event requires 'startAt' and 'endAt'.");
        }

        string notes = HasProperty(envelope.Payload, "notes") ? (notesOpt ?? string.Empty) : (existing?.Notes ?? string.Empty);
        string recurrence = HasProperty(envelope.Payload, "recurrence") ? (recurrenceOpt ?? "none") : (existing?.Recurrence ?? "none");
        int reminderMinutes = HasProperty(envelope.Payload, "reminderMinutes")
            ? (reminderOpt ?? 15)
            : (existing?.ReminderMinutes ?? 15);
        string source = HasProperty(envelope.Payload, "source") ? (sourceOpt ?? "local") : (existing?.Source ?? "local");
        string? externalUid = HasProperty(envelope.Payload, "externalUid") ? externalUidOpt : existing?.ExternalUid;

        CalendarEvent saved = await _calendarRepository.UpsertAsync(
            new CalendarEvent(explicitId, title, notes, startAt.Value, endAt.Value, recurrence, reminderMinutes, source, externalUid),
            cancellationToken).ConfigureAwait(false);
        return BridgeResponse.Success(envelope.Id, envelope.Type, saved);
    }

    private async Task<BridgeResponse> HandleShelfCrudAsync(
        BridgeEnvelope envelope,
        string action,
        CommandSource source,
        CancellationToken cancellationToken)
    {
        switch (action)
        {
            case "list":
                return BridgeResponse.Success(envelope.Id, envelope.Type, await _shelfClipboardRepository.ListShelfItemsAsync(cancellationToken).ConfigureAwait(false));
            case "add":
                if (source != CommandSource.HostInternal)
                {
                    return BridgeResponse.Failure(
                        envelope.Id,
                        envelope.Type,
                        "unauthorized_source",
                        "Direct file-path registration on the File Shelf is restricted to HostInternal; use 'shelf:pickFiles' or OS drag-drop.");
                }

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

    private async Task<BridgeResponse> HandleImportIcsAsync(
        BridgeEnvelope envelope,
        CommandSource source,
        CancellationToken cancellationToken)
    {
        if (!TryGetOptionalStringStrict(envelope.Payload, "filePath", out string? filePath) ||
            !TryGetOptionalStringStrict(envelope.Payload, "icsContent", out string? icsContent))
        {
            return InvalidPayload(envelope, "calendar:importIcs 'filePath' and 'icsContent' must be strings when provided.");
        }

        IcsParseResult parsed;
        if (HasProperty(envelope.Payload, "filePath") && !HasExplicitNull(envelope.Payload, "filePath"))
        {
            if (source != CommandSource.HostInternal)
            {
                return UnauthorizedSource(envelope, "Direct 'filePath' access in calendar:importIcs is restricted to HostInternal.");
            }

            if (string.IsNullOrWhiteSpace(filePath))
            {
                return InvalidPayload(envelope, "calendar:importIcs 'filePath' cannot be empty.");
            }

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

        int importedCount = await RunWithDbGateAsync(
            () => _calendarRepository.BulkImportIcsEventsAsync(parsed.Events, cancellationToken),
            cancellationToken).ConfigureAwait(false);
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

    private async Task<BridgeResponse> HandleScanDocumentAsync(
        BridgeEnvelope envelope,
        CancellationToken cancellationToken)
    {
        // Reject any arbitrary path or file content passed from the UI renderer; only the native OS picker is trusted.
        if (HasProperty(envelope.Payload, "filePath"))
        {
            return UnauthorizedSource(envelope, "Direct 'filePath' access is prohibited in calendar:scanDocument.");
        }

        if (_scheduleDocumentScanner is null)
        {
            return ServiceUnavailable(envelope, nameof(IScheduleDocumentScanner));
        }

        ScheduleScanResult result = await _scheduleDocumentScanner.PickAndScanAsync(cancellationToken).ConfigureAwait(false);
        return BridgeResponse.Success(envelope.Id, envelope.Type, result);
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

    private async Task<BridgeResponse> HandleAppCommandAsync(
        BridgeEnvelope envelope,
        CommandSource source,
        CancellationToken cancellationToken)
    {
        switch (envelope.Type)
        {
            case "app:openSettingsWindow":
                return await HandleSystemWindowUnitAsync(envelope, a => a.OpenSettingsWindowAsync(cancellationToken)).ConfigureAwait(false);

            case "app:openAiStudio":
            {
                if (_systemWindowActions is null)
                {
                    return ServiceUnavailable(envelope, nameof(ISystemWindowActions));
                }

                if (!TryGetOptionalStringStrict(envelope.Payload, "initialView", out string? initialView) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "sessionId", out string? sessionId) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "initialText", out string? initialText))
                {
                    return InvalidPayload(envelope, "app:openAiStudio optional parameters must be strings.");
                }

                await _systemWindowActions.OpenAiStudioAsync(initialView, sessionId, initialText, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type);
            }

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
                if (!TryGetOptionalStringStrict(envelope.Payload, "filePath", out string? filePath))
                {
                    return InvalidPayload(envelope, "app:exportBackup 'filePath' must be a string when provided.");
                }

                bool hasFilePath = HasProperty(envelope.Payload, "filePath") && !HasExplicitNull(envelope.Payload, "filePath");
                if (hasFilePath)
                {
                    if (source != CommandSource.HostInternal)
                    {
                        return UnauthorizedSource(envelope, "Direct 'filePath' overwrite in app:exportBackup is restricted to HostInternal.");
                    }

                    if (string.IsNullOrWhiteSpace(filePath))
                    {
                        return InvalidPayload(envelope, "app:exportBackup 'filePath' cannot be empty.");
                    }

                    PathValidationResult validation = FilePathValidator.ValidateLocalPath(filePath);
                    if (!validation.IsValid)
                    {
                        return BridgeResponse.Failure(envelope.Id, envelope.Type, "forbidden_path", validation.RejectionReason ?? "Invalid backup path.");
                    }

                    string json = await RunWithDbGateAsync(
                        () => _backupService.ExportJsonAsync(cancellationToken),
                        cancellationToken).ConfigureAwait(false);
                    await File.WriteAllTextAsync(validation.CanonicalPath, json, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
                    return BridgeResponse.Success(envelope.Id, envelope.Type, new { savedPath = validation.CanonicalPath, json });
                }

                if (_systemWindowActions is null)
                {
                    return ServiceUnavailable(envelope, nameof(ISystemWindowActions));
                }

                string exportedJson = await RunWithDbGateAsync(
                    () => _backupService.ExportJsonAsync(cancellationToken),
                    cancellationToken).ConfigureAwait(false);
                string? savedPath = await _systemWindowActions.SaveBackupExportAsync(exportedJson, cancellationToken).ConfigureAwait(false);
                if (source == CommandSource.HostInternal)
                {
                    return BridgeResponse.Success(envelope.Id, envelope.Type, new { savedPath, json = exportedJson });
                }

                return BridgeResponse.Success(envelope.Id, envelope.Type, new { savedPath, cancelled = string.IsNullOrWhiteSpace(savedPath) });
            }

            case "app:importBackup":
            {
                if (!TryGetOptionalStringStrict(envelope.Payload, "filePath", out string? filePath) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "json", out string? json))
                {
                    return InvalidPayload(envelope, "app:importBackup 'filePath' and 'json' must be strings when provided.");
                }

                bool hasFilePath = HasProperty(envelope.Payload, "filePath") && !HasExplicitNull(envelope.Payload, "filePath");
                if (hasFilePath && source != CommandSource.HostInternal)
                {
                    return UnauthorizedSource(envelope, "Direct 'filePath' read in app:importBackup is restricted to HostInternal.");
                }

                bool inlineJsonSupplied = !string.IsNullOrWhiteSpace(json);
                bool allowShelfItems = source == CommandSource.HostInternal || !inlineJsonSupplied;

                if (!inlineJsonSupplied)
                {
                    if (!hasFilePath)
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
                    else if (string.IsNullOrWhiteSpace(filePath))
                    {
                        return InvalidPayload(envelope, "app:importBackup 'filePath' cannot be empty.");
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

                BackupImportResult importResult = await RunWithDbGateAsync(
                    () => _backupService.ImportJsonAsync(json!, BackupService.DefaultMaxJsonBytes, allowShelfItems, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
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

                if (!TryGetOptionalStringStrict(envelope.Payload, "url", out string? url) ||
                    !BridgeSecurityGuard.IsAllowedExternalLink(url))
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

            case "app:openAppLocation":
            {
                if (_systemWindowActions is null)
                {
                    return ServiceUnavailable(envelope, nameof(ISystemWindowActions));
                }

                if (!TryGetRequiredString(envelope.Payload, "target", out string target) ||
                    (target is not "install" and not "data"))
                {
                    return InvalidPayload(envelope, "app:openAppLocation 'target' must be 'install' or 'data'.");
                }

                AppLocationResult locResult = await _systemWindowActions.OpenAppLocationAsync(target, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, locResult);
            }

            case "app:runUpdate":
            {
                if (_systemWindowActions is null)
                {
                    return ServiceUnavailable(envelope, nameof(ISystemWindowActions));
                }

                AppUpdateLaunchResult updateResult = await _systemWindowActions.RunUpdateAsync(cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, updateResult);
            }

            case "app:getUpdateState":
            {
                if (_appUpdateService is null)
                {
                    return ServiceUnavailable(envelope, nameof(IAppUpdateService));
                }

                AppUpdateStateSnapshot state = await _appUpdateService.GetStateAsync(cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, state);
            }

            case "app:checkUpdate":
            {
                if (_appUpdateService is null)
                {
                    return ServiceUnavailable(envelope, nameof(IAppUpdateService));
                }

                bool manual = true;
                if (envelope.Payload.TryGetProperty("manual", out JsonElement manualEl) &&
                    manualEl.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    manual = manualEl.GetBoolean();
                }

                AppUpdateStateSnapshot state = await _appUpdateService.CheckForUpdatesAsync(manual, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, state);
            }

            case "app:installUpdate":
            {
                if (_appUpdateService is null)
                {
                    return ServiceUnavailable(envelope, nameof(IAppUpdateService));
                }

                AppUpdateStateSnapshot state = await _appUpdateService.DownloadAndInstallAsync(cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, state);
            }

            case "app:deferUpdate":
            {
                if (_appUpdateService is null)
                {
                    return ServiceUnavailable(envelope, nameof(IAppUpdateService));
                }

                if (!TryGetOptionalStringStrict(envelope.Payload, "version", out string? version))
                {
                    return InvalidPayload(envelope, "app:deferUpdate 'version' must be a string when provided.");
                }

                int deferHours = 24;
                if (envelope.Payload.TryGetProperty("deferHours", out JsonElement hoursEl) &&
                    hoursEl.TryGetInt32(out int parsedHours))
                {
                    deferHours = Math.Clamp(parsedHours, 1, 168);
                }

                AppUpdateStateSnapshot state = await _appUpdateService.DeferUpdateAsync(version, deferHours, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, state);
            }

            default:
                return InvalidPayload(envelope, "Unsupported app command.");
        }
    }

    private static BridgeResponse InvalidPayload(BridgeEnvelope envelope, string message) =>
        BridgeResponse.Failure(envelope.Id, envelope.Type, "invalid_payload", message);

    private static BridgeResponse UnauthorizedSource(BridgeEnvelope envelope, string message) =>
        BridgeResponse.Failure(envelope.Id, envelope.Type, "unauthorized_source", message);

    private static BridgeResponse ServiceUnavailable(BridgeEnvelope envelope, string serviceName) =>
        BridgeResponse.Failure(envelope.Id, envelope.Type, "service_unavailable", $"Required host service '{serviceName}' is not registered.");

    private static bool HasProperty(JsonElement obj, string property) =>
        obj.TryGetProperty(property, out _);

    private static bool HasExplicitNull(JsonElement obj, string property) =>
        obj.TryGetProperty(property, out JsonElement elem) && elem.ValueKind == JsonValueKind.Null;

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

    private static bool TryGetOptionalStringStrict(JsonElement obj, string property, out string? value)
    {
        value = null;
        if (!obj.TryGetProperty(property, out JsonElement elem) || elem.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (elem.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = elem.GetString();
        return true;
    }

    private static bool TryGetPositiveInt64(JsonElement obj, string property, out long value)
    {
        value = 0;
        return obj.TryGetProperty(property, out JsonElement elem) &&
               elem.ValueKind == JsonValueKind.Number &&
               elem.TryGetInt64(out value) &&
               value > 0;
    }

    private static bool TryGetOptionalPositiveInt64Strict(JsonElement obj, string property, out long? value)
    {
        value = null;
        if (!obj.TryGetProperty(property, out JsonElement elem) || elem.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (elem.ValueKind != JsonValueKind.Number || !elem.TryGetInt64(out long parsed) || parsed <= 0)
        {
            return false;
        }

        value = parsed;
        return true;
    }

    private static bool TryGetInt32(JsonElement obj, string property, out int value)
    {
        value = 0;
        return obj.TryGetProperty(property, out JsonElement elem) &&
               elem.ValueKind == JsonValueKind.Number &&
               elem.TryGetInt32(out value);
    }

    private static bool TryGetOptionalInt32Strict(JsonElement obj, string property, out int? value)
    {
        value = null;
        if (!obj.TryGetProperty(property, out JsonElement elem) || elem.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (elem.ValueKind != JsonValueKind.Number || !elem.TryGetInt32(out int parsed))
        {
            return false;
        }

        value = parsed;
        return true;
    }

    private static bool TryGetDouble(JsonElement obj, string property, out double value)
    {
        value = 0;
        return obj.TryGetProperty(property, out JsonElement elem) &&
               elem.ValueKind == JsonValueKind.Number &&
               elem.TryGetDouble(out value) &&
               double.IsFinite(value);
    }

    private static bool TryGetOptionalNonNegativeDoubleStrict(JsonElement obj, string property, out double? value)
    {
        value = null;
        if (!obj.TryGetProperty(property, out JsonElement elem) || elem.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (elem.ValueKind != JsonValueKind.Number ||
            !elem.TryGetDouble(out double parsed) ||
            !double.IsFinite(parsed) ||
            parsed < 0)
        {
            return false;
        }

        value = parsed;
        return true;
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

    private static bool TryGetOptionalBoolStrict(JsonElement obj, string property, out bool? value)
    {
        value = null;
        if (!obj.TryGetProperty(property, out JsonElement elem) || elem.ValueKind == JsonValueKind.Null)
        {
            return true;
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

    private static bool TryGetOptionalDateTimeOffsetStrict(JsonElement obj, string property, out DateTimeOffset? value)
    {
        value = null;
        if (!obj.TryGetProperty(property, out JsonElement elem) || elem.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (elem.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        string? raw = elem.GetString();
        if (string.IsNullOrWhiteSpace(raw) ||
            !DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsed))
        {
            return false;
        }

        value = parsed;
        return true;
    }

    private async Task<BridgeResponse> HandleStudioWindowControlAsync(
        BridgeEnvelope envelope,
        CancellationToken cancellationToken)
    {
        if (_studioWindowActions is null)
        {
            return ServiceUnavailable(envelope, nameof(IStudioWindowActions));
        }

        if (!TryGetRequiredString(envelope.Payload, "action", out string action) ||
            action is not ("dragMove" or "minimize" or "toggleMaximize" or "close" or "setTopmost" or "setBackdrop" or "setTheme"))
        {
            return InvalidPayload(envelope, "studio:windowControl requires a valid 'action'.");
        }

        if (!TryGetOptionalStringStrict(envelope.Payload, "value", out string? stringVal) ||
            !TryGetOptionalBoolStrict(envelope.Payload, "enabled", out bool? boolVal))
        {
            return InvalidPayload(envelope, "studio:windowControl contains invalid option types.");
        }

        await _studioWindowActions.ApplyWindowControlAsync(action, stringVal, boolVal, cancellationToken).ConfigureAwait(false);
        return BridgeResponse.Success(envelope.Id, envelope.Type);
    }

    private async Task<BridgeResponse> HandleAiCommandAsync(
        BridgeEnvelope envelope,
        CommandSource source,
        CancellationToken cancellationToken)
    {
        if (_aiHostService is null)
        {
            return ServiceUnavailable(envelope, nameof(IAiHostService));
        }

        switch (envelope.Type)
        {
            case "ai:sendPrompt" or "ai:translate":
            {
                string defaultMode = envelope.Type == "ai:translate" ? "translate" : "chat";
                if (!TryGetOptionalStringStrict(envelope.Payload, "requestId", out string? requestId) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "sessionId", out string? sessionId) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "mode", out string? modeOpt) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "prompt", out string? promptOpt) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "text", out string? textAliasOpt) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "snipId", out string? snipId) ||
                    !TryGetOptionalBoolStrict(envelope.Payload, "webSearch", out bool? webSearchOpt) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "sourceLanguage", out string? sourceLang) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "targetLanguage", out string? targetLang) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "tone", out string? tone) ||
                    !TryGetOptionalBoolStrict(envelope.Payload, "includeNuance", out bool? includeNuanceOpt) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "formatPreset", out string? formatPreset) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "callerWindow", out string? callerWindow))
                {
                    return InvalidPayload(envelope, $"{envelope.Type} contains invalid payload field types.");
                }

                string effectivePrompt = promptOpt ?? textAliasOpt ?? string.Empty;
                if (string.IsNullOrWhiteSpace(effectivePrompt) && string.IsNullOrWhiteSpace(snipId))
                {
                    return InvalidPayload(envelope, $"{envelope.Type} requires non-empty 'prompt' or 'snipId'.");
                }

                string normalizedMode = (modeOpt ?? defaultMode) is "chat" or "translate" or "document"
                    ? (modeOpt ?? defaultMode)
                    : defaultMode;
                string effectiveReqId = string.IsNullOrWhiteSpace(requestId) ? Guid.NewGuid().ToString("N") : requestId.Trim();

                var req = new AiPromptDispatchRequest(
                    effectiveReqId,
                    string.IsNullOrWhiteSpace(sessionId) ? null : sessionId.Trim(),
                    normalizedMode,
                    effectivePrompt,
                    string.IsNullOrWhiteSpace(snipId) ? null : snipId.Trim(),
                    webSearchOpt ?? false,
                    sourceLang,
                    targetLang,
                    tone,
                    includeNuanceOpt ?? false,
                    formatPreset,
                    callerWindow);

                object started = await _aiHostService.StartPromptAsync(req, source, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, started);
            }

            case "ai:promoteToStudio":
            {
                if (!TryGetOptionalStringStrict(envelope.Payload, "mode", out string? modeOpt) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "prompt", out string? promptOpt) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "response", out string? responseOpt) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "title", out string? titleOpt) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "providerId", out string? providerIdOpt) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "modelName", out string? modelNameOpt))
                {
                    return InvalidPayload(envelope, "ai:promoteToStudio contains invalid field types.");
                }

                List<AiCitation> citations = [];
                if (envelope.Payload.TryGetProperty("citations", out JsonElement citesEl) && citesEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement item in citesEl.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.Object &&
                            TryGetOptionalStringStrict(item, "title", out string? ct) &&
                            TryGetRequiredString(item, "url", out string cu) &&
                            BridgeSecurityGuard.IsAllowedExternalLink(cu))
                        {
                            citations.Add(new AiCitation(ct ?? cu, cu));
                        }
                    }
                }

                List<AiProposedAction> actions = [];
                if (envelope.Payload.TryGetProperty("proposedActions", out JsonElement actionsEl) && actionsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement item in actionsEl.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.Object &&
                            TryGetRequiredString(item, "kind", out string kind) &&
                            TryGetRequiredString(item, "label", out string label))
                        {
                            Dictionary<string, string> p = new(StringComparer.OrdinalIgnoreCase);
                            if (item.TryGetProperty("params", out JsonElement pEl) && pEl.ValueKind == JsonValueKind.Object)
                            {
                                foreach (JsonProperty prop in pEl.EnumerateObject())
                                {
                                    if (prop.Value.ValueKind == JsonValueKind.String)
                                    {
                                        p[prop.Name] = prop.Value.GetString() ?? string.Empty;
                                    }
                                }
                            }

                            actions.Add(new AiProposedAction(kind, label, p));
                        }
                    }
                }

                string? newSessionId = await _aiHostService.PromoteToStudioAsync(
                    new AiPromoteRequest(
                        modeOpt ?? "chat",
                        promptOpt ?? string.Empty,
                        responseOpt ?? string.Empty,
                        titleOpt,
                        citations,
                        actions,
                        providerIdOpt,
                        modelNameOpt),
                    cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, new { sessionId = newSessionId });
            }

            case "ai:cancelRequest":
            {
                if (!TryGetRequiredString(envelope.Payload, "requestId", out string reqId))
                {
                    return InvalidPayload(envelope, "ai:cancelRequest requires 'requestId'.");
                }

                await _aiHostService.CancelRequestAsync(reqId.Trim(), cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, new { requestId = reqId.Trim() });
            }

            case "ai:captureSnip":
            {
                if (!TryGetOptionalStringStrict(envelope.Payload, "callerWindow", out string? caller))
                {
                    return InvalidPayload(envelope, "ai:captureSnip 'callerWindow' must be a string.");
                }

                AiSnipCaptureResult snip = await _aiHostService.CaptureSnipAsync(caller ?? "island", cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, snip);
            }

            case "ai:listSessions":
                return BridgeResponse.Success(
                    envelope.Id,
                    envelope.Type,
                    await _aiHostService.ListSessionsAsync(cancellationToken).ConfigureAwait(false));

            case "ai:getSession":
            {
                if (!TryGetRequiredString(envelope.Payload, "sessionId", out string sessionId))
                {
                    return InvalidPayload(envelope, "ai:getSession requires 'sessionId'.");
                }

                AiSessionDetail? detail = await _aiHostService.GetSessionAsync(sessionId.Trim(), cancellationToken).ConfigureAwait(false);
                return detail is null
                    ? BridgeResponse.Failure(envelope.Id, envelope.Type, "not_found", $"AI session '{sessionId}' was not found.")
                    : BridgeResponse.Success(envelope.Id, envelope.Type, detail);
            }

            case "ai:deleteSession":
            {
                if (!TryGetRequiredString(envelope.Payload, "sessionId", out string sessionId))
                {
                    return InvalidPayload(envelope, "ai:deleteSession requires 'sessionId'.");
                }

                bool deleted = await _aiHostService.DeleteSessionAsync(sessionId.Trim(), cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, new { deleted });
            }

            case "ai:renameSession":
            {
                if (!TryGetRequiredString(envelope.Payload, "sessionId", out string sessionId) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "title", out string? title) ||
                    !TryGetOptionalBoolStrict(envelope.Payload, "pinned", out bool? pinned))
                {
                    return InvalidPayload(envelope, "ai:renameSession requires valid 'sessionId' and optional 'title'/'pinned'.");
                }

                AiSessionSummary? updated = await _aiHostService.RenameSessionAsync(sessionId.Trim(), title, pinned, cancellationToken).ConfigureAwait(false);
                return updated is null
                    ? BridgeResponse.Failure(envelope.Id, envelope.Type, "not_found", $"AI session '{sessionId}' was not found.")
                    : BridgeResponse.Success(envelope.Id, envelope.Type, updated);
            }

            case "ai:exportDocument":
            {
                if (!TryGetRequiredString(envelope.Payload, "format", out string format) ||
                    (format is not ("pdf" or "docx" or "xlsx" or "srt")) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "title", out string? title) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "content", out string? content))
                {
                    return InvalidPayload(envelope, "ai:exportDocument requires 'format' ('pdf'|'docx'|'xlsx'|'srt') and string 'title'/'content'.");
                }

                List<AiCitation> citations = [];
                if (envelope.Payload.TryGetProperty("citations", out JsonElement citesEl) && citesEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement item in citesEl.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.Object &&
                            TryGetOptionalStringStrict(item, "title", out string? ct) &&
                            TryGetRequiredString(item, "url", out string cu) &&
                            BridgeSecurityGuard.IsAllowedExternalLink(cu))
                        {
                            citations.Add(new AiCitation(ct ?? cu, cu));
                        }
                    }
                }

                List<AiExportSheet> sheets = [];
                if (envelope.Payload.TryGetProperty("sheets", out JsonElement sheetsEl) && sheetsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement sheetEl in sheetsEl.EnumerateArray())
                    {
                        if (sheetEl.ValueKind != JsonValueKind.Object)
                        {
                            continue;
                        }

                        TryGetOptionalStringStrict(sheetEl, "name", out string? sheetName);
                        List<string> headers = [];
                        if (sheetEl.TryGetProperty("headers", out JsonElement hdrEl) && hdrEl.ValueKind == JsonValueKind.Array)
                        {
                            foreach (JsonElement h in hdrEl.EnumerateArray())
                            {
                                headers.Add(h.ValueKind == JsonValueKind.String ? (h.GetString() ?? string.Empty) : h.ToString());
                            }
                        }

                        List<IReadOnlyList<string>> rows = [];
                        if (sheetEl.TryGetProperty("rows", out JsonElement rowsEl) && rowsEl.ValueKind == JsonValueKind.Array)
                        {
                            foreach (JsonElement rowEl in rowsEl.EnumerateArray())
                            {
                                if (rowEl.ValueKind != JsonValueKind.Array)
                                {
                                    continue;
                                }

                                List<string> row = [];
                                foreach (JsonElement cell in rowEl.EnumerateArray())
                                {
                                    row.Add(cell.ValueKind == JsonValueKind.String ? (cell.GetString() ?? string.Empty) : cell.ToString());
                                }

                                rows.Add(row);
                            }
                        }

                        sheets.Add(new AiExportSheet(sheetName ?? "Sheet", headers, rows));
                    }
                }

                AiExportResult exportResult = await _aiHostService.ExportDocumentAsync(
                    new AiExportDocumentRequest(
                        format,
                        string.IsNullOrWhiteSpace(title) ? "MyPartner Document" : title.Trim(),
                        content ?? string.Empty,
                        citations,
                        sheets),
                    cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, exportResult);
            }

            case "ai:getProviderStatus":
                return BridgeResponse.Success(
                    envelope.Id,
                    envelope.Type,
                    await _aiHostService.GetProviderStatusAsync(cancellationToken).ConfigureAwait(false));

            case "ai:listOllamaModels":
                return BridgeResponse.Success(
                    envelope.Id,
                    envelope.Type,
                    await _aiHostService.ListOllamaModelsAsync(cancellationToken).ConfigureAwait(false));

            case "ai:listProviderModels":
            {
                if (!TryGetRequiredString(envelope.Payload, "providerId", out string providerId) ||
                    providerId is not ("gemini" or "openaiCompat" or "ollama"))
                {
                    return InvalidPayload(envelope, "ai:listProviderModels requires 'providerId' ('gemini'|'openaiCompat'|'ollama').");
                }

                return BridgeResponse.Success(
                    envelope.Id,
                    envelope.Type,
                    await _aiHostService.ListProviderModelsAsync(providerId, cancellationToken).ConfigureAwait(false));
            }

            case "ai:saveProviderSecret":
            {
                if (!TryGetRequiredString(envelope.Payload, "providerId", out string providerId) ||
                    !TryGetRequiredString(envelope.Payload, "apiKey", out string apiKey))
                {
                    return InvalidPayload(envelope, "ai:saveProviderSecret requires 'providerId' and non-empty 'apiKey'.");
                }

                AiProviderSecretInfo info = await _aiHostService.SaveProviderSecretAsync(providerId, apiKey, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, info);
            }

            case "ai:deleteProviderSecret":
            {
                if (!TryGetRequiredString(envelope.Payload, "providerId", out string providerId))
                {
                    return InvalidPayload(envelope, "ai:deleteProviderSecret requires 'providerId'.");
                }

                bool deleted = await _aiHostService.DeleteProviderSecretAsync(providerId, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, new { deleted, providerId });
            }

            case "ai:testProviderConnection":
            {
                if (!TryGetRequiredString(envelope.Payload, "providerId", out string providerId))
                {
                    return InvalidPayload(envelope, "ai:testProviderConnection requires 'providerId'.");
                }

                object testResult = await _aiHostService.TestProviderConnectionAsync(providerId, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, testResult);
            }

            default:
                return InvalidPayload(envelope, "Unsupported AI command.");
        }
    }

    private async Task<BridgeResponse> HandleWeatherCommandAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        if (_weatherHostService is null)
        {
            return ServiceUnavailable(envelope, nameof(IWeatherHostService));
        }

        switch (envelope.Type)
        {
            case "weather:get":
            {
                if (!TryGetOptionalBoolStrict(envelope.Payload, "forceRefresh", out bool? forceRefresh))
                {
                    return InvalidPayload(envelope, "weather:get 'forceRefresh' must be a boolean.");
                }

                WeatherSnapshot snapshot = await _weatherHostService
                    .GetWeatherAsync(forceRefresh ?? false, cancellationToken)
                    .ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, snapshot);
            }

            case "weather:searchCities":
            {
                if (!TryGetRequiredString(envelope.Payload, "query", out string query))
                {
                    return InvalidPayload(envelope, "weather:searchCities requires non-empty 'query'.");
                }

                IReadOnlyList<WeatherLocation> cities = await _weatherHostService
                    .SearchLocationsAsync(query, cancellationToken)
                    .ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, cities);
            }

            case "weather:setLocation":
            {
                if (!TryGetOptionalStringStrict(envelope.Payload, "mode", out string? mode))
                {
                    return InvalidPayload(envelope, "weather:setLocation 'mode' must be a string.");
                }

                if (string.Equals(mode, "auto", StringComparison.OrdinalIgnoreCase))
                {
                    WeatherSnapshot autoSnap = await _weatherHostService
                        .SetLocationAsync(null, cancellationToken)
                        .ConfigureAwait(false);
                    return BridgeResponse.Success(envelope.Id, envelope.Type, autoSnap);
                }

                if (!TryGetRequiredString(envelope.Payload, "city", out string city) ||
                    !TryGetDouble(envelope.Payload, "latitude", out double lat) ||
                    !TryGetDouble(envelope.Payload, "longitude", out double lon) ||
                    lat is < -90 or > 90 ||
                    lon is < -180 or > 180 ||
                    !TryGetOptionalStringStrict(envelope.Payload, "region", out string? region) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "country", out string? country) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "timezone", out string? tz))
                {
                    return InvalidPayload(envelope, "weather:setLocation requires valid 'city', 'latitude', and 'longitude'.");
                }

                var loc = new WeatherLocation(
                    city,
                    region ?? string.Empty,
                    country ?? string.Empty,
                    lat,
                    lon,
                    string.IsNullOrWhiteSpace(tz) ? "auto" : tz.Trim(),
                    IsAutoDetected: false);

                WeatherSnapshot customSnap = await _weatherHostService
                    .SetLocationAsync(loc, cancellationToken)
                    .ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, customSnap);
            }

            default:
                return InvalidPayload(envelope, "Unsupported weather command.");
        }
    }

    private async Task<BridgeResponse> HandleNotebookCommandAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        if (_notebookHostService is null)
        {
            return ServiceUnavailable(envelope, nameof(INotebookHostService));
        }

        switch (envelope.Type)
        {
            case "notebook:list":
                return BridgeResponse.Success(
                    envelope.Id,
                    envelope.Type,
                    await _notebookHostService.ListNotebooksAsync(cancellationToken).ConfigureAwait(false));

            case "notebook:get":
            {
                if (!TryGetRequiredString(envelope.Payload, "notebookId", out string notebookId))
                {
                    return InvalidPayload(envelope, "notebook:get requires 'notebookId'.");
                }

                NotebookDetail? detail = await _notebookHostService.GetNotebookDetailAsync(notebookId, cancellationToken).ConfigureAwait(false);
                return detail is not null
                    ? BridgeResponse.Success(envelope.Id, envelope.Type, detail)
                    : BridgeResponse.Failure(envelope.Id, envelope.Type, "not_found", $"Notebook '{notebookId}' not found.");
            }

            case "notebook:create":
            {
                if (!TryGetOptionalStringStrict(envelope.Payload, "title", out string? title) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "emoji", out string? emoji) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "colorAccent", out string? colorAccent))
                {
                    return InvalidPayload(envelope, "notebook:create contains invalid fields.");
                }

                NotebookSummary created = await _notebookHostService
                    .CreateNotebookAsync(title ?? "Notebook baru", emoji, colorAccent, cancellationToken)
                    .ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, created);
            }

            case "notebook:update":
            {
                if (!TryGetRequiredString(envelope.Payload, "notebookId", out string notebookId) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "title", out string? title) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "emoji", out string? emoji) ||
                    !TryGetOptionalBoolStrict(envelope.Payload, "clearCover", out bool? clearCover) ||
                    !TryGetOptionalBoolStrict(envelope.Payload, "pinned", out bool? pinned))
                {
                    return InvalidPayload(envelope, "notebook:update contains invalid fields.");
                }

                NotebookSummary? updated = await _notebookHostService
                    .UpdateNotebookAsync(notebookId, title, emoji, clearCover ?? false, pinned, cancellationToken)
                    .ConfigureAwait(false);
                return updated is not null
                    ? BridgeResponse.Success(envelope.Id, envelope.Type, updated)
                    : BridgeResponse.Failure(envelope.Id, envelope.Type, "not_found", $"Notebook '{notebookId}' not found.");
            }

            case "notebook:delete":
            {
                if (!TryGetRequiredString(envelope.Payload, "notebookId", out string notebookId))
                {
                    return InvalidPayload(envelope, "notebook:delete requires 'notebookId'.");
                }

                bool deleted = await _notebookHostService.DeleteNotebookAsync(notebookId, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, new { deleted });
            }

            case "notebook:pickFiles":
            {
                if (!TryGetRequiredString(envelope.Payload, "notebookId", out string notebookId))
                {
                    return InvalidPayload(envelope, "notebook:pickFiles requires 'notebookId'.");
                }

                IReadOnlyList<NotebookSourceRecord> added = await _notebookHostService
                    .PickAndAddFilesAsync(notebookId, cancellationToken)
                    .ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, added);
            }

            case "notebook:addNote":
            {
                if (!TryGetRequiredString(envelope.Payload, "notebookId", out string notebookId) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "title", out string? title) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "content", out string? content))
                {
                    return InvalidPayload(envelope, "notebook:addNote contains invalid fields.");
                }

                NotebookSourceRecord note = await _notebookHostService
                    .AddNoteSourceAsync(notebookId, title ?? "Catatan", content ?? string.Empty, cancellationToken)
                    .ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, note);
            }

            case "notebook:updateNote":
            {
                if (!TryGetRequiredString(envelope.Payload, "sourceId", out string sourceId) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "title", out string? title) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "content", out string? content))
                {
                    return InvalidPayload(envelope, "notebook:updateNote contains invalid fields.");
                }

                NotebookSourceRecord? updated = await _notebookHostService
                    .UpdateNoteSourceAsync(sourceId, title, content, cancellationToken)
                    .ConfigureAwait(false);
                return updated is not null
                    ? BridgeResponse.Success(envelope.Id, envelope.Type, updated)
                    : BridgeResponse.Failure(envelope.Id, envelope.Type, "not_found", $"Note source '{sourceId}' not found.");
            }

            case "notebook:addLink":
            {
                if (!TryGetRequiredString(envelope.Payload, "notebookId", out string notebookId) ||
                    !TryGetRequiredString(envelope.Payload, "url", out string url) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "title", out string? title))
                {
                    return InvalidPayload(envelope, "notebook:addLink requires 'notebookId' and valid 'url'.");
                }

                NotebookSourceRecord link = await _notebookHostService
                    .AddLinkSourceAsync(notebookId, title ?? url, url, cancellationToken)
                    .ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, link);
            }

            case "notebook:deleteSource":
            {
                if (!TryGetRequiredString(envelope.Payload, "sourceId", out string sourceId))
                {
                    return InvalidPayload(envelope, "notebook:deleteSource requires 'sourceId'.");
                }

                bool deleted = await _notebookHostService.DeleteSourceAsync(sourceId, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, new { deleted });
            }

            case "notebook:openSource":
            {
                if (!TryGetRequiredString(envelope.Payload, "sourceId", out string sourceId))
                {
                    return InvalidPayload(envelope, "notebook:openSource requires 'sourceId'.");
                }

                string action = await _notebookHostService.OpenSourceAsync(sourceId, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, new { action });
            }

            case "notebook:revealSource":
            {
                if (!TryGetRequiredString(envelope.Payload, "sourceId", out string sourceId))
                {
                    return InvalidPayload(envelope, "notebook:revealSource requires 'sourceId'.");
                }

                await _notebookHostService.RevealSourceAsync(sourceId, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type);
            }

            case "notebook:pickCover":
            {
                if (!TryGetRequiredString(envelope.Payload, "notebookId", out string notebookId))
                {
                    return InvalidPayload(envelope, "notebook:pickCover requires 'notebookId'.");
                }

                NotebookSummary? updated = await _notebookHostService.PickCoverImageAsync(notebookId, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, updated);
            }

            case "notebook:readPreview":
            {
                if (!TryGetRequiredString(envelope.Payload, "sourceId", out string sourceId))
                {
                    return InvalidPayload(envelope, "notebook:readPreview requires 'sourceId'.");
                }

                NotebookFilePreview preview = await _notebookHostService.ReadPreviewAsync(sourceId, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, preview);
            }

            default:
                return InvalidPayload(envelope, "Unsupported notebook command.");
        }
    }

    private async Task<BridgeResponse> HandleCaptionCommandAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        if (_liveCaptionService is null)
        {
            return ServiceUnavailable(envelope, nameof(ILiveCaptionService));
        }

        switch (envelope.Type)
        {
            case "captions:getState":
                return BridgeResponse.Success(
                    envelope.Id,
                    envelope.Type,
                    await _liveCaptionService.GetStateAsync(cancellationToken).ConfigureAwait(false));

            case "captions:start":
                return BridgeResponse.Success(
                    envelope.Id,
                    envelope.Type,
                    await _liveCaptionService.StartAsync(cancellationToken).ConfigureAwait(false));

            case "captions:stop":
                return BridgeResponse.Success(
                    envelope.Id,
                    envelope.Type,
                    await _liveCaptionService.StopAsync(cancellationToken).ConfigureAwait(false));

            case "captions:updateConfig":
            {
                if (!envelope.Payload.TryGetProperty("config", out JsonElement cfgElem) ||
                    cfgElem.ValueKind != JsonValueKind.Object)
                {
                    return InvalidPayload(envelope, "captions:updateConfig requires a 'config' JSON object.");
                }

                CaptionConfig? parsed = JsonSerializer.Deserialize<CaptionConfig>(
                    cfgElem.GetRawText(),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (parsed is null)
                {
                    return InvalidPayload(envelope, "Unable to parse caption configuration.");
                }

                CaptionStatusSnapshot snapshot = await _liveCaptionService
                    .UpdateConfigAsync(parsed.Normalize(), cancellationToken)
                    .ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, snapshot);
            }

            case "captions:downloadModel":
            {
                if (!TryGetRequiredString(envelope.Payload, "modelId", out string modelId))
                {
                    return InvalidPayload(envelope, "captions:downloadModel requires 'modelId'.");
                }

                CaptionStatusSnapshot snapshot = await _liveCaptionService
                    .DownloadModelAsync(modelId, cancellationToken)
                    .ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, snapshot);
            }

            case "captions:deleteModel":
            {
                if (!TryGetRequiredString(envelope.Payload, "modelId", out string modelId))
                {
                    return InvalidPayload(envelope, "captions:deleteModel requires 'modelId'.");
                }

                CaptionStatusSnapshot snapshot = await _liveCaptionService
                    .DeleteModelAsync(modelId, cancellationToken)
                    .ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, snapshot);
            }

            case "captions:saveApiKey":
            {
                if (!TryGetRequiredString(envelope.Payload, "provider", out string provider) ||
                    !TryGetOptionalStringStrict(envelope.Payload, "apiKey", out string? apiKey))
                {
                    return InvalidPayload(envelope, "captions:saveApiKey requires 'provider'.");
                }

                string normalizedProvider = provider.Trim().ToLowerInvariant();
                if (normalizedProvider is not ("groq" or "deepgram"))
                {
                    return InvalidPayload(envelope, "captions:saveApiKey 'provider' must be 'groq' or 'deepgram'.");
                }

                CaptionStatusSnapshot snapshot = await _liveCaptionService
                    .SaveApiKeyAsync(normalizedProvider, apiKey ?? string.Empty, cancellationToken)
                    .ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, snapshot);
            }

            case "captions:clearHistory":
                return BridgeResponse.Success(
                    envelope.Id,
                    envelope.Type,
                    await _liveCaptionService.ClearHistoryAsync(cancellationToken).ConfigureAwait(false));

            case "captions:sendTest":
                return BridgeResponse.Success(
                    envelope.Id,
                    envelope.Type,
                    await _liveCaptionService.SendTestCaptionAsync(cancellationToken).ConfigureAwait(false));

            default:
                return InvalidPayload(envelope, "Unsupported caption command.");
        }
    }

    private async Task<BridgeResponse> HandleAlarmCommandAsync(BridgeEnvelope envelope, CancellationToken cancellationToken)
    {
        if (_alarmActions is null)
        {
            return ServiceUnavailable(envelope, nameof(IAlarmActions));
        }

        if (!TryGetPositiveInt64(envelope.Payload, "alarmId", out long alarmId))
        {
            return InvalidPayload(envelope, "Missing valid positive 'alarmId'.");
        }

        switch (envelope.Type)
        {
            case "alarm:snooze":
            {
                if (!TryGetOptionalInt32Strict(envelope.Payload, "snoozeMinutes", out int? snoozeMinutesOpt))
                {
                    return InvalidPayload(envelope, "Alarm snooze 'snoozeMinutes' must be an integer between 1 and 60.");
                }

                int snoozeMinutes = snoozeMinutesOpt ?? 5;
                if (snoozeMinutes is < 1 or > 60)
                {
                    return InvalidPayload(envelope, "Alarm snooze 'snoozeMinutes' must be between 1 and 60.");
                }

                await _alarmActions.SnoozeAlarmAsync(alarmId, snoozeMinutes, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, new { alarmId, snoozeMinutes });
            }
            case "alarm:dismiss":
            {
                await _alarmActions.DismissAlarmAsync(alarmId, cancellationToken).ConfigureAwait(false);
                return BridgeResponse.Success(envelope.Id, envelope.Type, new { alarmId });
            }
            default:
                return InvalidPayload(envelope, "Unsupported alarm command.");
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
                    // Gate was disposed concurrently during shutdown.
                }
            }
        }
    }
}
