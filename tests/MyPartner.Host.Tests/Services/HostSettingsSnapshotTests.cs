using System.Text.Json;
using MyPartner.Host.Interop;
using MyPartner.Host.Services;
using Xunit;

namespace MyPartner.Host.Tests.Services;

public sealed class HostSettingsSnapshotTests
{
    [Fact]
    public void FromDictionary_NullOrEmpty_ReturnsExactDefaultsMatchingUiContract()
    {
        HostSettingsSnapshot fromNull = HostSettingsSnapshot.FromDictionary(null);
        HostSettingsSnapshot fromEmpty = HostSettingsSnapshot.FromDictionary(new Dictionary<string, JsonElement>());

        foreach (HostSettingsSnapshot snapshot in new[] { fromNull, fromEmpty })
        {
            Assert.Equal("pill", snapshot.Style);
            Assert.Equal(100, snapshot.ScalePercent);
            Assert.Equal(10, snapshot.TopMarginPx);
            Assert.Equal(12, snapshot.RimIntensity);
            Assert.True(snapshot.AmbientGlow);
            Assert.True(snapshot.MusicBeatAuraEnabled);
            Assert.Equal("idleAndMusic", snapshot.RgbHaloMode);
            Assert.Equal("minimal", snapshot.IdleDisplay);
            Assert.Equal(100, snapshot.ActiveOpacityPercent);
            Assert.True(snapshot.IdleFadeEnabled);
            Assert.Equal(18, snapshot.IdleOpacityPercent);
            Assert.Equal("en", snapshot.Language);
            Assert.Equal("balanced", snapshot.AnimationFeel);
            Assert.Equal("primary", snapshot.TargetMonitorId);
            Assert.Equal("hoverAndClick", snapshot.TriggerMode);
            Assert.Equal(220, snapshot.HoverOpenDelayMs);
            Assert.Equal(300, snapshot.LeaveCollapseDelayMs);
            Assert.True(snapshot.FullscreenAutoHide);
            Assert.False(snapshot.WakeOnAlarm);
            Assert.False(snapshot.PrivacyMode);
            Assert.False(snapshot.DndMode);
            Assert.False(snapshot.ClipboardCapturePaused);
            Assert.Equal(20, snapshot.ClipboardMaxUnpinned);
            Assert.False(snapshot.ClipboardClearOnLock);
            Assert.Equal(25, snapshot.PomodoroFocusMinutes);
            Assert.Equal(5, snapshot.PomodoroShortBreakMinutes);
            Assert.Equal(15, snapshot.PomodoroLongBreakMinutes);
            Assert.Equal(4, snapshot.PomodoroCyclesBeforeLongBreak);
            Assert.False(snapshot.PomodoroAutoPauseMedia);
            Assert.Equal(45, snapshot.WellnessWaterMinutes);
            Assert.Equal(20, snapshot.WellnessEyeBreakMinutes);
            Assert.Equal(60, snapshot.WellnessStretchMinutes);
            Assert.True(snapshot.NotificationsBridgeEnabled);
            Assert.Empty(snapshot.MutedNotificationApps);
            Assert.False(snapshot.StartupEnabled);
            Assert.Equal("Ctrl+Alt+Space", snapshot.HotkeyToggleExpand);
            Assert.Equal("Ctrl+Alt+H", snapshot.HotkeyToggleHide);
            Assert.Equal("Ctrl+Alt+F", snapshot.HotkeyToggleFocus);
            Assert.Equal("Ctrl+Alt+N", snapshot.HotkeyQuickNote);
            Assert.Equal("Ctrl+Alt+P", snapshot.HotkeyPrivacyMode);
            Assert.True(snapshot.ModuleMediaEnabled);
            Assert.True(snapshot.ModulePomodoroEnabled);
            Assert.True(snapshot.ModuleTimersAlarmsEnabled);
            Assert.True(snapshot.ModuleCalendarEnabled);
            Assert.True(snapshot.ModuleNotesEnabled);
            Assert.True(snapshot.ModuleShelfClipboardEnabled);
            Assert.True(snapshot.WellnessWaterEnabled);
            Assert.True(snapshot.WellnessEyeBreakEnabled);
            Assert.True(snapshot.WellnessStretchEnabled);
            Assert.True(snapshot.SystemHudEnabled);
            Assert.True(snapshot.PrivacyIndicatorEnabled);
        }
    }

