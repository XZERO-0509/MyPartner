using System.Text.Json;
using MyPartner.Core.Ai;
using MyPartner.Core.Captions;
using MyPartner.Core.Island;
using MyPartner.Core.Repositories;
using MyPartner.Core.Security;
using MyPartner.Core.Updates;
using MyPartner.Core.Weather;

namespace MyPartner.Core.Bridge;

/// <summary>
/// Identifies the origin of a command entering <see cref="HostCommandDispatcher"/>.
/// </summary>
public enum CommandSource
{
    WebViewUi,
    HostInternal,
    Phase2Assistant,
}

/// <summary>
/// Typed <c>WebMessage</c> JSON envelope defined by spec §7.2: <c>{ id?, type, payload }</c>.
/// </summary>
public sealed record BridgeEnvelope(
    string? Id,
    string Type,
    JsonElement Payload)
{
    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        MaxDepth = 32,
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
    };

    /// <summary>
    /// Parses a raw JSON message into a <see cref="BridgeEnvelope"/> with bounded depth and strict object validation.
    /// </summary>
    public static bool TryParse(string? json, out BridgeEnvelope? envelope, out string? error)
    {
        envelope = null;
        error = null;

        if (string.IsNullOrWhiteSpace(json))
        {
            error = "Message payload cannot be empty.";
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(json, ParseOptions);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "Bridge envelope root must be a JSON object.";
                return false;
            }

            if (!root.TryGetProperty("type", out JsonElement typeElement) ||
                typeElement.ValueKind != JsonValueKind.String)
            {
                error = "Bridge envelope must include a string 'type' field.";
                return false;
            }

            string? type = typeElement.GetString();
            if (string.IsNullOrWhiteSpace(type))
            {
                error = "Bridge envelope 'type' cannot be empty.";
                return false;
            }

            string? id = null;
            if (root.TryGetProperty("id", out JsonElement idElement) &&
                idElement.ValueKind != JsonValueKind.Null &&
                idElement.ValueKind != JsonValueKind.Undefined)
            {
                if (idElement.ValueKind != JsonValueKind.String)
                {
                    error = "Bridge envelope 'id' must be a string when present.";
                    return false;
                }

                id = idElement.GetString();
            }

            JsonElement payload;
            if (root.TryGetProperty("payload", out JsonElement payloadElement) &&
                payloadElement.ValueKind != JsonValueKind.Null &&
                payloadElement.ValueKind != JsonValueKind.Undefined)
            {
                if (payloadElement.ValueKind != JsonValueKind.Object)
                {
                    error = "Bridge envelope 'payload' must be a JSON object.";
                    return false;
                }

                payload = payloadElement.Clone();
            }
            else
            {
                using JsonDocument emptyDoc = JsonDocument.Parse("{}");
                payload = emptyDoc.RootElement.Clone();
            }

            envelope = new BridgeEnvelope(id, type, payload);
            return true;
        }
        catch (JsonException ex)
        {
            error = $"Invalid JSON envelope: {ex.Message}";
            return false;
        }
    }
}

/// <summary>
/// Typed response returned by <see cref="HostCommandDispatcher.DispatchAsync"/>.
/// </summary>
public sealed record BridgeResponse(
    string? Id,
    string Type,
    bool Ok,
    object? Data = null,
    string? ErrorCode = null,
    string? ErrorMessage = null)
{
    public static BridgeResponse Success(string? id, string type, object? data = null) =>
        new(id, type, true, data);

    public static BridgeResponse Failure(string? id, string type, string errorCode, string errorMessage) =>
        new(id, type, false, null, errorCode, errorMessage);
}

/// <summary>
/// Native media session transport controls (SMTC in Phase 1 Host).
/// </summary>
public interface IMediaControlService
{
    Task PlayPauseAsync(CancellationToken cancellationToken = default);
    Task NextAsync(CancellationToken cancellationToken = default);
    Task PreviousAsync(CancellationToken cancellationToken = default);
    Task SeekAsync(double positionSeconds, CancellationToken cancellationToken = default);
}

public sealed record AudioOutputDeviceInfo(
    string Id,
    string Name,
    bool IsDefault,
    string Kind);

