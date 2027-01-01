using System.Text.Json;
using MyPartner.Host.Interop;

namespace MyPartner.Host.Services;

/// <summary>
/// Host-side materialization of <c>SettingsSnapshot</c> matching <c>src/MyPartner.UI/src/bridge/types.ts</c>.
/// </summary>
internal sealed record HostSettingsSnapshot
{
    public string Style { get; init; } = "pill";
    public int ScalePercent { get; init; } = 100;
    public int TopMarginPx { get; init; } = 10;
    public int RimIntensity { get; init; } = 12;
    public bool AmbientGlow { get; init; } = true;
    public bool MusicBeatAuraEnabled { get; init; } = true;
    public string RgbHaloMode { get; init; } = "idleAndMusic";
    public string IdleDisplay { get; init; } = "minimal";
    public bool IdleShowWeather { get; init; }
    public int ActiveOpacityPercent { get; init; } = 100;
    public bool IdleFadeEnabled { get; init; } = true;
    public int IdleOpacityPercent { get; init; } = 18;
    public string Language { get; init; } = "en";
    public string AnimationFeel { get; init; } = "balanced";
    public string TargetMonitorId { get; init; } = "primary";
    public string TriggerMode { get; init; } = "hoverAndClick";
    public int HoverOpenDelayMs { get; init; } = 220;
    public int LeaveCollapseDelayMs { get; init; } = 300;
    public bool FullscreenAutoHide { get; init; } = true;
    public bool WakeOnAlarm { get; init; }
    public bool PrivacyMode { get; init; }
    public bool DndMode { get; init; }
    public bool ClipboardCapturePaused { get; init; }
    public int ClipboardMaxUnpinned { get; init; } = 20;
    public bool ClipboardClearOnLock { get; init; }
    public int PomodoroFocusMinutes { get; init; } = 25;
    public int PomodoroShortBreakMinutes { get; init; } = 5;
    public int PomodoroLongBreakMinutes { get; init; } = 15;
    public int PomodoroCyclesBeforeLongBreak { get; init; } = 4;
    public bool PomodoroAutoPauseMedia { get; init; }
    public int WellnessWaterMinutes { get; init; } = 45;
    public int WellnessEyeBreakMinutes { get; init; } = 20;
    public int WellnessStretchMinutes { get; init; } = 60;
    public bool NotificationsBridgeEnabled { get; init; } = true;
    public IReadOnlyList<string> MutedNotificationApps { get; init; } = [];
    public bool StartupEnabled { get; init; }
    public string HotkeyToggleExpand { get; init; } = "Ctrl+Alt+Space";
    public string HotkeyToggleHide { get; init; } = "Ctrl+Alt+H";
    public string HotkeyToggleFocus { get; init; } = "Ctrl+Alt+F";
    public string HotkeyQuickNote { get; init; } = "Ctrl+Alt+N";
    public string HotkeyPrivacyMode { get; init; } = "Ctrl+Alt+P";
    public string HotkeyCalculator { get; init; } = "Ctrl+Alt+C";
    public string HotkeyAiQuickOverlay { get; init; } = "Ctrl+Alt+A";
    public string HotkeySelectTranslate { get; init; } = "Ctrl+Alt+T";
    public string HotkeyScreenSnip { get; init; } = "Ctrl+Alt+S";
    public bool ModuleMediaEnabled { get; init; } = true;
    public bool LyricsEnabled { get; init; } = true;
    public bool ModulePomodoroEnabled { get; init; } = true;
    public bool ModuleTimersAlarmsEnabled { get; init; } = true;
    public bool ModuleCalendarEnabled { get; init; } = true;
    public bool ModuleNotesEnabled { get; init; } = true;
    public bool ModuleShelfClipboardEnabled { get; init; } = true;
    public bool ModuleCalculatorEnabled { get; init; } = true;
    public bool ModuleAiEnabled { get; init; } = true;
    public bool WellnessWaterEnabled { get; init; } = true;
    public bool WellnessEyeBreakEnabled { get; init; } = true;
    public bool WellnessStretchEnabled { get; init; } = true;
    public bool SystemHudEnabled { get; init; } = true;
    public bool PrivacyIndicatorEnabled { get; init; } = true;
    public string AiActiveCloudProvider { get; init; } = "gemini";
    public string AiRoutingMode { get; init; } = "auto";
    public string AiGeminiModel { get; init; } = "gemini-3.5-flash";
    public string AiOpenAiBaseUrl { get; init; } = "https://api.openai.com/v1";
    public string AiOpenAiModel { get; init; } = "gpt-4o-mini";
    public bool AiOpenAiSupportsVision { get; init; }
    public int AiOllamaPort { get; init; } = 11434;
    public string AiOllamaModel { get; init; } = "gemma3:4b";
    public string AiDefaultTargetLanguage { get; init; } = "Indonesian";
    public string AiDefaultTone { get; init; } = "natural";
    public string AiThinkingLevel { get; init; } = "low";
    public int AiTemperaturePercent { get; init; } = 70;
    public int AiMaxOutputTokens { get; init; } = 4096;
    public string AiSystemPersona { get; init; } = "default";
    public string AiCustomSystemPrompt { get; init; } = string.Empty;
    public string AiModelTier { get; init; } = "auto";
    public string AiStudioTheme { get; init; } = "light";
    public string AiStudioBackdrop { get; init; } = "clear";
    public int AiStudioOpacityPercent { get; init; } = 24;
    public int AiStudioTextOpacityPercent { get; init; } = 90;
    public bool AiStudioStealthMode { get; init; }
    public bool AiStudioTopmost { get; init; }
    public string WeatherUnit { get; init; } = "C";
    public string WeatherLocationMode { get; init; } = "auto";
    public string WeatherCustomCity { get; init; } = string.Empty;
    public string WeatherCustomRegion { get; init; } = string.Empty;
    public string WeatherCustomCountry { get; init; } = string.Empty;
    public double? WeatherCustomLat { get; init; }
    public double? WeatherCustomLon { get; init; }
    public string WeatherCustomTimezone { get; init; } = "auto";
    public string UpdateMode { get; init; } = "ask";
    public bool DesktopWidgetsEnabled { get; init; }
    public bool DesktopWidgetsLocked { get; init; } = true;
    public bool DesktopWidgetClockEnabled { get; init; } = true;
    public bool DesktopWidgetMusicEnabled { get; init; } = true;
    public bool DesktopWidgetStatsEnabled { get; init; } = true;
    public string DesktopWidgetTheme { get; init; } = "minimalGlass";
    public int DesktopWidgetsOpacityPercent { get; init; } = 88;
    public string DesktopWidgetsLayoutJson { get; init; } = string.Empty;
    public string LyricsStageLayout { get; init; } = "kineticPoster";
    public string LyricsStageAnimation { get; init; } = "kineticPop";
    public bool LyricsStageVisualizerEnabled { get; init; } = true;
    public bool LyricsStageUppercase { get; init; } = true;
    public int LyricsStageFontScalePercent { get; init; } = 100;