    [Fact]
    public void FromDictionary_ClampsNumericSettingsToValidBoundsAndFallsBackOnInvalidTypes()
    {
        Dictionary<string, JsonElement> tooLow = ParseDictionary(new
        {
            scalePercent = 10,
            topMarginPx = -12,
            rimIntensity = -5,
            activeOpacityPercent = 1,
            idleOpacityPercent = 0,
            hoverOpenDelayMs = 0,
            leaveCollapseDelayMs = 10,
            clipboardMaxUnpinned = 0,
            pomodoroFocusMinutes = -1,
            pomodoroShortBreakMinutes = 0,
            pomodoroLongBreakMinutes = 0,
            pomodoroCyclesBeforeLongBreak = 0,
            wellnessWaterMinutes = 1,
            wellnessEyeBreakMinutes = 2,
            wellnessStretchMinutes = 3,
        });

        HostSettingsSnapshot low = HostSettingsSnapshot.FromDictionary(tooLow);
        Assert.Equal(85, low.ScalePercent);
        Assert.Equal(0, low.TopMarginPx);
        Assert.Equal(0, low.RimIntensity);
        Assert.Equal(20, low.ActiveOpacityPercent);
        Assert.Equal(5, low.IdleOpacityPercent);
        Assert.Equal(50, low.HoverOpenDelayMs);
        Assert.Equal(50, low.LeaveCollapseDelayMs);
        Assert.Equal(1, low.ClipboardMaxUnpinned);
        Assert.Equal(1, low.PomodoroFocusMinutes);
        Assert.Equal(1, low.PomodoroShortBreakMinutes);
        Assert.Equal(1, low.PomodoroLongBreakMinutes);
        Assert.Equal(1, low.PomodoroCyclesBeforeLongBreak);
        Assert.Equal(5, low.WellnessWaterMinutes);
        Assert.Equal(5, low.WellnessEyeBreakMinutes);
        Assert.Equal(5, low.WellnessStretchMinutes);

        Dictionary<string, JsonElement> tooHigh = ParseDictionary(new
        {
            scalePercent = 999,
            topMarginPx = 200,
            rimIntensity = 150,
            hoverOpenDelayMs = 9999,
            leaveCollapseDelayMs = 20000,
            clipboardMaxUnpinned = 5000,
            pomodoroFocusMinutes = 600,
            pomodoroShortBreakMinutes = 300,
            pomodoroLongBreakMinutes = 500,
            pomodoroCyclesBeforeLongBreak = 99,
            wellnessWaterMinutes = 1000,
            wellnessEyeBreakMinutes = 1000,
            wellnessStretchMinutes = 1000,
        });

        HostSettingsSnapshot high = HostSettingsSnapshot.FromDictionary(tooHigh);
        Assert.Equal(130, high.ScalePercent);
        Assert.Equal(40, high.TopMarginPx);
        Assert.Equal(40, high.RimIntensity);
        Assert.Equal(2000, high.HoverOpenDelayMs);
        Assert.Equal(5000, high.LeaveCollapseDelayMs);
        Assert.Equal(200, high.ClipboardMaxUnpinned);
        Assert.Equal(180, high.PomodoroFocusMinutes);
        Assert.Equal(60, high.PomodoroShortBreakMinutes);
        Assert.Equal(120, high.PomodoroLongBreakMinutes);
        Assert.Equal(12, high.PomodoroCyclesBeforeLongBreak);
        Assert.Equal(480, high.WellnessWaterMinutes);
        Assert.Equal(480, high.WellnessEyeBreakMinutes);
        Assert.Equal(480, high.WellnessStretchMinutes);

        Dictionary<string, JsonElement> wrongTypes = ParseDictionary(new
        {
            scalePercent = "120",
            topMarginPx = 14.5,
            rimIntensity = (string?)null,
            ambientGlow = "false",
            privacyMode = 1,
        });

        HostSettingsSnapshot fallback = HostSettingsSnapshot.FromDictionary(wrongTypes);
        Assert.Equal(100, fallback.ScalePercent);
        Assert.Equal(10, fallback.TopMarginPx);
        Assert.Equal(12, fallback.RimIntensity);
        Assert.True(fallback.AmbientGlow);
        Assert.False(fallback.PrivacyMode);
    }