public sealed record AppAudioSessionInfo(
    string SessionId,
    int ProcessId,
    string DisplayName,
    string ProcessName,
    int VolumePercent,
    bool IsMuted,
    bool IsActive,
    string AccentColor);

public sealed record LanShareStatus(
    bool Active,
    string? ShareId,
    string? FileName,
    long FileSize,
    string? Url,
    string? LanIp,
    int Port,
    DateTimeOffset? ExpiresAtUtc,
    int MaxDownloads,
    int DownloadsUsed,
    int QrSize,
    string? QrModules)
{
    public static LanShareStatus Inactive { get; } = new(
        Active: false,
        ShareId: null,
        FileName: null,
        FileSize: 0,
        Url: null,
        LanIp: null,
        Port: 0,
        ExpiresAtUtc: null,
        MaxDownloads: 0,
        DownloadsUsed: 0,
        QrSize: 0,
        QrModules: null);
}

public sealed record QuickSystemActionResult(
    bool Executed,
    string Action,
    string Message,
    bool? DarkModeEnabled = null);

/// <summary>
/// Native system audio endpoint controls (Core Audio in Phase 1 Host).
/// </summary>
public interface IAudioControlService
{
    Task SetVolumeAsync(double normalizedVolume, CancellationToken cancellationToken = default);
    Task ToggleMuteAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AudioOutputDeviceInfo>> ListOutputDevicesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AudioOutputDeviceInfo>>([]);
    Task<bool> SetDefaultOutputDeviceAsync(string deviceId, CancellationToken cancellationToken = default) =>
        Task.FromResult(false);
    Task<IReadOnlyList<AppAudioSessionInfo>> ListAppSessionsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AppAudioSessionInfo>>([]);
    Task<bool> SetAppSessionVolumeAsync(string sessionId, double normalizedVolume, CancellationToken cancellationToken = default) =>
        Task.FromResult(false);
    Task<bool> SetAppSessionMuteAsync(string sessionId, bool muted, CancellationToken cancellationToken = default) =>
        Task.FromResult(false);
}

/// <summary>
/// Ephemeral local Wi-Fi (RFC1918 LAN) file-drop server contract for Send to Phone QR sharing.
/// </summary>
public interface ILocalFileDropService
{
    Task<LanShareStatus> StartShareAsync(FileShelfItem item, CancellationToken cancellationToken = default);
    Task<LanShareStatus> StopShareAsync(CancellationToken cancellationToken = default);
    LanShareStatus GetStatus();
}

/// <summary>
/// Native display brightness controls (WMI / DDC-CI in Phase 1 Host).
/// </summary>
public interface IDisplayBrightnessService
{
    Task SetBrightnessAsync(double normalizedBrightness, CancellationToken cancellationToken = default);
}

/// <summary>
/// Optional capability interface allowing display brightness implementations to report hardware support.
/// </summary>
public interface IDisplayBrightnessCapabilities
{
    bool IsBrightnessSupported { get; }
}

