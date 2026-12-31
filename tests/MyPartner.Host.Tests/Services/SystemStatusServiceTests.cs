using MyPartner.Host.Interop;
using MyPartner.Host.Services;
using Xunit;
using FormsBatteryChargeStatus = System.Windows.Forms.BatteryChargeStatus;
using FormsPowerLineStatus = System.Windows.Forms.PowerLineStatus;

namespace MyPartner.Host.Tests.Services;

public sealed class SystemStatusServiceTests
{
    [Fact]
    public void ComputeCpuPercent_SubtractsIdleFromKernelAndHandlesEdgeCases()
    {
        // Kernel=1500 (includes Idle=1000), User=500 -> Total = 1500+500 = 2000, Busy = 2000-1000 = 1000 -> 50%
        double fifty = SystemStatusService.ComputeCpuPercent(
            prevIdle: 1000, prevKernel: 2000, prevUser: 1000,
            curIdle: 2000, curKernel: 3500, curUser: 1500);
        Assert.Equal(50.0, fifty, precision: 1);

        // Zero busy time -> 0%
        double zero = SystemStatusService.ComputeCpuPercent(
            prevIdle: 100, prevKernel: 100, prevUser: 0,
            curIdle: 600, curKernel: 600, curUser: 0);
        Assert.Equal(0.0, zero, precision: 1);

        // Zero delta or counter wrap -> safe 0%
        Assert.Equal(0.0, SystemStatusService.ComputeCpuPercent(100, 200, 50, 100, 200, 50));
        Assert.Equal(0.0, SystemStatusService.ComputeCpuPercent(500, 1000, 200, 100, 200, 50));
    }

    [Fact]
    public void ComputeMemoryGb_CalculatesUsedAndTotalWithGuardAgainstUnderflow()
    {
        const ulong oneGb = 1024UL * 1024UL * 1024UL;
        (double used, double total) = SystemStatusService.ComputeMemoryGb(16UL * oneGb, 6UL * oneGb);

        Assert.Equal(10.0, used, precision: 2);
        Assert.Equal(16.0, total, precision: 2);

        (double underflowUsed, double underflowTotal) = SystemStatusService.ComputeMemoryGb(8UL * oneGb, 10UL * oneGb);
        Assert.Equal(0.0, underflowUsed, precision: 2);
        Assert.Equal(8.0, underflowTotal, precision: 2);
    }

    [Fact]
    public void ComputeNetworkThroughputKbps_ComputesKilobytesPerSecondAndGuardsResets()
    {
        // 204800 bytes received in 2s = 100 KB/s; 51200 bytes sent in 2s = 25 KB/s.
        (double up, double down) = SystemStatusService.ComputeNetworkThroughputKbps(
            prevRxBytes: 1_000_000,
            prevTxBytes: 500_000,
            curRxBytes: 1_204_800,
            curTxBytes: 551_200,
            elapsedSeconds: 2.0);

        Assert.Equal(25.0, up, precision: 1);
        Assert.Equal(100.0, down, precision: 1);

        // Counter reset or non-positive elapsed time yields 0 cleanly.
        Assert.Equal((0.0, 0.0), SystemStatusService.ComputeNetworkThroughputKbps(5000, 5000, 1000, 2000, 2.0));
        Assert.Equal((0.0, 0.0), SystemStatusService.ComputeNetworkThroughputKbps(1000, 1000, 2000, 2000, 0.0));
    }

