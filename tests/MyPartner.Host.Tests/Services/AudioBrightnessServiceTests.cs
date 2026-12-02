using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MyPartner.Core.Bridge;
using MyPartner.Core.Repositories;
using MyPartner.Core.Storage;
using MyPartner.Host.Services;
using Xunit;

namespace MyPartner.Host.Tests.Services;

public sealed class AudioBrightnessServiceTests
{
    [Theory]
    [InlineData(-0.5, 0.0)]
    [InlineData(0.0, 0.0)]
    [InlineData(0.42, 0.42)]
    [InlineData(1.5, 1.0)]
    [InlineData(double.NaN, 0.0)]
    [InlineData(double.PositiveInfinity, 0.0)]
    public void ClampNormalized_ClampsAndSanitizesNonFiniteInputs(double input, double expected)
    {
        Assert.Equal(expected, AudioBrightnessService.ClampNormalized(input), precision: 4);
    }

    [Theory]
    [InlineData(50u, 0u, 100u, 0.5)]
    [InlineData(10u, 10u, 90u, 0.0)]
    [InlineData(50u, 10u, 90u, 0.5)]
    [InlineData(90u, 10u, 90u, 1.0)]
    [InlineData(255u, 0u, 255u, 1.0)]
    [InlineData(50u, 100u, 100u, 0.0)]
    public void NormalizeDdcBrightness_HandlesArbitraryMonitorRangesSafely(
        uint current,
        uint min,
        uint max,
        double expected)
    {
        Assert.Equal(expected, AudioBrightnessService.NormalizeDdcBrightness(current, min, max), precision: 3);
    }

    [Theory]
    [InlineData(0.0, 10u, 90u, 10u)]
    [InlineData(0.5, 10u, 90u, 50u)]
    [InlineData(1.0, 10u, 90u, 90u)]
    [InlineData(1.2, 0u, 255u, 255u)]
    [InlineData(0.5, 80u, 40u, 80u)]
    public void ScaleToDdcBrightness_MapsNormalizedValueIntoMonitorBounds(
        double normalized,
        uint min,
        uint max,
        uint expected)
    {
        Assert.Equal(expected, AudioBrightnessService.ScaleToDdcBrightness(normalized, min, max));
    }

    [Fact]
    public void ScaleToWmiBrightness_SnapsToSupportedAcpiLevelsWhenPresent()
    {
        byte[] discrete = [0, 10, 25, 50, 75, 100];

        Assert.Equal((byte)0, AudioBrightnessService.ScaleToWmiBrightness(0.02, discrete));
        Assert.Equal((byte)25, AudioBrightnessService.ScaleToWmiBrightness(0.28, discrete));
        Assert.Equal((byte)75, AudioBrightnessService.ScaleToWmiBrightness(0.72, discrete));
        Assert.Equal((byte)100, AudioBrightnessService.ScaleToWmiBrightness(0.95, discrete));

        // Falls back to linear 0..100 when level table is empty/null.
        Assert.Equal((byte)63, AudioBrightnessService.ScaleToWmiBrightness(0.634, null));
        Assert.Equal((byte)63, AudioBrightnessService.ScaleToWmiBrightness(0.634, []));
    }

    [Fact]
    public void ShouldEmitExternalVolumeHud_PreventsFeedbackLoopsAndRespectsSettings()
    {
        Guid hostContext = Guid.NewGuid();
        Guid externalContext = Guid.NewGuid();

        // Host-initiated calls never emit a feedback transient HUD.
        Assert.False(AudioBrightnessService.ShouldEmitExternalVolumeHud(
            systemHudEnabled: true,
            eventContext: hostContext,
            hostEventContext: hostContext,
            previousVolume: 0.50,
            previousMuted: false,
            currentVolume: 0.65,
            currentMuted: false));

        // Disabled SystemHud setting suppresses HUD.
        Assert.False(AudioBrightnessService.ShouldEmitExternalVolumeHud(
            systemHudEnabled: false,
            eventContext: externalContext,
            hostEventContext: hostContext,
            previousVolume: 0.50,
            previousMuted: false,
            currentVolume: 0.65,
            currentMuted: false));

        // Unchanged rounded percentage & mute state does not spam duplicate HUDs.
        Assert.False(AudioBrightnessService.ShouldEmitExternalVolumeHud(
            systemHudEnabled: true,
            eventContext: externalContext,
            hostEventContext: hostContext,
            previousVolume: 0.501,
            previousMuted: false,
            currentVolume: 0.504,
            currentMuted: false));

        // Genuine external volume or mute change emits HUD.
        Assert.True(AudioBrightnessService.ShouldEmitExternalVolumeHud(
            systemHudEnabled: true,
            eventContext: externalContext,
            hostEventContext: hostContext,
            previousVolume: 0.50,
            previousMuted: false,
            currentVolume: 0.55,
            currentMuted: false));

        Assert.True(AudioBrightnessService.ShouldEmitExternalVolumeHud(
            systemHudEnabled: true,
            eventContext: externalContext,
            hostEventContext: hostContext,
            previousVolume: 0.50,
            previousMuted: false,
            currentVolume: 0.50,
            currentMuted: true));
    }

