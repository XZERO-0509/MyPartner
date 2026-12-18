using System.Text.RegularExpressions;

namespace MyPartner.Core.Captions;

public sealed record CaptionOverlayStyle(
    string Theme = "spotify",
    int FontSizePx = 38,
    int MaxVisibleLines = 2,
    string HighlightColor = "#ffffff",
    string AccentColor = "#38bdf8",
    string TranslationColor = "#e0f2fe",
    int BackgroundOpacity = 0,
    string VerticalPosition = "bottom",
    string TextAlign = "center",
    bool ShowLanguageBadge = true,
    bool ShowTranslation = true,
    string FontFamily = "Plus Jakarta Sans",
    int TextShadowIntensity = 85,
    string DisplayMode = "sentence",
    int WordsPerChunk = 3,
    int AutoHideAfterSec = 10)
{
    private static readonly Regex HexColorPattern = new("^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);

    public static CaptionOverlayStyle Default { get; } = new();

    public CaptionOverlayStyle Normalize()
    {
        string normalizedTheme = Theme?.Trim().ToLowerInvariant() switch
        {
            "karaoke" => "karaoke",
            "minimal" => "minimal",
            _ => "spotify",
        };

        string normalizedVertical = VerticalPosition?.Trim().ToLowerInvariant() switch
        {
            "top" => "top",
            "center" => "center",
            _ => "bottom",
        };

        string normalizedAlign = TextAlign?.Trim().ToLowerInvariant() switch
        {
            "left" => "left",
            "right" => "right",
            _ => "center",
        };

        string normalizedFont = string.IsNullOrWhiteSpace(FontFamily)
            ? "Plus Jakarta Sans"
            : FontFamily.Trim().Length > 64
                ? FontFamily.Trim()[..64]
                : FontFamily.Trim();

        string normalizedDisplay = string.Equals(DisplayMode?.Trim(), "words", StringComparison.OrdinalIgnoreCase)
            ? "words"
            : "sentence";

        return new CaptionOverlayStyle(
            Theme: normalizedTheme,
            FontSizePx: Math.Clamp(FontSizePx, 24, 64),
            MaxVisibleLines: Math.Clamp(MaxVisibleLines, 1, 3),
            HighlightColor: SanitizeHexColor(HighlightColor, "#ffffff"),
            AccentColor: SanitizeHexColor(AccentColor, "#38bdf8"),
            TranslationColor: SanitizeHexColor(TranslationColor, "#e0f2fe"),
            BackgroundOpacity: Math.Clamp(BackgroundOpacity, 0, 85),
            VerticalPosition: normalizedVertical,
            TextAlign: normalizedAlign,
            ShowLanguageBadge: ShowLanguageBadge,
            ShowTranslation: ShowTranslation,
            FontFamily: normalizedFont,
            TextShadowIntensity: Math.Clamp(TextShadowIntensity, 0, 100),
            DisplayMode: normalizedDisplay,
            WordsPerChunk: Math.Clamp(WordsPerChunk, 1, 12),
            AutoHideAfterSec: Math.Clamp(AutoHideAfterSec, 3, 30));
    }

    private static string SanitizeHexColor(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        string trimmed = value.Trim();
        return HexColorPattern.IsMatch(trimmed) ? trimmed.ToLowerInvariant() : fallback;
    }
}

public sealed record CaptionConfig(
    string Engine = "whisperLocal",
    string WhisperModel = CaptionModelCatalog.DefaultModelId,
    string AudioSource = "mic",
    string? InputDeviceId = null,
    string LanguageMode = "auto",
    bool BilingualEnabled = true,
    string TargetLanguage = "en",
    string CustomVocabularyPrompt = "",
    double SilenceThresholdDb = -42.0,
    int ChunkPauseMs = 650,
    double MaxSegmentSeconds = 8.0,
    int OverlayPort = 18765,
    CaptionOverlayStyle? Style = null)
{
    public static CaptionConfig Default { get; } = new(Style: CaptionOverlayStyle.Default);

    public CaptionConfig Normalize()
    {
        string engine = Engine?.Trim() switch
        {
            "groqCloud" => "groqCloud",
            "deepgramCloud" => "deepgramCloud",
            _ => "whisperLocal",
        };

        string model = CaptionModelCatalog.TryGetById(WhisperModel, out CaptionModelDescriptor? desc) && desc is not null
            ? desc.Id
            : CaptionModelCatalog.DefaultModelId;

        string source = AudioSource?.Trim().ToLowerInvariant() switch
        {
            "system" => "system",
            "both" => "both",
            _ => "mic",
        };

        string langMode = string.IsNullOrWhiteSpace(LanguageMode)
            ? "auto"
            : CaptionTextCleaner.NormalizeLanguageCode(LanguageMode);
        if (string.IsNullOrWhiteSpace(langMode))
        {
            langMode = "auto";
        }

        string targetLang = string.IsNullOrWhiteSpace(TargetLanguage)
            ? "en"
            : TargetLanguage.Trim();
        if (targetLang.Length > 24)
        {
            targetLang = targetLang[..24];
        }

        string prompt = string.IsNullOrWhiteSpace(CustomVocabularyPrompt)
            ? string.Empty
            : CustomVocabularyPrompt.Trim();
        if (prompt.Length > 500)
        {
            prompt = prompt[..500];
        }

        string? deviceId = string.IsNullOrWhiteSpace(InputDeviceId) ? null : InputDeviceId.Trim();
        int port = OverlayPort is >= 1024 and <= 65535 ? OverlayPort : 18765;

        return new CaptionConfig(
            Engine: engine,
            WhisperModel: model,
            AudioSource: source,
            InputDeviceId: deviceId,
            LanguageMode: langMode,
            BilingualEnabled: BilingualEnabled,
            TargetLanguage: targetLang,
            CustomVocabularyPrompt: prompt,
            SilenceThresholdDb: Math.Clamp(double.IsFinite(SilenceThresholdDb) ? SilenceThresholdDb : -42.0, -65.0, -15.0),
            ChunkPauseMs: Math.Clamp(ChunkPauseMs, 300, 5000),
            MaxSegmentSeconds: Math.Clamp(double.IsFinite(MaxSegmentSeconds) ? MaxSegmentSeconds : 8.0, 3.0, 14.0),
            OverlayPort: port,
            Style: (Style ?? CaptionOverlayStyle.Default).Normalize());
    }
}

public sealed record CaptionModelDescriptor(
    string Id,
    string DisplayName,
    string FileName,
    int ApproxSizeMb,
    bool Recommended);

public static class CaptionModelCatalog
{
    public const string DefaultModelId = "large-v3-turbo-q5_0";

    public static IReadOnlyList<CaptionModelDescriptor> All { get; } =
    [
        new("base-q5_1", "Base Q5 (Ultra-Light · 60 MB)", "ggml-base-q5_1.bin", 60, false),
        new("small-q5_1", "Small Q5 (Fast & Low RAM · 190 MB)", "ggml-small-q5_1.bin", 190, false),
        new("small", "Small Full (Balanced · 466 MB)", "ggml-small.bin", 466, false),
        new("large-v3-turbo-q5_0", "Large v3 Turbo Q5 (Recommended · 574 MB)", "ggml-large-v3-turbo-q5_0.bin", 574, true),
        new("large-v3-turbo", "Large v3 Turbo Full (Max Accuracy · 1.6 GB)", "ggml-large-v3-turbo.bin", 1620, false),
    ];

    public static bool TryGetById(string? id, out CaptionModelDescriptor? descriptor)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            foreach (CaptionModelDescriptor item in All)
            {
                if (string.Equals(item.Id, id.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    descriptor = item;
                    return true;
                }
            }
        }

        descriptor = null;
        return false;
    }
}

public sealed record CaptionWhisperModelInfo(
    string Id,
    string DisplayName,
    int ApproxSizeMb,
    bool Recommended,
    bool Installed,
    long FileSizeBytes);

public sealed record CaptionAudioInputDevice(
    string Id,
    string Name,
    bool IsDefault);

public sealed record CaptionLineEntry(
    string Id,
    long TimestampMs,
    string OriginalText,
    string? TranslatedText,
    string DetectedLanguage,
    string DetectedLanguageLabel,
    bool IsFinal,
    int DurationMs,
    double Confidence);

public sealed record CaptionStatusSnapshot(
    bool IsRunning,
    string State,
    string? StatusMessage,
    string Engine,
    string ActiveBackend,
    string AudioSource,
    double AudioLevel,
    string DetectedLanguage,
    string OverlayUrl,
    int OverlayConnectedClients,
    double? ModelDownloadProgress,
    string? ModelDownloadingId,
    bool HasGroqApiKey,
    bool HasDeepgramApiKey,
    CaptionConfig Config,
    IReadOnlyList<CaptionWhisperModelInfo> Models,
    IReadOnlyList<CaptionAudioInputDevice> InputDevices,
    IReadOnlyList<CaptionLineEntry> RecentLines);