    [Fact]
    public void BatteryMonitorState_HandlesDesktopNoBatteryAcSwitchAndSingleLowBatteryAlert()
    {
        // Desktop without battery never fires battery transients.
        var desktopState = new SystemStatusService.BatteryMonitorState();
        var desktopInitial = SystemStatusService.EvaluateBatterySnapshot(
            FormsPowerLineStatus.Online,
            1.0f,
            FormsBatteryChargeStatus.NoSystemBattery);
        Assert.False(desktopInitial.HasBattery);
        Assert.Null(desktopState.ProcessSample(desktopInitial));

        // Laptop starts at 35% on battery -> records baseline without startup toast.
        var laptopState = new SystemStatusService.BatteryMonitorState();
        var baseline = SystemStatusService.EvaluateBatterySnapshot(
            FormsPowerLineStatus.Offline,
            0.35f,
            FormsBatteryChargeStatus.Low);
        Assert.True(baseline.HasBattery);
        Assert.False(baseline.IsCharging);
        Assert.Equal(35, baseline.BatteryPercent);
        Assert.Null(laptopState.ProcessSample(baseline));

        // Drops to 20% -> emits low-battery HUD once.
        TransientHudPayload? low20 = laptopState.ProcessSample(
            SystemStatusService.EvaluateBatterySnapshot(FormsPowerLineStatus.Offline, 0.20f, FormsBatteryChargeStatus.Low));
        Assert.NotNull(low20);
        Assert.Equal("battery", low20!.Kind);
        Assert.False(low20.Charging);
        Assert.Contains("20%", low20.Label);

        // Further drop to 19% or brief bump to 21% -> does NOT re-emit low-battery spam.
        Assert.Null(laptopState.ProcessSample(
            SystemStatusService.EvaluateBatterySnapshot(FormsPowerLineStatus.Offline, 0.19f, FormsBatteryChargeStatus.Low)));
        Assert.Null(laptopState.ProcessSample(
            SystemStatusService.EvaluateBatterySnapshot(FormsPowerLineStatus.Offline, 0.21f, FormsBatteryChargeStatus.Low)));
        Assert.Null(laptopState.ProcessSample(
            SystemStatusService.EvaluateBatterySnapshot(FormsPowerLineStatus.Offline, 0.20f, FormsBatteryChargeStatus.Low)));

        // Plugging in AC emits charging switch HUD and resets low-battery latch.
        TransientHudPayload? acPlugged = laptopState.ProcessSample(
            SystemStatusService.EvaluateBatterySnapshot(FormsPowerLineStatus.Online, 0.20f, FormsBatteryChargeStatus.Charging));
        Assert.NotNull(acPlugged);
        Assert.True(acPlugged!.Charging);
    }

    [Fact]
    public void FormatBluetoothHudItem_FormatsConnectBatteryAndDisconnectPayloads()
    {
        TransientHudPayload connectedWithBattery = SystemStatusService.FormatBluetoothHudItem("AirPods Pro", isConnected: true, batteryPercent: 85);
        Assert.Equal("bluetooth", connectedWithBattery.Kind);
        Assert.Equal("AirPods Pro", connectedWithBattery.DeviceName);
        Assert.Equal("Connected · 85%", connectedWithBattery.Label);
        Assert.Equal(0.85, connectedWithBattery.Value!.Value, precision: 2);

        TransientHudPayload connectedNoBattery = SystemStatusService.FormatBluetoothHudItem("MX Master 3S", isConnected: true, batteryPercent: null);
        Assert.Equal("MX Master 3S", connectedNoBattery.DeviceName);
        Assert.Equal("Connected", connectedNoBattery.Label);
        Assert.Null(connectedNoBattery.Value);

        TransientHudPayload disconnected = SystemStatusService.FormatBluetoothHudItem("AirPods Pro", isConnected: false, batteryPercent: 85);
        Assert.Equal("Disconnected", disconnected.Label);
        Assert.Null(disconnected.Value);
    }

