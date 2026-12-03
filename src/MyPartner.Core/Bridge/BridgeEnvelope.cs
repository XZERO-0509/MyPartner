using System.Text.Json;
using MyPartner.Core.Island;
using MyPartner.Core.Repositories;
using MyPartner.Core.Security;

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

/// <summary>
/// Native system audio endpoint controls (Core Audio in Phase 1 Host).
/// </summary>
public interface IAudioControlService
{
    Task SetVolumeAsync(double normalizedVolume, CancellationToken cancellationToken = default);
    Task ToggleMuteAsync(CancellationToken cancellationToken = default);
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
}