    [Fact]
    public void ShouldSuppressBrightnessEcho_SuppressesRecentMatchingHostUpdatesOnly()
    {
        Assert.True(AudioBrightnessService.ShouldSuppressBrightnessEcho(
            targetBrightness: 0.70,
            reportedBrightness: 0.71,
            nowTickMs: 1200,
            suppressUntilTickMs: 1500));

        Assert.False(AudioBrightnessService.ShouldSuppressBrightnessEcho(
            targetBrightness: 0.70,
            reportedBrightness: 0.40,
            nowTickMs: 1200,
            suppressUntilTickMs: 1500));

        Assert.False(AudioBrightnessService.ShouldSuppressBrightnessEcho(
            targetBrightness: 0.70,
            reportedBrightness: 0.70,
            nowTickMs: 1600,
            suppressUntilTickMs: 1500));
    }

    [Fact]
    public async Task UnsupportedBrightnessMonitor_FailsGracefullyAndReportsSupportedFalseViaDispatcher()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"mypartner-ab-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "test.db");

        try
        {
            await using SqliteConnection conn = await MyPartnerDatabase.InitializeAsync(dbPath);
            var dispatcher = new HostCommandDispatcher(
                new SettingsRepository(conn),
                new ProductivityRepository(conn),
                new CalendarRepository(conn),
                new ShelfClipboardRepository(conn, Path.Combine(tempDir, "clip")),
                new BackupService(conn));

            List<(string Type, object Payload)> pushes = [];
            using var service = new AudioBrightnessService(
                pushToIsland: (t, p) => pushes.Add((t, p)),
                brightnessBackend: new UnsupportedBrightnessBackend(),
                enableAudioHardware: false);

            dispatcher.BindAudioControlService(service);
            dispatcher.BindDisplayBrightnessService(service);

            Assert.False(service.IsBrightnessSupported);

            BridgeResponse resp = await dispatcher.DispatchAsync(
                new BridgeEnvelope("b-1", "display:setBrightness", JsonDocument.Parse("""{"brightness":0.75}""").RootElement),
                CommandSource.WebViewUi);

            Assert.True(resp.Ok);
            JsonElement dataElem = JsonSerializer.SerializeToElement(
                resp.Data,
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
            Assert.Equal(0.75, dataElem.GetProperty("brightness").GetDouble(), precision: 2);
            Assert.False(dataElem.GetProperty("supported").GetBoolean());
            Assert.Empty(pushes);

            SqliteConnection.ClearPool(conn);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, recursive: true);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    [Fact]
    public async Task SupportedBrightnessBackend_UpdatesSupportedFlagSuppressesEchoAndRespectsHudSetting()
    {
        List<(string Type, object Payload)> pushes = [];
        var backend = new FakeSupportedBrightnessBackend(initialBrightness: 0.40);

        using var service = new AudioBrightnessService(
            pushToIsland: (t, p) => pushes.Add((t, p)),
            brightnessBackend: backend,
            enableAudioHardware: false);

        service.Start();
        Assert.True(service.IsBrightnessSupported);

        // Host-initiated set brightness should not trigger an external HUD echo.
        await service.SetBrightnessAsync(0.70);
        Assert.Equal(0.70, backend.CurrentBrightness, precision: 2);
        backend.RaiseExternalChange(0.70);
        Assert.Empty(pushes);

        // External brightness change while SystemHudEnabled = true emits hud:transient brightness.
        backend.RaiseExternalChange(0.35);
        Assert.Single(pushes);
        Assert.Equal("hud:transient", pushes[0].Type);
        TransientHudPayload hud = Assert.IsType<TransientHudPayload>(pushes[0].Payload);
        Assert.Equal("brightness", hud.Kind);
        Assert.Equal("35%", hud.Label);
        Assert.Equal(0.35, hud.Value!.Value, precision: 2);

        // External brightness change while SystemHudEnabled = false is suppressed.
        pushes.Clear();
        service.UpdateSettings(HostSettingsSnapshot.Default with { SystemHudEnabled = false });
        backend.RaiseExternalChange(0.85);
        Assert.Empty(pushes);
    }

    private sealed class UnsupportedBrightnessBackend : AudioBrightnessService.IBrightnessBackend
    {
        public bool TryReadBrightness(nint preferredMonitorHandle, out double normalizedBrightness)
        {
            normalizedBrightness = 0;
            return false;
        }

        public bool TrySetBrightness(nint preferredMonitorHandle, double normalizedBrightness) => false;

        public IDisposable? SubscribeExternalChanges(Action<double> onExternalBrightnessChanged) => null;
    }

    private sealed class FakeSupportedBrightnessBackend(double initialBrightness) : AudioBrightnessService.IBrightnessBackend
    {
        private Action<double>? _callback;

        public double CurrentBrightness { get; private set; } = initialBrightness;

        public bool TryReadBrightness(nint preferredMonitorHandle, out double normalizedBrightness)
        {
            normalizedBrightness = CurrentBrightness;
            return true;
        }

        public bool TrySetBrightness(nint preferredMonitorHandle, double normalizedBrightness)
        {
            CurrentBrightness = normalizedBrightness;
            return true;
        }

        public IDisposable? SubscribeExternalChanges(Action<double> onExternalBrightnessChanged)
        {
            _callback = onExternalBrightnessChanged;
            return new Subscription(() => _callback = null);
        }

        public void RaiseExternalChange(double brightness) => _callback?.Invoke(brightness);

        private sealed class Subscription(Action onDispose) : IDisposable
        {
            public void Dispose() => onDispose();
        }
    }
}