    [Theory]
    [InlineData(FormsPowerLineStatus.Offline, 0.85f, FormsBatteryChargeStatus.High, true, false, 85)]
    [InlineData(FormsPowerLineStatus.Offline, 0.15f, FormsBatteryChargeStatus.Low, true, false, 15)]
    [InlineData(FormsPowerLineStatus.Offline, 0.04f, FormsBatteryChargeStatus.Critical, true, false, 4)]
    [InlineData(FormsPowerLineStatus.Online, 0.62f, FormsBatteryChargeStatus.Charging, true, true, 62)]
    [InlineData(FormsPowerLineStatus.Online, 1.0f, FormsBatteryChargeStatus.NoSystemBattery, false, true, 100)]
    [InlineData(FormsPowerLineStatus.Online, 1.0f, FormsBatteryChargeStatus.Unknown, false, true, 100)]
    public void EvaluateBatterySnapshot_HandlesAllWindowsBatteryFlags(
        FormsPowerLineStatus line,
        float pct,
        FormsBatteryChargeStatus flags,
        bool expectedHasBattery,
        bool expectedCharging,
        int expectedPct)
    {
        SystemStatusService.BatterySnapshot snap = SystemStatusService.EvaluateBatterySnapshot(line, pct, flags);
        Assert.Equal(expectedHasBattery, snap.HasBattery);
        Assert.Equal(expectedCharging, snap.IsCharging);
        Assert.Equal(expectedPct, snap.BatteryPercent);
    }

    [Fact]
    public void PublishCurrentState_EmitsValidSystemPulseSnapshot()
    {
        List<(string Type, object Payload)> pushes = [];
        using var service = new SystemStatusService((t, p) => pushes.Add((t, p)));

        service.PublishCurrentState();

        (string Type, object Payload) pulsePush = Assert.Single(pushes, p => p.Type == "system:pulse");
        SystemPulsePayload pulse = Assert.IsType<SystemPulsePayload>(pulsePush.Payload);
        Assert.InRange(pulse.CpuPercent, 0.0, 100.0);
        Assert.True(pulse.RamTotalGb >= 0.0);
        Assert.True(pulse.RamUsedGb >= 0.0);
        Assert.InRange(pulse.BatteryPercent, 0, 100);
        Assert.True(pulse.NetUpKbps >= 0.0);
        Assert.True(pulse.NetDownKbps >= 0.0);
        Assert.Contains(pushes, p => p.Type == "system:bluetooth");
    }

    [Fact]
    public void CapsLockMonitorState_DetectsTransitionsSuppressesRepeatsAndRespectsHudToggle()
    {
        var state = new SystemStatusService.CapsLockMonitorState();

        // Initial baseline never emits startup toast.
        Assert.Null(state.ProcessSample(currentCapsLock: false, systemHudEnabled: true));

        // Unchanged state does not emit.
        Assert.Null(state.ProcessSample(currentCapsLock: false, systemHudEnabled: true));

        // Flip ON emits Caps Lock On.
        TransientHudPayload? onHud = state.ProcessSample(currentCapsLock: true, systemHudEnabled: true);
        Assert.NotNull(onHud);
        Assert.Equal("keyState", onHud!.Kind);
        Assert.Equal("Caps Lock On", onHud.Label);

        // Key auto-repeat while held does not duplicate toast.
        Assert.Null(state.ProcessSample(currentCapsLock: true, systemHudEnabled: true));

        // Flip OFF while HUD disabled updates state cleanly without emitting.
        Assert.Null(state.ProcessSample(currentCapsLock: false, systemHudEnabled: false));
        Assert.Null(state.ProcessSample(currentCapsLock: false, systemHudEnabled: true));

        // Flip ON again while HUD enabled emits Caps Lock On.
        TransientHudPayload? onAgain = state.ProcessSample(currentCapsLock: true, systemHudEnabled: true);
        Assert.NotNull(onAgain);
        Assert.Equal("Caps Lock On", onAgain!.Label);

        // Flip OFF emits Caps Lock Off.
        TransientHudPayload? offHud = state.ProcessSample(currentCapsLock: false, systemHudEnabled: true);
        Assert.NotNull(offHud);
        Assert.Equal("Caps Lock Off", offHud!.Label);
    }

