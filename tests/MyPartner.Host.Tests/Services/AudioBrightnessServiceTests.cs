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
        await service.WaitForPendingProbeAsync();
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

    [Fact]
    public async Task StartAndSetTargetMonitorHandle_ProbeOffCallingThreadWithoutBlocking()
    {
        using var probeEntered = new ManualResetEventSlim(initialState: false);
        using var gate = new ManualResetEventSlim(initialState: false);
        int callingThreadId = Environment.CurrentManagedThreadId;
        int probeThreadId = 0;
        var backend = new BlockingBrightnessBackend(
            readGate: gate,
            writeGate: null,
            onReadThread: tid =>
            {
                probeThreadId = tid;
                probeEntered.Set();
            });

        using var service = new AudioBrightnessService(
            pushToIsland: (_, _) => { },
            brightnessBackend: backend,
            enableAudioHardware: false);

        // Start must return immediately without blocking on DDC/CI or WMI read.
        service.Start();
        Assert.False(service.WaitForPendingProbeAsync().IsCompleted);
        Assert.True(probeEntered.Wait(TimeSpan.FromSeconds(5)));

        gate.Set();
        await service.WaitForPendingProbeAsync();
        Assert.True(service.IsBrightnessSupported);
        Assert.NotEqual(callingThreadId, probeThreadId);

        // Switching to a new monitor handle also probes off-thread without blocking.
        probeEntered.Reset();
        gate.Reset();
        service.SetTargetMonitorHandle(new nint(42));
        Assert.False(service.WaitForPendingProbeAsync().IsCompleted);
        Assert.True(probeEntered.Wait(TimeSpan.FromSeconds(5)));
        gate.Set();
        await service.WaitForPendingProbeAsync();
    }

    [Fact]
    public async Task SetBrightnessAsync_SerializesAndCoalescesConcurrentCallsSoLatestWins()
    {
        using var firstWriteEntered = new ManualResetEventSlim(initialState: false);
        using var releaseFirstWrite = new ManualResetEventSlim(initialState: false);
        var backend = new BlockingBrightnessBackend(
            readGate: null,
            writeGate: (val, _) =>
            {
                if (Math.Abs(val - 0.20) < 0.01)
                {
                    firstWriteEntered.Set();
                    releaseFirstWrite.Wait(TimeSpan.FromSeconds(5));
                }
            },
            onReadThread: null);

        using var service = new AudioBrightnessService(
            pushToIsland: (_, _) => { },
            brightnessBackend: backend,
            enableAudioHardware: false);

        Task t1 = service.SetBrightnessAsync(0.20);
        Assert.True(firstWriteEntered.Wait(TimeSpan.FromSeconds(5)));

        // Rapid slider drags queued while first write is in flight.
        Task t2 = service.SetBrightnessAsync(0.50);
        Task t3 = service.SetBrightnessAsync(0.85);

        releaseFirstWrite.Set();
        await Task.WhenAll(t1, t2, t3);

        Assert.Equal(0.85, backend.CurrentBrightness, precision: 2);
        Assert.Equal(0.85, backend.WriteHistory[^1], precision: 2);
        Assert.DoesNotContain(backend.WriteHistory, v => Math.Abs(v - 0.50) < 0.01);
    }

    [Fact]
    public async Task Dispose_WhilePendingBrightnessWritesWait_CompletesWithoutException()
    {
        using var writeStarted = new ManualResetEventSlim(initialState: false);
        using var releaseWrite = new ManualResetEventSlim(initialState: false);
        var backend = new BlockingBrightnessBackend(
            readGate: null,
            writeGate: (_, _) =>
            {
                writeStarted.Set();
                releaseWrite.Wait(TimeSpan.FromSeconds(5));
            },
            onReadThread: null);

        var service = new AudioBrightnessService((_, _) => { }, backend, enableAudioHardware: false);
        Task t1 = service.SetBrightnessAsync(0.30);
        Assert.True(writeStarted.Wait(TimeSpan.FromSeconds(5)));
        Task t2 = service.SetBrightnessAsync(0.90);

        Task disposeTask = Task.Run(() => service.Dispose());
        releaseWrite.Set();

        await Task.WhenAll(t1, t2, disposeTask);
    }

    [Fact]
    public async Task SetTargetMonitorHandle_ConcurrentSwitch_IgnoresStaleProbeResult()
    {
        using var firstProbeEntered = new ManualResetEventSlim(initialState: false);
        using var releaseFirstProbe = new ManualResetEventSlim(initialState: false);
        var backend = new MonitorSpecificBrightnessBackend(handle =>
        {
            if (handle == new nint(10))
            {
                firstProbeEntered.Set();
                releaseFirstProbe.Wait(TimeSpan.FromSeconds(5));
                return (Supported: true, Brightness: 0.45);
            }

            return (Supported: false, Brightness: 0.0);
        });

        using var service = new AudioBrightnessService(
            pushToIsland: (_, _) => { },
            brightnessBackend: backend,
            enableAudioHardware: false);

        service.SetTargetMonitorHandle(new nint(10));
        Assert.True(firstProbeEntered.Wait(TimeSpan.FromSeconds(5)));

        // Switch target monitor while monitor 10 probe is blocked; monitor 20 does not support DDC/CI.
        service.SetTargetMonitorHandle(new nint(20));

        releaseFirstProbe.Set();
        await service.WaitForPendingProbeAsync();

        Assert.False(service.IsBrightnessSupported);
    }

    [Theory]
    [InlineData(typeof(FormatException))]
    [InlineData(typeof(OverflowException))]
    [InlineData(typeof(ObjectDisposedException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public void WmiBrightnessEventSubscription_HandlesThreadExceptionsWithoutCrashingHost(Type exceptionType)
    {
        using var entered = new ManualResetEventSlim(initialState: false);
        Exception toThrow = exceptionType == typeof(ObjectDisposedException)
            ? new ObjectDisposedException("WmiTest")
            : (Exception)Activator.CreateInstance(exceptionType, "Simulated WMI error")!;

        using var subscription = new AudioBrightnessService.WmiBrightnessInterop.WmiBrightnessEventSubscription(
            onChanged: _ => { },
            loopOverride: (_, _) =>
            {
                entered.Set();
                throw toThrow;
            });

        subscription.Start();
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        subscription.Dispose();
        Assert.True(subscription.IsCancellationSourceDisposed);
    }

    [Fact]
    public void WmiBrightnessEventSubscription_DisposeDoesNotDisposeCtsWhenJoinTimesOut()
    {
        using var loopStarted = new ManualResetEventSlim(initialState: false);
        using var releaseLoop = new ManualResetEventSlim(initialState: false);
        using var loopExited = new ManualResetEventSlim(initialState: false);
        bool tokenCancelledAfterTimeout = false;

        var subscription = new AudioBrightnessService.WmiBrightnessInterop.WmiBrightnessEventSubscription(
            onChanged: _ => { },
            loopOverride: (token, _) =>
            {
                loopStarted.Set();
                releaseLoop.Wait(TimeSpan.FromSeconds(5));
                tokenCancelledAfterTimeout = token.IsCancellationRequested;
                loopExited.Set();
            },
            joinTimeoutMs: 25);

        subscription.Start();
        Assert.True(loopStarted.Wait(TimeSpan.FromSeconds(5)));

        // Dispose while thread is still blocked; Join times out so _cts must remain undisposed.
        subscription.Dispose();
        Assert.False(subscription.IsCancellationSourceDisposed);

        releaseLoop.Set();
        Assert.True(loopExited.Wait(TimeSpan.FromSeconds(5)));
        Assert.True(tokenCancelledAfterTimeout);
    }

    [Fact]
    public async Task PublishCurrentStateAndStateUpdated_ReportBrightnessSupportedAndValuesOnProbeCompletion()
    {
        List<(string Type, object Payload)> pushes = [];
        List<SystemAudioBrightnessPayload> stateEvents = [];
        var supportedBackend = new FakeSupportedBrightnessBackend(initialBrightness: 0.62);

        using var supportedService = new AudioBrightnessService(
            pushToIsland: (t, p) => pushes.Add((t, p)),
            brightnessBackend: supportedBackend,
            enableAudioHardware: false);
        supportedService.StateUpdated += s => stateEvents.Add(s);

        supportedService.Start();
        await supportedService.WaitForPendingProbeAsync();

        SystemAudioBrightnessPayload probed = Assert.Single(stateEvents);
        Assert.True(probed.BrightnessSupported);
        Assert.Equal(62, probed.BrightnessPercent);
        Assert.Null(probed.VolumePercent);

        supportedService.PublishCurrentState();
        Assert.Contains(pushes, p =>
            p.Type == "system:audioBrightness" &&
            p.Payload is SystemAudioBrightnessPayload snap &&
            snap.BrightnessSupported &&
            snap.BrightnessPercent == 62);

        // Unsupported display emits BrightnessSupported = false cleanly.
        List<SystemAudioBrightnessPayload> unsupportedEvents = [];
        using var unsupportedService = new AudioBrightnessService(
            pushToIsland: (_, _) => { },
            brightnessBackend: new UnsupportedBrightnessBackend(),
            enableAudioHardware: false);
        unsupportedService.StateUpdated += s => unsupportedEvents.Add(s);

        unsupportedService.Start();
        await unsupportedService.WaitForPendingProbeAsync();

        SystemAudioBrightnessPayload unsupportedSnap = Assert.Single(unsupportedEvents);
        Assert.False(unsupportedSnap.BrightnessSupported);
        Assert.Null(unsupportedSnap.BrightnessPercent);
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

    private sealed class BlockingBrightnessBackend(
        ManualResetEventSlim? readGate,
        Action<double, nint>? writeGate,
        Action<int>? onReadThread) : AudioBrightnessService.IBrightnessBackend
    {
        public List<double> WriteHistory { get; } = [];
        public double CurrentBrightness { get; private set; } = 0.50;

        public bool TryReadBrightness(nint preferredMonitorHandle, out double normalizedBrightness)
        {
            onReadThread?.Invoke(Environment.CurrentManagedThreadId);
            readGate?.Wait(TimeSpan.FromSeconds(5));
            normalizedBrightness = CurrentBrightness;
            return true;
        }

        public bool TrySetBrightness(nint preferredMonitorHandle, double normalizedBrightness)
        {
            writeGate?.Invoke(normalizedBrightness, preferredMonitorHandle);
            CurrentBrightness = normalizedBrightness;
            WriteHistory.Add(normalizedBrightness);
            return true;
        }

        public IDisposable? SubscribeExternalChanges(Action<double> onExternalBrightnessChanged) => null;
    }

    private sealed class MonitorSpecificBrightnessBackend(
        Func<nint, (bool Supported, double Brightness)> onRead) : AudioBrightnessService.IBrightnessBackend
    {
        public bool TryReadBrightness(nint preferredMonitorHandle, out double normalizedBrightness)
        {
            (bool supported, double brightness) = onRead(preferredMonitorHandle);
            normalizedBrightness = brightness;
            return supported;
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

    [Theory]
    [InlineData("Headphones (Sony WH-1000XM5)", "bluetooth")]
    [InlineData("AirPods Pro Hands-Free AG Audio", "bluetooth")]
    [InlineData("HyperX Cloud Headphones", "headphones")]
    [InlineData("LG ULTRAGEAR (NVIDIA High Definition Audio)", "hdmi")]
    [InlineData("Speakers (Realtek(R) Audio)", "speaker")]
    [InlineData(null, "speaker")]
    public void CoreAudioEndpointClient_ClassifyAudioOutputKind_DistinguishesOutputTypes(
        string? deviceName,
        string expectedKind)
    {
        Assert.Equal(
            expectedKind,
            MyPartner.Host.Interop.CoreAudioEndpointClient.ClassifyAudioOutputKind(deviceName));
    }
}