    public static HostSettingsSnapshot Default { get; } = new();

    public static HostSettingsSnapshot FromDictionary(IReadOnlyDictionary<string, JsonElement>? raw)
    {
        if (raw is null || raw.Count == 0)
        {
            return Default;
        }

        HostSettingsSnapshot d = Default;
        return new HostSettingsSnapshot
        {
            Style = ReadEnumString(raw, "style", d.Style, "pill", "notch"),
            ScalePercent = ReadClampedInt(raw, "scalePercent", d.ScalePercent, 85, 130),
            TopMarginPx = ReadClampedInt(raw, "topMarginPx", d.TopMarginPx, 0, 40),
            RimIntensity = ReadClampedInt(raw, "rimIntensity", d.RimIntensity, 0, 40),
            AmbientGlow = ReadBool(raw, "ambientGlow", d.AmbientGlow),
            MusicBeatAuraEnabled = ReadBool(raw, "musicBeatAuraEnabled", d.MusicBeatAuraEnabled),
            RgbHaloMode = ReadEnumString(raw, "rgbHaloMode", d.RgbHaloMode, "off", "idleAndMusic", "musicOnly", "always"),
            IdleDisplay = ReadEnumString(raw, "idleDisplay", d.IdleDisplay, "minimal", "clock", "clockPulse"),
            IdleShowWeather = ReadBool(raw, "idleShowWeather", d.IdleShowWeather),
            ActiveOpacityPercent = ReadClampedInt(raw, "activeOpacityPercent", d.ActiveOpacityPercent, 20, 100),
            IdleFadeEnabled = ReadBool(raw, "idleFadeEnabled", d.IdleFadeEnabled),
            IdleOpacityPercent = ReadClampedInt(raw, "idleOpacityPercent", d.IdleOpacityPercent, 5, 100),
            Language = ReadEnumString(raw, "language", d.Language, "en", "id", "ja", "ko", "zh", "vi", "es", "fr", "de"),
            AnimationFeel = ReadEnumString(raw, "animationFeel", d.AnimationFeel, "snappy", "balanced", "soft"),
            TargetMonitorId = ReadString(raw, "targetMonitorId", d.TargetMonitorId),
            TriggerMode = ReadEnumString(raw, "triggerMode", d.TriggerMode, "hoverAndClick", "clickOnly"),
            HoverOpenDelayMs = ReadClampedInt(raw, "hoverOpenDelayMs", d.HoverOpenDelayMs, 50, 2000),
            LeaveCollapseDelayMs = ReadClampedInt(raw, "leaveCollapseDelayMs", d.LeaveCollapseDelayMs, 50, 5000),
            FullscreenAutoHide = ReadBool(raw, "fullscreenAutoHide", d.FullscreenAutoHide),
            WakeOnAlarm = ReadBool(raw, "wakeOnAlarm", d.WakeOnAlarm),
            PrivacyMode = ReadBool(raw, "privacyMode", d.PrivacyMode),
            DndMode = ReadBool(raw, "dndMode", d.DndMode),
            ClipboardCapturePaused = ReadBool(raw, "clipboardCapturePaused", d.ClipboardCapturePaused),
            ClipboardMaxUnpinned = ReadClampedInt(raw, "clipboardMaxUnpinned", d.ClipboardMaxUnpinned, 1, 200),
            ClipboardClearOnLock = ReadBool(raw, "clipboardClearOnLock", d.ClipboardClearOnLock),
            PomodoroFocusMinutes = ReadClampedInt(raw, "pomodoroFocusMinutes", d.PomodoroFocusMinutes, 1, 180),
            PomodoroShortBreakMinutes = ReadClampedInt(raw, "pomodoroShortBreakMinutes", d.PomodoroShortBreakMinutes, 1, 60),
            PomodoroLongBreakMinutes = ReadClampedInt(raw, "pomodoroLongBreakMinutes", d.PomodoroLongBreakMinutes, 1, 120),
            PomodoroCyclesBeforeLongBreak = ReadClampedInt(raw, "pomodoroCyclesBeforeLongBreak", d.PomodoroCyclesBeforeLongBreak, 1, 12),
            PomodoroAutoPauseMedia = ReadBool(raw, "pomodoroAutoPauseMedia", d.PomodoroAutoPauseMedia),
            WellnessWaterMinutes = ReadClampedInt(raw, "wellnessWaterMinutes", d.WellnessWaterMinutes, 5, 480),
            WellnessEyeBreakMinutes = ReadClampedInt(raw, "wellnessEyeBreakMinutes", d.WellnessEyeBreakMinutes, 5, 480),
            WellnessStretchMinutes = ReadClampedInt(raw, "wellnessStretchMinutes", d.WellnessStretchMinutes, 5, 480),
            NotificationsBridgeEnabled = ReadBool(raw, "notificationsBridgeEnabled", d.NotificationsBridgeEnabled),
            MutedNotificationApps = ReadStringArray(raw, "mutedNotificationApps"),
            StartupEnabled = ReadBool(raw, "startupEnabled", d.StartupEnabled),
            HotkeyToggleExpand = ReadString(raw, "hotkeyToggleExpand", d.HotkeyToggleExpand),
            HotkeyToggleHide = ReadString(raw, "hotkeyToggleHide", d.HotkeyToggleHide),
            HotkeyToggleFocus = ReadString(raw, "hotkeyToggleFocus", d.HotkeyToggleFocus),
            HotkeyQuickNote = ReadString(raw, "hotkeyQuickNote", d.HotkeyQuickNote),
            HotkeyPrivacyMode = ReadString(raw, "hotkeyPrivacyMode", d.HotkeyPrivacyMode),
            HotkeyCalculator = ReadString(raw, "hotkeyCalculator", d.HotkeyCalculator),
            HotkeyAiQuickOverlay = ReadString(raw, "hotkeyAiQuickOverlay", d.HotkeyAiQuickOverlay),
            HotkeySelectTranslate = ReadString(raw, "hotkeySelectTranslate", d.HotkeySelectTranslate),
            HotkeyScreenSnip = ReadString(raw, "hotkeyScreenSnip", d.HotkeyScreenSnip),
            ModuleMediaEnabled = ReadBool(raw, "moduleMediaEnabled", d.ModuleMediaEnabled),
            LyricsEnabled = ReadBool(raw, "lyricsEnabled", d.LyricsEnabled),
            ModulePomodoroEnabled = ReadBool(raw, "modulePomodoroEnabled", d.ModulePomodoroEnabled),
            ModuleTimersAlarmsEnabled = ReadBool(raw, "moduleTimersAlarmsEnabled", d.ModuleTimersAlarmsEnabled),
            ModuleCalendarEnabled = ReadBool(raw, "moduleCalendarEnabled", d.ModuleCalendarEnabled),
            ModuleNotesEnabled = ReadBool(raw, "moduleNotesEnabled", d.ModuleNotesEnabled),
            ModuleShelfClipboardEnabled = ReadBool(raw, "moduleShelfClipboardEnabled", d.ModuleShelfClipboardEnabled),
            ModuleCalculatorEnabled = ReadBool(raw, "moduleCalculatorEnabled", d.ModuleCalculatorEnabled),
            ModuleAiEnabled = ReadBool(raw, "moduleAiEnabled", d.ModuleAiEnabled),
            WellnessWaterEnabled = ReadBool(raw, "wellnessWaterEnabled", d.WellnessWaterEnabled),
            WellnessEyeBreakEnabled = ReadBool(raw, "wellnessEyeBreakEnabled", d.WellnessEyeBreakEnabled),
            WellnessStretchEnabled = ReadBool(raw, "wellnessStretchEnabled", d.WellnessStretchEnabled),
            SystemHudEnabled = ReadBool(raw, "systemHudEnabled", d.SystemHudEnabled),
            PrivacyIndicatorEnabled = ReadBool(raw, "privacyIndicatorEnabled", d.PrivacyIndicatorEnabled),
            AiActiveCloudProvider = ReadEnumString(raw, "aiActiveCloudProvider", d.AiActiveCloudProvider, "gemini", "openaiCompat"),
            AiRoutingMode = ReadEnumString(raw, "aiRoutingMode", d.AiRoutingMode, "auto", "cloudOnly", "offlineOnly"),
            AiGeminiModel = ReadString(raw, "aiGeminiModel", d.AiGeminiModel),
            AiOpenAiBaseUrl = ReadString(raw, "aiOpenAiBaseUrl", d.AiOpenAiBaseUrl),
            AiOpenAiModel = ReadString(raw, "aiOpenAiModel", d.AiOpenAiModel),
            AiOpenAiSupportsVision = ReadBool(raw, "aiOpenAiSupportsVision", d.AiOpenAiSupportsVision),
            AiOllamaPort = ReadClampedInt(raw, "aiOllamaPort", d.AiOllamaPort, 1024, 65535),
            AiOllamaModel = ReadString(raw, "aiOllamaModel", d.AiOllamaModel),
            AiDefaultTargetLanguage = ReadString(raw, "aiDefaultTargetLanguage", d.AiDefaultTargetLanguage),
            AiDefaultTone = ReadEnumString(raw, "aiDefaultTone", d.AiDefaultTone, "natural", "formal", "casual", "academic", "concise"),
            AiThinkingLevel = ReadEnumString(raw, "aiThinkingLevel", d.AiThinkingLevel, "off", "low", "medium", "high"),
            AiTemperaturePercent = ReadClampedInt(raw, "aiTemperaturePercent", d.AiTemperaturePercent, 0, 150),
            AiMaxOutputTokens = ReadClampedInt(raw, "aiMaxOutputTokens", d.AiMaxOutputTokens, 512, 8192),
            AiSystemPersona = ReadEnumString(raw, "aiSystemPersona", d.AiSystemPersona, "default", "concise", "tutor", "coder", "academic", "japanese"),
            AiCustomSystemPrompt = ReadOptionalBoundedString(raw, "aiCustomSystemPrompt", 2000),
            AiModelTier = ReadEnumString(raw, "aiModelTier", d.AiModelTier, "auto", "everyday", "deep", "complex", "custom"),
            AiStudioTheme = ReadEnumString(raw, "aiStudioTheme", d.AiStudioTheme, "light", "dark"),
            AiStudioBackdrop = ReadEnumString(raw, "aiStudioBackdrop", d.AiStudioBackdrop, "clear", "bubble", "acrylic", "mica"),
            AiStudioOpacityPercent = ReadClampedInt(raw, "aiStudioOpacityPercent", d.AiStudioOpacityPercent, 0, 100),
            AiStudioTextOpacityPercent = ReadClampedInt(raw, "aiStudioTextOpacityPercent", d.AiStudioTextOpacityPercent, 15, 100),
            AiStudioStealthMode = ReadBool(raw, "aiStudioStealthMode", d.AiStudioStealthMode),
            AiStudioTopmost = ReadBool(raw, "aiStudioTopmost", d.AiStudioTopmost),
            WeatherUnit = ReadEnumString(raw, "weatherUnit", d.WeatherUnit, "C", "F"),
            WeatherLocationMode = ReadEnumString(raw, "weatherLocationMode", d.WeatherLocationMode, "auto", "custom"),
            WeatherCustomCity = ReadOptionalBoundedString(raw, "weatherCustomCity", 120),
            WeatherCustomRegion = ReadOptionalBoundedString(raw, "weatherCustomRegion", 120),
            WeatherCustomCountry = ReadOptionalBoundedString(raw, "weatherCustomCountry", 120),
            WeatherCustomLat = ReadOptionalDouble(raw, "weatherCustomLat"),
            WeatherCustomLon = ReadOptionalDouble(raw, "weatherCustomLon"),
            WeatherCustomTimezone = ReadString(raw, "weatherCustomTimezone", d.WeatherCustomTimezone),
            UpdateMode = ReadEnumString(raw, "updateMode", d.UpdateMode, "ask", "auto"),
            DesktopWidgetsEnabled = ReadBool(raw, "desktopWidgetsEnabled", d.DesktopWidgetsEnabled),
            DesktopWidgetsLocked = ReadBool(raw, "desktopWidgetsLocked", d.DesktopWidgetsLocked),
            DesktopWidgetClockEnabled = ReadBool(raw, "desktopWidgetClockEnabled", d.DesktopWidgetClockEnabled),
            DesktopWidgetMusicEnabled = ReadBool(raw, "desktopWidgetMusicEnabled", d.DesktopWidgetMusicEnabled),
            DesktopWidgetStatsEnabled = ReadBool(raw, "desktopWidgetStatsEnabled", d.DesktopWidgetStatsEnabled),
            DesktopWidgetTheme = ReadEnumString(raw, "desktopWidgetTheme", d.DesktopWidgetTheme, "minimalGlass", "midnightCyber", "cozyLofi", "pixelRetro", "cleanLight"),
            DesktopWidgetsOpacityPercent = ReadClampedInt(raw, "desktopWidgetsOpacityPercent", d.DesktopWidgetsOpacityPercent, 30, 100),
            DesktopWidgetsLayoutJson = ReadOptionalBoundedString(raw, "desktopWidgetsLayoutJson", 2048),
            LyricsStageLayout = ReadEnumString(raw, "lyricsStageLayout", d.LyricsStageLayout, "kineticPoster", "appleSing", "minimalStudio", "vinylAmbient"),
            LyricsStageAnimation = ReadEnumString(raw, "lyricsStageAnimation", d.LyricsStageAnimation, "kineticPop", "wordGlow", "typewriter", "cinematicFade"),
            LyricsStageVisualizerEnabled = ReadBool(raw, "lyricsStageVisualizerEnabled", d.LyricsStageVisualizerEnabled),
            LyricsStageUppercase = ReadBool(raw, "lyricsStageUppercase", d.LyricsStageUppercase),
            LyricsStageFontScalePercent = ReadClampedInt(raw, "lyricsStageFontScalePercent", d.LyricsStageFontScalePercent, 80, 130),
        };
    }