    [Theory]
    [InlineData(0, Win32Interop.WM_KEYDOWN, (uint)Win32Interop.VK_CAPITAL, true)]
    [InlineData(0, Win32Interop.WM_SYSKEYDOWN, (uint)Win32Interop.VK_CAPITAL, true)]
    [InlineData(0, Win32Interop.WM_KEYUP, (uint)Win32Interop.VK_CAPITAL, true)]
    [InlineData(0, Win32Interop.WM_SYSKEYUP, (uint)Win32Interop.VK_CAPITAL, true)]
    [InlineData(-1, Win32Interop.WM_KEYDOWN, (uint)Win32Interop.VK_CAPITAL, false)]
    [InlineData(0, Win32Interop.WM_KEYDOWN, 0x41u, false)]
    [InlineData(0, 0x0200, (uint)Win32Interop.VK_CAPITAL, false)]
    public void ShouldEvaluateCapsLockForHookEvent_MatchesOnlyCapsLockKeyTransitions(
        int nCode,
        int msg,
        uint vkCode,
        bool expected)
    {
        Assert.Equal(expected, SystemStatusService.ShouldEvaluateCapsLockForHookEvent(nCode, msg, vkCode));
    }

    [Fact]
    public void StartAndDispose_WithoutUiDispatcher_CompletesCleanlyAndIdempotently()
    {
        using var service = new SystemStatusService((_, _) => { });
        service.Start();
        service.UpdateSettings(HostSettingsSnapshot.Default with { SystemHudEnabled = false });
        service.PublishCurrentState();
        service.Dispose();
        service.Dispose();
    }

    [Fact]
    public void BuildConnectedBluetoothList_FiltersAndSortsConnectedAccessoriesWithBattery()
    {
        var map = new Dictionary<string, SystemStatusService.BluetoothDeviceState>
        {
            ["bt-1"] = new("Sony WH-1000XM5", IsConnected: true, ContainerId: Guid.NewGuid(), BatteryPercent: 85),
            ["bt-2"] = new("Offline Buds", IsConnected: false, ContainerId: Guid.NewGuid(), BatteryPercent: 40),
            ["bt-3"] = new("AirPods Pro", IsConnected: true, ContainerId: null, BatteryPercent: null),
        };

        IReadOnlyList<BluetoothDevicePayload> list = SystemStatusService.BuildConnectedBluetoothList(map);
        Assert.Equal(2, list.Count);
        Assert.Equal("AirPods Pro", list[0].Name);
        Assert.Null(list[0].BatteryPercent);
        Assert.Equal("Sony WH-1000XM5", list[1].Name);
        Assert.Equal(85, list[1].BatteryPercent);
    }

    [Fact]
    public void FastShutdownAndImmediateUnhook_CompleteQuicklyAndIdempotently()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();

        var systemStatus = new SystemStatusService((_, _) => { });
        systemStatus.UnhookKeyboardHookImmediate();
        systemStatus.UnhookKeyboardHookImmediate();
        systemStatus.Dispose(skipSystemEventsUnsubscribe: true, fastShutdown: true);
        systemStatus.Dispose(skipSystemEventsUnsubscribe: true, fastShutdown: true);

        var privacy = new PrivacyIndicatorService((_, _) => { });
        privacy.Dispose(fastShutdown: true);
        privacy.Dispose(fastShutdown: true);

        var audioBrightness = new AudioBrightnessService((_, _) => { }, new NoOpBrightnessBackend(), enableAudioHardware: false);
        audioBrightness.Dispose(fastShutdown: true);
        audioBrightness.Dispose(fastShutdown: true);

        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 200, $"Expected fast shutdown < 200ms, took {sw.ElapsedMilliseconds}ms.");
    }

    private sealed class NoOpBrightnessBackend : AudioBrightnessService.IBrightnessBackend
    {
        public bool TryReadBrightness(nint preferredMonitorHandle, out double normalizedBrightness)
        {
            normalizedBrightness = 0;
            return false;
        }

        public bool TrySetBrightness(nint preferredMonitorHandle, double normalizedBrightness) => false;

        public IDisposable? SubscribeExternalChanges(Action<double> onExternalBrightnessChanged) => null;
    }
}
