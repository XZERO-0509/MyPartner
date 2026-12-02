using MyPartner.Host.Services;
using Xunit;

namespace MyPartner.Host.Tests.Services;

public sealed class PrivacyIndicatorServiceTests
{
    [Theory]
    [InlineData(134353221775460896L, 0L, true)]
    [InlineData(134353221775460896L, 134353237783249726L, false)]
    [InlineData(null, null, false)]
    [InlineData(0L, 0L, false)]
    [InlineData(134353221775460896L, null, false)]
    public void IsEntryActive_RequiresPositiveStartAndExplicitZeroStop(long? start, long? stop, bool expected)
    {
        Assert.Equal(expected, PrivacyIndicatorService.IsEntryActive(start, stop));
    }

    [Fact]
    public void TryReadRegistryInt64_ParsesAllCommonRegistryNumericFormats()
    {
        Assert.Equal(0L, PrivacyIndicatorService.TryReadRegistryInt64(0L));
        Assert.Equal(1234567890123L, PrivacyIndicatorService.TryReadRegistryInt64(1234567890123L));
        Assert.Equal(42L, PrivacyIndicatorService.TryReadRegistryInt64(42));
        Assert.Equal(99L, PrivacyIndicatorService.TryReadRegistryInt64((ulong)99));
        Assert.Equal(0L, PrivacyIndicatorService.TryReadRegistryInt64(new byte[8]));
        Assert.Null(PrivacyIndicatorService.TryReadRegistryInt64(null));
        Assert.Null(PrivacyIndicatorService.TryReadRegistryInt64("not-a-number"));
    }

    [Theory]
    [InlineData("C:#Program Files#Google#Chrome#Application#chrome.exe", true, "Chrome")]
    [InlineData("C:#Users#ASUS#AppData#Local#Discord#app-1.0.9001#Discord.exe", true, "Discord")]
    [InlineData("#Device#HarddiskVolume3#Program Files#obs-studio#bin#64bit#obs64.exe", true, "obs64")]
    [InlineData("Microsoft.WindowsCamera_8wekyb3d8bbwe", false, "WindowsCamera")]
    [InlineData("5319275A.WhatsAppDesktop_cv1g1gvanyjgm", false, "WhatsAppDesktop")]
    [InlineData("Zoom.Meetings_12345abcde", false, "Zoom.Meetings")]
    public void FormatAppDisplayName_NormalizesNonPackagedAndPackagedConsentKeys(
        string subKeyName,
        bool isNonPackaged,
        string expected)
    {
        Assert.Equal(expected, PrivacyIndicatorService.FormatAppDisplayName(subKeyName, isNonPackaged));
    }

    [Fact]
    public void BuildPrivacyState_DeduplicatesSortsAndRespectsToggle()
    {
        PrivacyStatePayload active = PrivacyIndicatorService.BuildPrivacyState(
            cameraApps: ["Zoom", "chrome", "Zoom"],
            micApps: ["Discord", "discord", "OBS"],
            privacyIndicatorEnabled: true);

        Assert.True(active.CameraActive);
        Assert.Equal(["chrome", "Zoom"], active.CameraApps);
        Assert.True(active.MicActive);
        Assert.Equal(["Discord", "OBS"], active.MicApps);

        PrivacyStatePayload disabled = PrivacyIndicatorService.BuildPrivacyState(
            cameraApps: ["Zoom"],
            micApps: ["Discord"],
            privacyIndicatorEnabled: false);

        Assert.False(disabled.CameraActive);
        Assert.Empty(disabled.CameraApps);
        Assert.False(disabled.MicActive);
        Assert.Empty(disabled.MicApps);
    }

    [Fact]
    public void PublishCurrentState_RespectsDisabledPrivacyIndicatorToggle()
    {
        List<(string Type, object Payload)> pushes = [];
        using var service = new PrivacyIndicatorService((t, p) => pushes.Add((t, p)));

        service.UpdateSettings(HostSettingsSnapshot.Default with { PrivacyIndicatorEnabled = false });
        service.PublishCurrentState();

        Assert.Single(pushes);
        Assert.Equal("privacy:state", pushes[0].Type);
        PrivacyStatePayload state = Assert.IsType<PrivacyStatePayload>(pushes[0].Payload);
        Assert.False(state.CameraActive);
        Assert.False(state.MicActive);
        Assert.Empty(state.CameraApps);
        Assert.Empty(state.MicApps);
    }
}