    public IReadOnlyDictionary<HotkeyAction, string> ToHotkeyBindings() =>
        new Dictionary<HotkeyAction, string>
        {
            [HotkeyAction.ToggleExpand] = HotkeyToggleExpand,
            [HotkeyAction.ToggleHide] = HotkeyToggleHide,
            [HotkeyAction.ToggleFocus] = HotkeyToggleFocus,
            [HotkeyAction.QuickNote] = HotkeyQuickNote,
            [HotkeyAction.PrivacyMode] = HotkeyPrivacyMode,
            [HotkeyAction.Calculator] = HotkeyCalculator,
            [HotkeyAction.AiQuickOverlay] = HotkeyAiQuickOverlay,
            [HotkeyAction.SelectTranslate] = HotkeySelectTranslate,
            [HotkeyAction.ScreenSnip] = HotkeyScreenSnip,
        };

    private static string ReadString(IReadOnlyDictionary<string, JsonElement> raw, string key, string fallback)
    {
        if (raw.TryGetValue(key, out JsonElement elem) && elem.ValueKind == JsonValueKind.String)
        {
            string? val = elem.GetString();
            if (!string.IsNullOrWhiteSpace(val))
            {
                return val;
            }
        }

        return fallback;
    }

    private static string ReadOptionalBoundedString(IReadOnlyDictionary<string, JsonElement> raw, string key, int maxLength)
    {
        if (raw.TryGetValue(key, out JsonElement elem) && elem.ValueKind == JsonValueKind.String)
        {
            string val = (elem.GetString() ?? string.Empty).Trim();
            return val.Length > maxLength ? val[..maxLength] : val;
        }

        return string.Empty;
    }