    [Fact]
    public void FromDictionary_ValidatesEnumsAndFallsBackOnUnknownOrBlankStrings()
    {
        Dictionary<string, JsonElement> valid = ParseDictionary(new
        {
            style = "notch",
            musicBeatAuraEnabled = false,
            rgbHaloMode = "musicOnly",
            idleDisplay = "clockPulse",
            language = "ja",
            animationFeel = "snappy",
            triggerMode = "clickOnly",
            targetMonitorId = @"\\.\DISPLAY2",
            hotkeyToggleExpand = "Win+Shift+Space",
            hotkeyToggleHide = "Ctrl+Shift+H",
            hotkeyToggleFocus = "Ctrl+Shift+F",
            hotkeyQuickNote = "Ctrl+Shift+N",
            hotkeyPrivacyMode = "Ctrl+Shift+P",
        });

        HostSettingsSnapshot parsedValid = HostSettingsSnapshot.FromDictionary(valid);
        Assert.Equal("notch", parsedValid.Style);
        Assert.False(parsedValid.MusicBeatAuraEnabled);
        Assert.Equal("musicOnly", parsedValid.RgbHaloMode);
        Assert.Equal("clockPulse", parsedValid.IdleDisplay);
        Assert.Equal("ja", parsedValid.Language);
        Assert.Equal("snappy", parsedValid.AnimationFeel);
        Assert.Equal("clickOnly", parsedValid.TriggerMode);
        Assert.Equal(@"\\.\DISPLAY2", parsedValid.TargetMonitorId);

        IReadOnlyDictionary<HotkeyAction, string> bindings = parsedValid.ToHotkeyBindings();
        Assert.Equal("Win+Shift+Space", bindings[HotkeyAction.ToggleExpand]);
        Assert.Equal("Ctrl+Shift+H", bindings[HotkeyAction.ToggleHide]);
        Assert.Equal("Ctrl+Shift+F", bindings[HotkeyAction.ToggleFocus]);
        Assert.Equal("Ctrl+Shift+N", bindings[HotkeyAction.QuickNote]);
        Assert.Equal("Ctrl+Shift+P", bindings[HotkeyAction.PrivacyMode]);

        Dictionary<string, JsonElement> invalid = ParseDictionary(new
        {
            style = "Notch",
            rgbHaloMode = "rainbow-ultra",
            idleDisplay = "unsupported",
            language = "xx-invalid",
            animationFeel = 42,
            triggerMode = "hoverOnly",
            targetMonitorId = "   ",
            hotkeyToggleExpand = "",
        });

        HostSettingsSnapshot parsedInvalid = HostSettingsSnapshot.FromDictionary(invalid);
        Assert.Equal("pill", parsedInvalid.Style);
        Assert.Equal("idleAndMusic", parsedInvalid.RgbHaloMode);
        Assert.Equal("minimal", parsedInvalid.IdleDisplay);
        Assert.Equal("en", parsedInvalid.Language);
        Assert.Equal("balanced", parsedInvalid.AnimationFeel);
        Assert.Equal("hoverAndClick", parsedInvalid.TriggerMode);
        Assert.Equal("primary", parsedInvalid.TargetMonitorId);
        Assert.Equal("Ctrl+Alt+Space", parsedInvalid.HotkeyToggleExpand);

        HostSettingsSnapshot vietnamese = HostSettingsSnapshot.FromDictionary(ParseDictionary(new { language = "vi" }));
        Assert.Equal("vi", vietnamese.Language);
    }

    [Fact]
    public void FromDictionary_FiltersMutedNotificationAppsToNonWhitespaceStrings()
    {
        Dictionary<string, JsonElement> withMixedArray = ParseDictionary(new
        {
            mutedNotificationApps = new object?[] { "discord.exe", "", "   ", null, 123, true, "slack.exe" },
        });

        HostSettingsSnapshot filtered = HostSettingsSnapshot.FromDictionary(withMixedArray);
        Assert.Equal(["discord.exe", "slack.exe"], filtered.MutedNotificationApps);

        Dictionary<string, JsonElement> withNonArray = ParseDictionary(new
        {
            mutedNotificationApps = "discord.exe",
        });

        HostSettingsSnapshot nonArray = HostSettingsSnapshot.FromDictionary(withNonArray);
        Assert.Empty(nonArray.MutedNotificationApps);
    }

