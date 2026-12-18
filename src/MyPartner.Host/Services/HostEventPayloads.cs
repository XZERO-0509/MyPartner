using System.Text.Json.Serialization;

namespace MyPartner.Host.Services;

/// <summary>
/// Typed <c>media:state</c> push payload matching <c>MediaStatePayload</c> in <c>types.ts</c>.
/// </summary>
internal sealed record MediaStatePayload(
    string Status,
    string Title,
    string Artist,
    string AlbumTitle,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? AlbumArtDataUrl,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? AccentColor,
    double PositionSec,
    double DurationSec,
    bool IsMusic = true,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? SecondaryAccentColor = null);

/// <summary>
/// Typed <c>media:beat</c> push payload emitting live WASAPI loopback audio energy and bass pulse (0.0–1.0).
/// </summary>
internal sealed record MediaBeatPayload(
    double Energy,
    double Bass,
    double Pulse);

/// <summary>
/// Typed <c>media:playerPresence</c> push payload indicating whether a dedicated music player app is detected.
/// </summary>
internal sealed record MusicPlayerPresencePayload(
    bool MusicAppDetected,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? AppName = null);

/// <summary>
/// A single synced or plain lyric line emitted in <c>media:lyrics</c>.
/// </summary>
internal sealed record MediaLyricLinePayload(double TimeSec, string Text);

/// <summary>
/// Typed <c>media:lyrics</c> push payload matching <c>MediaLyricsPayload</c> in <c>types.ts</c>.
/// </summary>
internal sealed record MediaLyricsPayload(
    string TrackKey,
    string Status,
    bool IsSynced,
    IReadOnlyList<MediaLyricLinePayload> Lines,
    string Source);

/// <summary>
/// Typed <c>hud:transient</c> push payload matching <c>TransientHudItem</c> in <c>types.ts</c>.
/// </summary>
internal sealed record TransientHudPayload(
    string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Label = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? Value = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? Muted = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? Charging = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? DeviceName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? AppName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Title = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Body = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? DurationMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    long? AlarmId = null);

/// <summary>
/// Typed <c>system:audioBrightness</c> push payload for initial OS audio/brightness hydration and probe updates.
/// </summary>
internal sealed record SystemAudioBrightnessPayload(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? VolumePercent,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? IsMuted,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? BrightnessPercent,
    bool BrightnessSupported);

/// <summary>
/// Typed <c>system:bluetooth</c> device payload reporting connected Bluetooth accessories and battery percentage.
/// </summary>
internal sealed record BluetoothDevicePayload(
    string Id,
    string Name,
    bool IsConnected,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? BatteryPercent = null);

/// <summary>
/// Typed <c>privacy:state</c> push payload matching <c>PrivacyStatePayload</c> in <c>types.ts</c>.
/// </summary>
internal sealed record PrivacyStatePayload(
    bool CameraActive,
    IReadOnlyList<string> CameraApps,
    bool MicActive,
    IReadOnlyList<string> MicApps);

/// <summary>
/// Typed <c>system:pulse</c> push payload matching <c>SystemPulsePayload</c> in <c>types.ts</c>.
/// </summary>
internal sealed record SystemPulsePayload(
    double CpuPercent,
    double RamUsedGb,
    double RamTotalGb,
    int BatteryPercent,
    bool IsCharging,
    double NetUpKbps,
    double NetDownKbps);

/// <summary>
/// Typed <c>LiveActivity</c> DTO matching <c>LiveActivity</c> in <c>types.ts</c> with PascalCase <c>Kind</c> strings.
/// </summary>
internal sealed record HostLiveActivityPayload(
    string Id,
    string Kind,
    string Title,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Subtitle = null,
    bool IsActive = true,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? IsPaused = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? IsActionableAlert = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? TriggerAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? RemainingSeconds = null);