    private static string ReadEnumString(
        IReadOnlyDictionary<string, JsonElement> raw,
        string key,
        string fallback,
        params string[] allowedValues)
    {
        if (raw.TryGetValue(key, out JsonElement elem) && elem.ValueKind == JsonValueKind.String)
        {
            string? val = elem.GetString();
            if (val is not null && allowedValues.Contains(val, StringComparer.Ordinal))
            {
                return val;
            }
        }

        return fallback;
    }

    private static bool ReadBool(IReadOnlyDictionary<string, JsonElement> raw, string key, bool fallback)
    {
        if (raw.TryGetValue(key, out JsonElement elem))
        {
            if (elem.ValueKind == JsonValueKind.True)
            {
                return true;
            }

            if (elem.ValueKind == JsonValueKind.False)
            {
                return false;
            }
        }

        return fallback;
    }

    private static int ReadClampedInt(
        IReadOnlyDictionary<string, JsonElement> raw,
        string key,
        int fallback,
        int min,
        int max)
    {
        if (raw.TryGetValue(key, out JsonElement elem) &&
            elem.ValueKind == JsonValueKind.Number &&
            elem.TryGetInt32(out int val))
        {
            return Math.Clamp(val, min, max);
        }

        return fallback;
    }

    private static double? ReadOptionalDouble(IReadOnlyDictionary<string, JsonElement> raw, string key)
    {
        if (raw.TryGetValue(key, out JsonElement elem) &&
            elem.ValueKind == JsonValueKind.Number &&
            elem.TryGetDouble(out double val) &&
            double.IsFinite(val))
        {
            return val;
        }

        return null;
    }

    private static IReadOnlyList<string> ReadStringArray(IReadOnlyDictionary<string, JsonElement> raw, string key)
    {
        if (!raw.TryGetValue(key, out JsonElement elem) || elem.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        List<string> items = [];
        foreach (JsonElement item in elem.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                string? s = item.GetString();
                if (!string.IsNullOrWhiteSpace(s))
                {
                    items.Add(s);
                }
            }
        }

        return items;
    }
}