    [Fact]
    public void FromDictionary_ValidatesAndClampsDesktopWidgetSettings()
    {
        HostSettingsSnapshot defaults = HostSettingsSnapshot.FromDictionary(null);
        Assert.False(defaults.DesktopWidgetsEnabled);
        Assert.True(defaults.DesktopWidgetsLocked);
        Assert.True(defaults.DesktopWidgetClockEnabled);
        Assert.True(defaults.DesktopWidgetMusicEnabled);
        Assert.True(defaults.DesktopWidgetStatsEnabled);
        Assert.Equal("minimalGlass", defaults.DesktopWidgetTheme);
        Assert.Equal(88, defaults.DesktopWidgetsOpacityPercent);
        Assert.Equal(string.Empty, defaults.DesktopWidgetsLayoutJson);

        HostSettingsSnapshot custom = HostSettingsSnapshot.FromDictionary(ParseDictionary(new
        {
            desktopWidgetsEnabled = true,
            desktopWidgetsLocked = false,
            desktopWidgetClockEnabled = false,
            desktopWidgetMusicEnabled = true,
            desktopWidgetStatsEnabled = false,
            desktopWidgetTheme = "midnightCyber",
            desktopWidgetsOpacityPercent = 10,
            desktopWidgetsLayoutJson = new string('x', 3000),
        }));

        Assert.True(custom.DesktopWidgetsEnabled);
        Assert.False(custom.DesktopWidgetsLocked);
        Assert.False(custom.DesktopWidgetClockEnabled);
        Assert.True(custom.DesktopWidgetMusicEnabled);
        Assert.False(custom.DesktopWidgetStatsEnabled);
        Assert.Equal("midnightCyber", custom.DesktopWidgetTheme);
        Assert.Equal(30, custom.DesktopWidgetsOpacityPercent);
        Assert.Equal(2048, custom.DesktopWidgetsLayoutJson.Length);

        HostSettingsSnapshot badTheme = HostSettingsSnapshot.FromDictionary(ParseDictionary(new
        {
            desktopWidgetTheme = "hackedTheme",
            desktopWidgetsOpacityPercent = 999,
        }));
        Assert.Equal("minimalGlass", badTheme.DesktopWidgetTheme);
        Assert.Equal(100, badTheme.DesktopWidgetsOpacityPercent);
    }

    [Fact]
    public void FromDictionary_ValidatesAndClampsLyricsStageSettings()
    {
        HostSettingsSnapshot defaults = HostSettingsSnapshot.FromDictionary(null);
        Assert.Equal("kineticPoster", defaults.LyricsStageLayout);
        Assert.Equal("kineticPop", defaults.LyricsStageAnimation);
        Assert.True(defaults.LyricsStageVisualizerEnabled);
        Assert.True(defaults.LyricsStageUppercase);
        Assert.Equal(100, defaults.LyricsStageFontScalePercent);

        HostSettingsSnapshot valid = HostSettingsSnapshot.FromDictionary(ParseDictionary(new
        {
            lyricsStageLayout = "vinylAmbient",
            lyricsStageAnimation = "typewriter",
            lyricsStageVisualizerEnabled = false,
            lyricsStageUppercase = false,
            lyricsStageFontScalePercent = 125,
        }));
        Assert.Equal("vinylAmbient", valid.LyricsStageLayout);
        Assert.Equal("typewriter", valid.LyricsStageAnimation);
        Assert.False(valid.LyricsStageVisualizerEnabled);
        Assert.False(valid.LyricsStageUppercase);
        Assert.Equal(125, valid.LyricsStageFontScalePercent);

        foreach (string layout in new[] { "kineticPoster", "appleSing", "minimalStudio", "vinylAmbient" })
        {
            HostSettingsSnapshot parsed = HostSettingsSnapshot.FromDictionary(ParseDictionary(new { lyricsStageLayout = layout }));
            Assert.Equal(layout, parsed.LyricsStageLayout);
        }

        foreach (string anim in new[] { "kineticPop", "wordGlow", "typewriter", "cinematicFade" })
        {
            HostSettingsSnapshot parsed = HostSettingsSnapshot.FromDictionary(ParseDictionary(new { lyricsStageAnimation = anim }));
            Assert.Equal(anim, parsed.LyricsStageAnimation);
        }

        HostSettingsSnapshot low = HostSettingsSnapshot.FromDictionary(ParseDictionary(new
        {
            lyricsStageLayout = "unknownLayout",
            lyricsStageAnimation = "unknownAnim",
            lyricsStageFontScalePercent = 10,
        }));
        Assert.Equal("kineticPoster", low.LyricsStageLayout);
        Assert.Equal("kineticPop", low.LyricsStageAnimation);
        Assert.Equal(80, low.LyricsStageFontScalePercent);

        HostSettingsSnapshot high = HostSettingsSnapshot.FromDictionary(ParseDictionary(new
        {
            lyricsStageFontScalePercent = 300,
        }));
        Assert.Equal(130, high.LyricsStageFontScalePercent);
    }

    private static Dictionary<string, JsonElement> ParseDictionary(object source)
    {
        string json = JsonSerializer.Serialize(source);
        using JsonDocument doc = JsonDocument.Parse(json);
        var dict = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
        {
            dict[prop.Name] = prop.Value.Clone();
        }

        return dict;
    }
}