/// <summary>
/// Native File Shelf shell interactions (drag-out, safe open/reveal, file picker).
/// </summary>
public interface IFileShelfActions
{
    Task StartDragOutAsync(FileShelfItem item, CancellationToken cancellationToken = default);
    Task<FileOpenAction> OpenFileAsync(FileShelfItem item, FileOpenAction action, CancellationToken cancellationToken = default);
    Task RevealFileAsync(FileShelfItem item, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> PickFilesAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Native scheduler alarm snooze and dismiss actions.
/// </summary>
public interface IAlarmActions
{
    Task SnoozeAlarmAsync(long alarmId, int snoozeMinutes, CancellationToken cancellationToken = default);
    Task DismissAlarmAsync(long alarmId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Hardened offline PDF &amp; image schedule document scanner returning sanitized event candidates.
/// </summary>
public interface IScheduleDocumentScanner
{
    Task<MyPartner.Core.Calendar.ScheduleScanResult> PickAndScanAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Result of opening the MyPartner installation or local data folder in Windows Explorer.
/// </summary>
public sealed record AppLocationResult(string Target, string Path, bool HasUpdater);

/// <summary>
/// Result of launching the external one-click MyPartner updater script.
/// </summary>
public sealed record AppUpdateLaunchResult(bool Started, string Reason, string? RepoPath);

/// <summary>
/// Native window, clipboard, dialog, startup, and external browser actions.
/// </summary>
public interface ISystemWindowActions
{
    Task SetHitRectsAsync(IReadOnlyList<HitRectDip> rects, CancellationToken cancellationToken = default);
    Task RequestFocusAsync(CancellationToken cancellationToken = default);
    Task ReleaseFocusAsync(CancellationToken cancellationToken = default);
    Task OpenSettingsWindowAsync(CancellationToken cancellationToken = default);
    Task OpenAiStudioAsync(string? initialView = null, string? initialSessionId = null, string? initialText = null, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
    Task<bool> SetStartupAsync(bool enabled, CancellationToken cancellationToken = default);
    Task OpenExternalLinkAsync(Uri url, CancellationToken cancellationToken = default);
    Task CopyClipboardItemAsync(ClipboardEntry entry, byte[]? imageBytes, CancellationToken cancellationToken = default);
    Task<string?> PickIcsFilePathAsync(CancellationToken cancellationToken = default);
    Task<string?> PickBackupImportPathAsync(CancellationToken cancellationToken = default);
    Task<string?> SaveBackupExportAsync(string jsonContent, CancellationToken cancellationToken = default);

    Task<AppLocationResult> OpenAppLocationAsync(string target, CancellationToken cancellationToken = default) =>
        Task.FromResult(new AppLocationResult(target, string.Empty, false));

    Task<AppUpdateLaunchResult> RunUpdateAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new AppUpdateLaunchResult(false, "unsupported", null));

    Task<QuickSystemActionResult> ExecuteQuickSystemActionAsync(string action, CancellationToken cancellationToken = default) =>
        Task.FromResult(new QuickSystemActionResult(false, action, "Unsupported quick system action."));

    Task OpenLyricsStageAsync(CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

/// <summary>
/// Parameters for an AI prompt or contextual translation request dispatched from Island or AI Studio.
/// </summary>
public sealed record AiPromptDispatchRequest(
    string RequestId,
    string? SessionId,
    string Mode,
    string Prompt,
    string? SnipId = null,
    bool WebSearch = false,
    string? SourceLanguage = null,
    string? TargetLanguage = null,
    string? Tone = null,
    bool IncludeNuance = false,
    string? FormatPreset = null,
    string? CallerWindow = null);

/// <summary>
/// Parameters for promoting an ephemeral Quick Overlay result into AI Studio.
/// </summary>
public sealed record AiPromoteRequest(
    string Mode,
    string Prompt,
    string Response,
    string? Title = null,
    IReadOnlyList<AiCitation>? Citations = null,
    IReadOnlyList<AiProposedAction>? ProposedActions = null,
    string? ProviderId = null,
    string? ModelName = null);

/// <summary>
/// Native AI orchestrator, screen-snip, provider status, and export service contract bound into <see cref="HostCommandDispatcher"/>.
/// </summary>
public interface IAiHostService
{
    Task<object> StartPromptAsync(AiPromptDispatchRequest request, CommandSource source, CancellationToken cancellationToken = default);
    Task<string?> PromoteToStudioAsync(AiPromoteRequest request, CancellationToken cancellationToken = default);
    Task CancelRequestAsync(string requestId, CancellationToken cancellationToken = default);
    Task<AiSnipCaptureResult> CaptureSnipAsync(string callerWindow, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AiSessionSummary>> ListSessionsAsync(CancellationToken cancellationToken = default);
    Task<AiSessionDetail?> GetSessionAsync(string sessionId, CancellationToken cancellationToken = default);
    Task<bool> DeleteSessionAsync(string sessionId, CancellationToken cancellationToken = default);
    Task<AiSessionSummary?> RenameSessionAsync(string sessionId, string? title, bool? pinned, CancellationToken cancellationToken = default);
    Task<AiExportResult> ExportDocumentAsync(AiExportDocumentRequest request, CancellationToken cancellationToken = default);
    Task<AiProviderStatusSnapshot> GetProviderStatusAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> ListOllamaModelsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> ListProviderModelsAsync(string providerId, CancellationToken cancellationToken = default);
    Task<AiProviderSecretInfo> SaveProviderSecretAsync(string providerId, string apiKey, CancellationToken cancellationToken = default);
    Task<bool> DeleteProviderSecretAsync(string providerId, CancellationToken cancellationToken = default);
    Task<object> TestProviderConnectionAsync(string providerId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Native frameless glassmorphism MP Workspace window chrome actions.
/// </summary>
public interface IStudioWindowActions
{
    Task ApplyWindowControlAsync(string action, string? stringValue = null, bool? boolValue = null, CancellationToken cancellationToken = default);
}

/// <summary>
/// NotebookLM-style topic notebook &amp; source attachment host service contract.
/// </summary>
public interface INotebookHostService
{
    Task<IReadOnlyList<NotebookSummary>> ListNotebooksAsync(CancellationToken cancellationToken = default);
    Task<NotebookDetail?> GetNotebookDetailAsync(string notebookId, CancellationToken cancellationToken = default);
    Task<NotebookSummary> CreateNotebookAsync(string title, string? emoji = null, string? colorAccent = null, CancellationToken cancellationToken = default);
    Task<NotebookSummary?> UpdateNotebookAsync(string notebookId, string? title = null, string? emoji = null, bool clearCover = false, bool? pinned = null, CancellationToken cancellationToken = default);
    Task<bool> DeleteNotebookAsync(string notebookId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<NotebookSourceRecord>> PickAndAddFilesAsync(string notebookId, CancellationToken cancellationToken = default);
    Task<NotebookSourceRecord> AddNoteSourceAsync(string notebookId, string title, string content, CancellationToken cancellationToken = default);
    Task<NotebookSourceRecord?> UpdateNoteSourceAsync(string sourceId, string? title, string? content, CancellationToken cancellationToken = default);
    Task<NotebookSourceRecord> AddLinkSourceAsync(string notebookId, string title, string url, CancellationToken cancellationToken = default);
    Task<bool> DeleteSourceAsync(string sourceId, CancellationToken cancellationToken = default);
    Task<string> OpenSourceAsync(string sourceId, CancellationToken cancellationToken = default);
    Task RevealSourceAsync(string sourceId, CancellationToken cancellationToken = default);
    Task<NotebookSummary?> PickCoverImageAsync(string notebookId, CancellationToken cancellationToken = default);
    Task<NotebookFilePreview> ReadPreviewAsync(string sourceId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Live Auto-Transcript, Bilingual Auto-Subtitle, and OBS/TikTok Overlay host service contract.
/// </summary>
public interface ILiveCaptionService
{
    Task<CaptionStatusSnapshot> GetStateAsync(CancellationToken cancellationToken = default);
    Task<CaptionStatusSnapshot> StartAsync(CancellationToken cancellationToken = default);
    Task<CaptionStatusSnapshot> StopAsync(CancellationToken cancellationToken = default);
    Task<CaptionStatusSnapshot> UpdateConfigAsync(CaptionConfig config, CancellationToken cancellationToken = default);
    Task<CaptionStatusSnapshot> DownloadModelAsync(string modelId, CancellationToken cancellationToken = default);
    Task<CaptionStatusSnapshot> DeleteModelAsync(string modelId, CancellationToken cancellationToken = default);
    Task<CaptionStatusSnapshot> SaveApiKeyAsync(string provider, string apiKey, CancellationToken cancellationToken = default);
    Task<CaptionStatusSnapshot> ClearHistoryAsync(CancellationToken cancellationToken = default);
    Task<CaptionLineEntry> SendTestCaptionAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// GitHub Releases auto-update check, download, SHA-256 verification, deferral, and install contract.
/// </summary>
public interface IAppUpdateService
{
    Task<AppUpdateStateSnapshot> GetStateAsync(CancellationToken cancellationToken = default);
    Task<AppUpdateStateSnapshot> CheckForUpdatesAsync(bool manual = false, CancellationToken cancellationToken = default);
    Task<AppUpdateStateSnapshot> DownloadAndInstallAsync(CancellationToken cancellationToken = default);
    Task<AppUpdateStateSnapshot> DeferUpdateAsync(string? version, int deferHours = 24, CancellationToken cancellationToken = default);
}
