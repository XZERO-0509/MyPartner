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
    double DurationSec);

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
    int? DurationMs = null);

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
