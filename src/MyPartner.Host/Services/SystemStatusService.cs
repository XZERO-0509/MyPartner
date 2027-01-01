using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32;
using MyPartner.Host.Interop;
using Windows.Devices.Enumeration;
using FormsBatteryChargeStatus = System.Windows.Forms.BatteryChargeStatus;
using FormsPowerLineStatus = System.Windows.Forms.PowerLineStatus;
using FormsPowerStatus = System.Windows.Forms.PowerStatus;
using FormsSystemInformation = System.Windows.Forms.SystemInformation;

namespace MyPartner.Host.Services;

/// <summary>
/// Monitors battery/AC power status, Bluetooth device connect/disconnect events, Caps Lock &amp; microphone
/// mute key-state changes (<c>hud:transient</c>), and lightweight 2-second CPU/RAM/Battery/Network telemetry
/// (<c>system:pulse</c>).
/// </summary>
internal sealed class SystemStatusService : IDisposable
{
    private const string BluetoothBatteryPropertyKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    private const string IsConnectedPropertyKey = "System.Devices.Aep.IsConnected";
    private const string ContainerIdPropertyKey = "System.Devices.Aep.ContainerId";
    private const string BluetoothAqsFilter =
        "(System.Devices.Aep.ProtocolId:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\" OR " +
        "System.Devices.Aep.ProtocolId:=\"{bb7bb05e-5972-42b5-94fc-76eaa7084d49}\") AND " +
        "System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#True";

    private readonly Action<string, object> _pushToIsland;
    private readonly Dispatcher? _uiDispatcher;
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly CancellationToken _lifeToken;
    private readonly object _stateLock = new();
    private readonly BatteryMonitorState _batteryState = new();
    private readonly CapsLockMonitorState _capsLockState = new();
    private readonly Dictionary<string, BluetoothDeviceState> _bluetoothDevices = new(StringComparer.OrdinalIgnoreCase);

    private Win32Interop.LowLevelKeyboardProc? _keyboardHookProc;
    private nint _keyboardHookHandle;
    private int _capsCheckQueued;

    private CoreAudioEndpointClient? _captureAudioClient;
    private DeviceWatcher? _bluetoothWatcher;
    private bool _bluetoothInitialEnumerationDone;
    private bool _powerEventsSubscribed;

    private readonly SemaphoreSlim _pulseWakeup = new(0);
    private bool _systemHudEnabled = true;
    private volatile bool _isIslandExpanded;
    private volatile bool _needsCompactCpuPulse;
    private bool _started;
    private volatile bool _disposed;

    private bool _lastMicMuted;
    private bool _hasMicBaseline;

    private bool _hasCpuBaseline;
    private ulong _prevIdleTicks;
    private ulong _prevKernelTicks;
    private ulong _prevUserTicks;

    private bool _hasNetBaseline;
    private long _prevRxBytes;
    private long _prevTxBytes;
    private long _prevNetTimestamp;
    private long _lastBtBatteryRefreshTickMs;

    private SystemPulsePayload? _latestPulse;
    private Task? _pulseLoopTask;

    public SystemStatusService(Action<string, object> pushToIsland, Dispatcher? uiDispatcher = null)
    {
        _pushToIsland = pushToIsland ?? throw new ArgumentNullException(nameof(pushToIsland));
        _uiDispatcher = uiDispatcher;
        _lifeToken = _disposeCts.Token;
    }

    public void Start()
    {
        lock (_stateLock)
        {
            if (_disposed || _started)
            {
                return;
            }

            _started = true;
        }

        // Baseline Battery without emitting a startup toast.
        BatterySnapshot initialBattery = ReadCurrentBatterySnapshot();
        _ = _batteryState.ProcessSample(initialBattery);
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        bool keepPowerSubscription = false;
        lock (_stateLock)
        {
            if (!_disposed)
            {
                _powerEventsSubscribed = true;
                keepPowerSubscription = true;
            }
        }

        if (!keepPowerSubscription)
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            return;
        }

        // Baseline CPU counters (fast syscall) and hook Caps Lock (non-blocking BeginInvoke).
        if (TryReadSystemTimes(out ulong idle, out ulong kernel, out ulong user))
        {
            _prevIdleTicks = idle;
            _prevKernelTicks = kernel;
            _prevUserTicks = user;
            _hasCpuBaseline = true;
        }

        StartCapsLockKeyboardHook();

        // Offload cross-process svchost RPCs (NetworkInterface, Core Audio, Bluetooth DeviceWatcher) off the UI thread.
        _ = Task.Run(() => InitializeSlowMonitors(_lifeToken));

        _pulseLoopTask = RunSystemPulseLoopAsync(_lifeToken);
    }

    private void InitializeSlowMonitors(CancellationToken cancellationToken)
    {
        if (_disposed || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        try
        {
            (long rx, long tx) = ReadTotalNetworkBytes();
            lock (_stateLock)
            {
                if (_disposed)
                {
                    return;
                }

                _prevRxBytes = rx;
                _prevTxBytes = tx;
                _prevNetTimestamp = Stopwatch.GetTimestamp();
                _hasNetBaseline = true;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"SystemStatusService initial network baseline failed: {ex.Message}");
        }

        if (_disposed || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        StartMicMuteMonitor();

        if (_disposed || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        StartBluetoothWatcher();
    }

    public void UpdateSettings(HostSettingsSnapshot settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        bool wakeup = false;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _systemHudEnabled = settings.SystemHudEnabled;
            bool nextCompactPulse = string.Equals(settings.IdleDisplay, "clockPulse", StringComparison.OrdinalIgnoreCase);
            if (!_needsCompactCpuPulse && nextCompactPulse)
            {
                wakeup = true;
            }

            _needsCompactCpuPulse = nextCompactPulse;
        }

        if (wakeup)
        {
            SignalPulseLoop();
        }
    }

    public void SetIslandExpanded(bool expanded)
    {
        if (_disposed || _isIslandExpanded == expanded)
        {
            return;
        }

        _isIslandExpanded = expanded;
        if (expanded)
        {
            SignalPulseLoop();
            if (Environment.TickCount64 - Volatile.Read(ref _lastBtBatteryRefreshTickMs) >= 10_000 &&
                HasConnectedBluetoothDevicesWithContainer())
            {
                _ = RefreshConnectedBluetoothBatteriesAsync(_lifeToken);
            }
        }
    }

    private void SignalPulseLoop()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _ = _pulseWakeup.Release();
        }
        catch (SemaphoreFullException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private TimeSpan GetPulseInterval() =>
        _isIslandExpanded
            ? TimeSpan.FromSeconds(2)
            : _needsCompactCpuPulse
                ? TimeSpan.FromSeconds(5)
                : TimeSpan.FromSeconds(10);

    public void PublishCurrentState()
    {
        SystemPulsePayload? snapshot;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            snapshot = _latestPulse;
        }

        snapshot ??= SampleSystemPulse();
        SafePush("system:pulse", snapshot);
        PublishConnectedBluetoothSnapshot();
    }

    internal static double ComputeCpuPercent(
        ulong prevIdle,
        ulong prevKernel,
        ulong prevUser,
        ulong curIdle,
        ulong curKernel,
        ulong curUser)
    {
        if (curIdle < prevIdle || curKernel < prevKernel || curUser < prevUser)
        {
            return 0.0;
        }

        ulong idleDelta = curIdle - prevIdle;
        ulong kernelDelta = curKernel - prevKernel;
        ulong userDelta = curUser - prevUser;
        ulong totalDelta = kernelDelta + userDelta;

        if (totalDelta == 0)
        {
            return 0.0;
        }

        // Windows GetSystemTimes lpKernelTime includes lpIdleTime.
        ulong busyDelta = totalDelta > idleDelta ? totalDelta - idleDelta : 0;
        double pct = (busyDelta * 100.0) / totalDelta;
        return Math.Round(Math.Clamp(pct, 0.0, 100.0), 1);
    }

    internal static (double UsedGb, double TotalGb) ComputeMemoryGb(ulong totalPhysBytes, ulong availPhysBytes)
    {
        const double bytesPerGb = 1024.0 * 1024.0 * 1024.0;
        double totalGb = Math.Round(totalPhysBytes / bytesPerGb, 2);
        ulong usedBytes = totalPhysBytes >= availPhysBytes ? totalPhysBytes - availPhysBytes : 0;
        double usedGb = Math.Round(usedBytes / bytesPerGb, 2);
        return (usedGb, totalGb);
    }

    internal static (double UpKbps, double DownKbps) ComputeNetworkThroughputKbps(
        long prevRxBytes,
        long prevTxBytes,
        long curRxBytes,
        long curTxBytes,
        double elapsedSeconds)
    {
        if (elapsedSeconds <= 0)
        {
            return (0.0, 0.0);
        }

        double upKbps = curTxBytes >= prevTxBytes
            ? (curTxBytes - prevTxBytes) / 1024.0 / elapsedSeconds
            : 0.0;
        double downKbps = curRxBytes >= prevRxBytes
            ? (curRxBytes - prevRxBytes) / 1024.0 / elapsedSeconds
            : 0.0;

        return (Math.Round(Math.Max(0.0, upKbps), 1), Math.Round(Math.Max(0.0, downKbps), 1));
    }

    internal static BatterySnapshot EvaluateBatterySnapshot(
        FormsPowerLineStatus powerLineStatus,
        float batteryLifePercent,
        FormsBatteryChargeStatus chargeStatus)
    {
        bool hasBattery = chargeStatus != FormsBatteryChargeStatus.Unknown &&
                          (chargeStatus & FormsBatteryChargeStatus.NoSystemBattery) == 0;

        bool isCharging = powerLineStatus == FormsPowerLineStatus.Online ||
                          (chargeStatus & FormsBatteryChargeStatus.Charging) != 0;

        if (!hasBattery)
        {
            return new BatterySnapshot(HasBattery: false, IsCharging: true, BatteryPercent: 100);
        }

        double safePct = double.IsFinite(batteryLifePercent) ? batteryLifePercent * 100.0 : 100.0;
        int batteryPercent = Math.Clamp((int)Math.Round(safePct), 0, 100);
        return new BatterySnapshot(HasBattery: true, IsCharging: isCharging, BatteryPercent: batteryPercent);
    }

    internal static TransientHudPayload FormatBluetoothHudItem(string deviceName, bool isConnected, int? batteryPercent)
    {
        string safeName = string.IsNullOrWhiteSpace(deviceName) ? "Bluetooth Device" : deviceName.Trim();
        if (!isConnected)
        {
            return new TransientHudPayload(
                Kind: "bluetooth",
                Label: "Disconnected",
                DeviceName: safeName);
        }

        if (batteryPercent is >= 0 and <= 100)
        {
            return new TransientHudPayload(
                Kind: "bluetooth",
                Label: $"Connected · {batteryPercent.Value}%",
                Value: Math.Round(batteryPercent.Value / 100.0, 2),
                DeviceName: safeName);
        }

        return new TransientHudPayload(
            Kind: "bluetooth",
            Label: "Connected",
            DeviceName: safeName);
    }

    private void StartMicMuteMonitor()
    {
        try
        {
            var client = new CoreAudioEndpointClient(EDataFlow.Capture, ERole.Multimedia);
            client.VolumeChanged += OnCaptureVolumeChanged;
            client.DefaultDeviceChanged += OnDefaultCaptureDeviceChanged;

            if (client.Initialize() && client.TryGetVolumeState(out _, out bool muted))
            {
                lock (_stateLock)
                {
                    _lastMicMuted = muted;
                    _hasMicBaseline = true;
                }
            }

            lock (_stateLock)
            {
                if (_disposed)
                {
                    client.Dispose();
                    return;
                }

                _captureAudioClient = client;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"SystemStatusService mic monitor init failed: {ex.Message}");
        }
    }

    private void StartBluetoothWatcher()
    {
        try
        {
            string[] requestedProps =
            [
                IsConnectedPropertyKey,
                ContainerIdPropertyKey,
                BluetoothBatteryPropertyKey,
            ];

            DeviceWatcher watcher = DeviceInformation.CreateWatcher(
                BluetoothAqsFilter,
                requestedProps,
                DeviceInformationKind.AssociationEndpoint);

            watcher.Added += OnBluetoothDeviceAdded;
            watcher.Updated += OnBluetoothDeviceUpdated;
            watcher.Removed += OnBluetoothDeviceRemoved;
            watcher.EnumerationCompleted += OnBluetoothEnumerationCompleted;

            lock (_stateLock)
            {
                if (_disposed)
                {
                    UnhookBluetoothWatcher(watcher);
                    return;
                }

                _bluetoothWatcher = watcher;
            }

            watcher.Start();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Bluetooth DeviceWatcher unavailable: {ex.Message}");
        }
    }

    private void OnBluetoothEnumerationCompleted(DeviceWatcher sender, object args)
    {
        List<(string Id, Guid? ContainerId)> toLookup = [];
        lock (_stateLock)
        {
            _bluetoothInitialEnumerationDone = true;
            foreach ((string id, BluetoothDeviceState st) in _bluetoothDevices)
            {
                if (st.IsConnected && !st.BatteryPercent.HasValue && st.ContainerId.HasValue)
                {
                    toLookup.Add((id, st.ContainerId));
                }
            }
        }

        PublishConnectedBluetoothSnapshot();

        foreach ((string id, Guid? containerId) in toLookup)
        {
            _ = LookupAndStoreBatteryAsync(id, containerId!.Value, notifyHudName: null, _lifeToken);
        }
    }

    private void OnBluetoothDeviceAdded(DeviceWatcher sender, DeviceInformation deviceInfo)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            bool isConnected = TryGetPropertyBool(deviceInfo.Properties, IsConnectedPropertyKey) ?? false;
            Guid? containerId = TryGetPropertyGuid(deviceInfo.Properties, ContainerIdPropertyKey);
            int? batteryPct = TryGetPropertyByteInt(deviceInfo.Properties, BluetoothBatteryPropertyKey);
            string name = string.IsNullOrWhiteSpace(deviceInfo.Name) ? "Bluetooth Device" : deviceInfo.Name.Trim();

            bool shouldNotify;
            bool shouldPublishList;
            lock (_stateLock)
            {
                if (_disposed)
                {
                    return;
                }

                _bluetoothDevices[deviceInfo.Id] = new BluetoothDeviceState(name, isConnected, containerId, batteryPct);
                shouldNotify = _bluetoothInitialEnumerationDone && isConnected && _systemHudEnabled;
                shouldPublishList = _bluetoothInitialEnumerationDone && isConnected;
            }

            if (shouldPublishList)
            {
                PublishConnectedBluetoothSnapshot();
            }

            if (shouldNotify)
            {
                _ = EmitBluetoothHudWithBatteryLookupAsync(deviceInfo.Id, name, isConnected: true, batteryPct, containerId, _lifeToken);
            }
            else if (isConnected && !batteryPct.HasValue && containerId.HasValue)
            {
                _ = LookupAndStoreBatteryAsync(deviceInfo.Id, containerId.Value, notifyHudName: null, _lifeToken);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Bluetooth Added handler failed: {ex.Message}");
        }
    }

    private void OnBluetoothDeviceUpdated(DeviceWatcher sender, DeviceInformationUpdate deviceUpdate)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            bool? nextConnected = TryGetPropertyBool(deviceUpdate.Properties, IsConnectedPropertyKey);
            int? batteryPct = TryGetPropertyByteInt(deviceUpdate.Properties, BluetoothBatteryPropertyKey);
            Guid? updatedContainer = TryGetPropertyGuid(deviceUpdate.Properties, ContainerIdPropertyKey);

            string? notifyName = null;
            bool notifyConnected = false;
            Guid? containerId = null;
            bool changedSnapshot = false;

            lock (_stateLock)
            {
                if (_disposed)
                {
                    return;
                }

                if (!_bluetoothDevices.TryGetValue(deviceUpdate.Id, out BluetoothDeviceState? existing))
                {
                    return;
                }

                Guid? effectiveContainer = updatedContainer ?? existing.ContainerId;
                int? effectiveBattery = nextConnected == false
                    ? null
                    : (batteryPct ?? existing.BatteryPercent);
                bool effectiveConnected = nextConnected ?? existing.IsConnected;

                if (nextConnected.HasValue && nextConnected.Value != existing.IsConnected)
                {
                    _bluetoothDevices[deviceUpdate.Id] = existing with
                    {
                        IsConnected = nextConnected.Value,
                        ContainerId = effectiveContainer,
                        BatteryPercent = effectiveBattery,
                    };
                    changedSnapshot = true;

                    if (_bluetoothInitialEnumerationDone && _systemHudEnabled)
                    {
                        notifyName = existing.Name;
                        notifyConnected = nextConnected.Value;
                        containerId = effectiveContainer;
                    }
                }
                else if (effectiveContainer != existing.ContainerId || effectiveBattery != existing.BatteryPercent)
                {
                    _bluetoothDevices[deviceUpdate.Id] = existing with
                    {
                        ContainerId = effectiveContainer,
                        BatteryPercent = effectiveBattery,
                    };
                    changedSnapshot = effectiveConnected;
                }
            }

            if (changedSnapshot)
            {
                PublishConnectedBluetoothSnapshot();
            }

            if (notifyName is not null)
            {
                _ = EmitBluetoothHudWithBatteryLookupAsync(deviceUpdate.Id, notifyName, notifyConnected, batteryPct, containerId, _lifeToken);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Bluetooth Updated handler failed: {ex.Message}");
        }
    }

    private void OnBluetoothDeviceRemoved(DeviceWatcher sender, DeviceInformationUpdate deviceUpdate)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            string? notifyName = null;
            bool removedConnected = false;
            lock (_stateLock)
            {
                if (_disposed)
                {
                    return;
                }

                if (_bluetoothDevices.Remove(deviceUpdate.Id, out BluetoothDeviceState? existing))
                {
                    removedConnected = existing.IsConnected;
                    if (existing.IsConnected &&
                        _bluetoothInitialEnumerationDone &&
                        _systemHudEnabled)
                    {
                        notifyName = existing.Name;
                    }
                }
            }

            if (removedConnected)
            {
                PublishConnectedBluetoothSnapshot();
            }

            if (notifyName is not null)
            {
                SafePush("hud:transient", FormatBluetoothHudItem(notifyName, isConnected: false, batteryPercent: null));
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Bluetooth Removed handler failed: {ex.Message}");
        }
    }

    private void PublishConnectedBluetoothSnapshot()
    {
        IReadOnlyList<BluetoothDevicePayload> list;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            list = BuildConnectedBluetoothList(_bluetoothDevices);
        }

        SafePush("system:bluetooth", new { devices = list });
    }

    internal static IReadOnlyList<BluetoothDevicePayload> BuildConnectedBluetoothList(
        IReadOnlyDictionary<string, BluetoothDeviceState> devices)
    {
        if (devices.Count == 0)
        {
            return [];
        }

        var connected = new List<BluetoothDevicePayload>();
        foreach ((string id, BluetoothDeviceState state) in devices)
        {
            if (!state.IsConnected)
            {
                continue;
            }

            connected.Add(new BluetoothDevicePayload(id, state.Name, true, state.BatteryPercent));
        }

        connected.Sort(static (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        return connected;
    }

    private async Task LookupAndStoreBatteryAsync(
        string deviceId,
        Guid containerId,
        string? notifyHudName,
        CancellationToken cancellationToken,
        bool retryIfNull = true)
    {
        try
        {
            int? batteryPct = await TryLookupContainerBatteryPercentAsync(containerId, cancellationToken).ConfigureAwait(false);
            if (!batteryPct.HasValue && retryIfNull && !_disposed && !cancellationToken.IsCancellationRequested)
            {
                // Windows HFP/GATT battery properties often settle ~2s after initial BT connect.
                await Task.Delay(2500, cancellationToken).ConfigureAwait(false);
                batteryPct = await TryLookupContainerBatteryPercentAsync(containerId, cancellationToken).ConfigureAwait(false);
            }

            if (_disposed || cancellationToken.IsCancellationRequested || !batteryPct.HasValue)
            {
                return;
            }

            bool updated = false;
            lock (_stateLock)
            {
                if (!_disposed &&
                    _bluetoothDevices.TryGetValue(deviceId, out BluetoothDeviceState? existing) &&
                    existing.IsConnected &&
                    existing.BatteryPercent != batteryPct)
                {
                    _bluetoothDevices[deviceId] = existing with { BatteryPercent = batteryPct };
                    updated = true;
                }
            }

            if (updated)
            {
                PublishConnectedBluetoothSnapshot();
            }

            if (notifyHudName is not null && _systemHudEnabled)
            {
                SafePush("hud:transient", FormatBluetoothHudItem(notifyHudName, isConnected: true, batteryPct));
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Bluetooth battery lookup failed: {ex.Message}");
        }
    }

    private bool HasConnectedBluetoothDevicesWithContainer()
    {
        lock (_stateLock)
        {
            foreach (BluetoothDeviceState state in _bluetoothDevices.Values)
            {
                if (state.IsConnected && state.ContainerId.HasValue)
                {
                    return true;
                }
            }

            return false;
        }
    }

    internal async Task RefreshConnectedBluetoothBatteriesAsync(CancellationToken cancellationToken)
    {
        List<(string Id, Guid ContainerId)> targets = [];
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            foreach ((string id, BluetoothDeviceState state) in _bluetoothDevices)
            {
                if (state.IsConnected && state.ContainerId.HasValue)
                {
                    targets.Add((id, state.ContainerId.Value));
                }
            }
        }

        Volatile.Write(ref _lastBtBatteryRefreshTickMs, Environment.TickCount64);
        if (targets.Count == 0)
        {
            return;
        }

        bool anyUpdated = false;
        foreach ((string id, Guid containerId) in targets)
        {
            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            int? pct = await TryLookupContainerBatteryPercentAsync(containerId, cancellationToken).ConfigureAwait(false);
            if (!pct.HasValue)
            {
                continue;
            }

            lock (_stateLock)
            {
                if (_bluetoothDevices.TryGetValue(id, out BluetoothDeviceState? existing) &&
                    existing.IsConnected &&
                    existing.BatteryPercent != pct)
                {
                    _bluetoothDevices[id] = existing with { BatteryPercent = pct };
                    anyUpdated = true;
                }
            }
        }

        if (anyUpdated && !_disposed)
        {
            PublishConnectedBluetoothSnapshot();
        }
    }

    private async Task EmitBluetoothHudWithBatteryLookupAsync(
        string deviceId,
        string deviceName,
        bool isConnected,
        int? inlineBatteryPct,
        Guid? containerId,
        CancellationToken cancellationToken)
    {
        try
        {
            int? batteryPct = inlineBatteryPct;
            if (isConnected && !batteryPct.HasValue && containerId.HasValue)
            {
                batteryPct = await TryLookupContainerBatteryPercentAsync(containerId.Value, cancellationToken).ConfigureAwait(false);
                if (batteryPct.HasValue)
                {
                    lock (_stateLock)
                    {
                        if (!_disposed && _bluetoothDevices.TryGetValue(deviceId, out BluetoothDeviceState? existing))
                        {
                            _bluetoothDevices[deviceId] = existing with { BatteryPercent = batteryPct };
                        }
                    }

                    PublishConnectedBluetoothSnapshot();
                }
            }

            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            bool hudEnabled;
            lock (_stateLock)
            {
                hudEnabled = _systemHudEnabled;
            }

            if (hudEnabled)
            {
                SafePush("hud:transient", FormatBluetoothHudItem(deviceName, isConnected, batteryPct));
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Bluetooth battery lookup failed: {ex.Message}");
        }
    }

    private static async Task<int?> TryLookupContainerBatteryPercentAsync(Guid containerId, CancellationToken cancellationToken)
    {
        try
        {
            string deviceSelector = $"System.Devices.ContainerId:=\"{containerId:B}\"";
            DeviceInformationCollection devices = await DeviceInformation
                .FindAllAsync(deviceSelector, [BluetoothBatteryPropertyKey], DeviceInformationKind.Device)
                .AsTask(cancellationToken)
                .ConfigureAwait(false);

            foreach (DeviceInformation dev in devices)
            {
                int? pct = TryGetPropertyByteInt(dev.Properties, BluetoothBatteryPropertyKey);
                if (pct.HasValue)
                {
                    return pct.Value;
                }
            }

            string aepSelector = $"System.Devices.Aep.ContainerId:=\"{containerId:B}\"";
            DeviceInformationCollection endpoints = await DeviceInformation
                .FindAllAsync(aepSelector, [BluetoothBatteryPropertyKey], DeviceInformationKind.AssociationEndpoint)
                .AsTask(cancellationToken)
                .ConfigureAwait(false);

            foreach (DeviceInformation endpoint in endpoints)
            {
                int? pct = TryGetPropertyByteInt(endpoint.Properties, BluetoothBatteryPropertyKey);
                if (pct.HasValue)
                {
                    return pct.Value;
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or InvalidOperationException)
        {
            // Best-effort battery lookup only.
        }

        return null;
    }

    private void OnCaptureVolumeChanged(CoreAudioVolumeNotification notification)
    {
        TransientHudPayload? hudToEmit = null;

        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            if (_hasMicBaseline && _lastMicMuted != notification.IsMuted && _systemHudEnabled)
            {
                hudToEmit = new TransientHudPayload(
                    Kind: "keyState",
                    Label: notification.IsMuted ? "Mic Muted" : "Mic Unmuted",
                    Muted: notification.IsMuted);
            }

            _lastMicMuted = notification.IsMuted;
            _hasMicBaseline = true;
        }

        if (hudToEmit is not null)
        {
            SafePush("hud:transient", hudToEmit);
        }
    }

    private void OnDefaultCaptureDeviceChanged()
    {
        CoreAudioEndpointClient? client;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            client = _captureAudioClient;
        }

        if (client is not null && client.TryGetVolumeState(out _, out bool muted))
        {
            lock (_stateLock)
            {
                _lastMicMuted = muted;
                _hasMicBaseline = true;
            }
        }
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (_disposed || e.Mode != PowerModes.StatusChange)
        {
            return;
        }

        CheckBatteryAndEmitTransient();
    }

    private void CheckBatteryAndEmitTransient()
    {
        try
        {
            BatterySnapshot snapshot = ReadCurrentBatterySnapshot();
            TransientHudPayload? hud;
            bool hudEnabled;

            lock (_stateLock)
            {
                if (_disposed)
                {
                    return;
                }

                hud = _batteryState.ProcessSample(snapshot);
                hudEnabled = _systemHudEnabled;
            }

            if (hud is not null && hudEnabled)
            {
                SafePush("hud:transient", hud);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Battery check failed: {ex.Message}");
        }
    }

    private void StartCapsLockKeyboardHook()
    {
        if (_uiDispatcher is null || _uiDispatcher.HasShutdownStarted || _uiDispatcher.HasShutdownFinished)
        {
            return;
        }

        void InstallOnUiThread()
        {
            lock (_stateLock)
            {
                if (_disposed || _keyboardHookHandle != 0)
                {
                    return;
                }

                _ = _capsLockState.ProcessSample(IsCapsLockOn(), systemHudEnabled: false);

                _keyboardHookProc = OnLowLevelKeyboardProc;
                nint hMod = Win32Interop.GetModuleHandleW(null);
                nint hook = Win32Interop.SetWindowsHookExW(Win32Interop.WH_KEYBOARD_LL, _keyboardHookProc, hMod, 0);
                if (hook != 0)
                {
                    _keyboardHookHandle = hook;
                }
            }
        }

        if (_uiDispatcher.CheckAccess())
        {
            InstallOnUiThread();
        }
        else
        {
            _ = _uiDispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(InstallOnUiThread));
        }
    }

    internal static bool ShouldEvaluateCapsLockForHookEvent(int nCode, int msg, uint vkCode) =>
        nCode >= 0 &&
        vkCode == Win32Interop.VK_CAPITAL &&
        msg is Win32Interop.WM_KEYDOWN or Win32Interop.WM_SYSKEYDOWN or Win32Interop.WM_KEYUP or Win32Interop.WM_SYSKEYUP;

    private nint OnLowLevelKeyboardProc(int nCode, nint wParam, nint lParam)
    {
        nint currentHook = Volatile.Read(ref _keyboardHookHandle);
        try
        {
            if (nCode >= 0 && !_disposed && lParam != 0)
            {
                int msg = unchecked((int)wParam.ToInt64());
                uint vkCode = unchecked((uint)Marshal.ReadInt32(lParam));
                if (ShouldEvaluateCapsLockForHookEvent(nCode, msg, vkCode) &&
                    _uiDispatcher is not null &&
                    !_uiDispatcher.HasShutdownStarted &&
                    !_uiDispatcher.HasShutdownFinished &&
                    Interlocked.Exchange(ref _capsCheckQueued, 1) == 0)
                {
                    DispatcherOperation op = _uiDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(EvaluateCapsLockOnUiThread));
                    if (op.Status == DispatcherOperationStatus.Aborted)
                    {
                        Interlocked.Exchange(ref _capsCheckQueued, 0);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref _capsCheckQueued, 0);
            System.Diagnostics.Debug.WriteLine($"Low-level keyboard hook callback error: {ex.Message}");
        }

        return Win32Interop.CallNextHookEx(currentHook, nCode, wParam, lParam);
    }

    private void EvaluateCapsLockOnUiThread()
    {
        Interlocked.Exchange(ref _capsCheckQueued, 0);
        if (_disposed)
        {
            return;
        }

        bool current = IsCapsLockOn();
        TransientHudPayload? hud;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            hud = _capsLockState.ProcessSample(current, _systemHudEnabled);
        }

        if (hud is not null)
        {
            SafePush("hud:transient", hud);
        }
    }

    private async Task RunSystemPulseLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            // Short initial settle so first emitted pulse has non-zero CPU/network delta immediately.
            await Task.Delay(TimeSpan.FromMilliseconds(350), cancellationToken).ConfigureAwait(false);
            EmitPulseAndCheckBattery();

            while (!cancellationToken.IsCancellationRequested && !_disposed)
            {
                bool signaled = await _pulseWakeup.WaitAsync(GetPulseInterval(), cancellationToken).ConfigureAwait(false);
                if (signaled)
                {
                    while (_pulseWakeup.Wait(0))
                    {
                    }
                }

                if (cancellationToken.IsCancellationRequested || _disposed)
                {
                    break;
                }

                EmitPulseAndCheckBattery();
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"SystemPulse loop failed: {ex.Message}");
        }
    }

    private void EmitPulseAndCheckBattery()
    {
        if (_disposed)
        {
            return;
        }

        CheckBatteryAndEmitTransient();
        SystemPulsePayload pulse = SampleSystemPulse(includeNetwork: _isIslandExpanded);
        SafePush("system:pulse", pulse);

        if (Environment.TickCount64 - Volatile.Read(ref _lastBtBatteryRefreshTickMs) >= 45_000 &&
            HasConnectedBluetoothDevicesWithContainer())
        {
            _ = RefreshConnectedBluetoothBatteriesAsync(_lifeToken);
        }
    }

    private SystemPulsePayload SampleSystemPulse(bool includeNetwork = true)
    {
        double cpuPercent = 0.0;
        if (TryReadSystemTimes(out ulong curIdle, out ulong curKernel, out ulong curUser))
        {
            lock (_stateLock)
            {
                if (_hasCpuBaseline)
                {
                    cpuPercent = ComputeCpuPercent(
                        _prevIdleTicks,
                        _prevKernelTicks,
                        _prevUserTicks,
                        curIdle,
                        curKernel,
                        curUser);
                }

                _prevIdleTicks = curIdle;
                _prevKernelTicks = curKernel;
                _prevUserTicks = curUser;
                _hasCpuBaseline = true;
            }
        }

        (double ramUsedGb, double ramTotalGb) = ReadMemoryUsageGb();
        BatterySnapshot battery = ReadCurrentBatterySnapshot();

        double netUpKbps = 0.0;
        double netDownKbps = 0.0;

        if (includeNetwork)
        {
            (long curRx, long curTx) = ReadTotalNetworkBytes();
            long nowTimestamp = Stopwatch.GetTimestamp();

            lock (_stateLock)
            {
                if (_hasNetBaseline)
                {
                    double elapsedSec = (double)(nowTimestamp - _prevNetTimestamp) / Stopwatch.Frequency;
                    (netUpKbps, netDownKbps) = ComputeNetworkThroughputKbps(
                        _prevRxBytes,
                        _prevTxBytes,
                        curRx,
                        curTx,
                        elapsedSec);
                }

                _prevRxBytes = curRx;
                _prevTxBytes = curTx;
                _prevNetTimestamp = nowTimestamp;
                _hasNetBaseline = true;
            }
        }
        else
        {
            lock (_stateLock)
            {
                _hasNetBaseline = false;
            }
        }

        var payload = new SystemPulsePayload(
            CpuPercent: cpuPercent,
            RamUsedGb: ramUsedGb,
            RamTotalGb: ramTotalGb,
            BatteryPercent: battery.BatteryPercent,
            IsCharging: battery.IsCharging,
            NetUpKbps: netUpKbps,
            NetDownKbps: netDownKbps);

        lock (_stateLock)
        {
            _latestPulse = payload;
        }

        return payload;
    }

    private static bool IsCapsLockOn() =>
        (Win32Interop.GetKeyState(Win32Interop.VK_CAPITAL) & 0x0001) != 0;

    private static BatterySnapshot ReadCurrentBatterySnapshot()
    {
        try
        {
            FormsPowerStatus status = FormsSystemInformation.PowerStatus;
            return EvaluateBatterySnapshot(status.PowerLineStatus, status.BatteryLifePercent, status.BatteryChargeStatus);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"PowerStatus read failed: {ex.Message}");
            return new BatterySnapshot(HasBattery: false, IsCharging: true, BatteryPercent: 100);
        }
    }

    private static bool TryReadSystemTimes(out ulong idle, out ulong kernel, out ulong user)
    {
        if (Win32Interop.GetSystemTimes(out Win32Interop.FILETIME ftIdle, out Win32Interop.FILETIME ftKernel, out Win32Interop.FILETIME ftUser))
        {
            idle = ftIdle.ToUInt64();
            kernel = ftKernel.ToUInt64();
            user = ftUser.ToUInt64();
            return true;
        }

        idle = 0;
        kernel = 0;
        user = 0;
        return false;
    }

    private static (double UsedGb, double TotalGb) ReadMemoryUsageGb()
    {
        var mem = new Win32Interop.MEMORYSTATUSEX
        {
            dwLength = (uint)Marshal.SizeOf<Win32Interop.MEMORYSTATUSEX>(),
        };

        return Win32Interop.GlobalMemoryStatusEx(ref mem)
            ? ComputeMemoryGb(mem.ullTotalPhys, mem.ullAvailPhys)
            : (0.0, 0.0);
    }

    private static (long RxBytes, long TxBytes) ReadTotalNetworkBytes()
    {
        long totalRx = 0;
        long totalTx = 0;

        try
        {
            NetworkInterface[] interfaces = NetworkInterface.GetAllNetworkInterfaces();
            for (int i = 0; i < interfaces.Length; i++)
            {
                NetworkInterface ni = interfaces[i];
                if (ni.OperationalStatus != OperationalStatus.Up ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                try
                {
                    IPInterfaceStatistics stats = ni.GetIPStatistics();
                    totalRx += Math.Max(0L, stats.BytesReceived);
                    totalTx += Math.Max(0L, stats.BytesSent);
                }
                catch (NetworkInformationException)
                {
                    // Adapter state changed during iteration.
                }
            }
        }
        catch (NetworkInformationException)
        {
            // Ignore transient network query errors.
        }

        return (totalRx, totalTx);
    }

    private static bool? TryGetPropertyBool(IReadOnlyDictionary<string, object> props, string key)
    {
        if (props.TryGetValue(key, out object? raw) && raw is bool b)
        {
            return b;
        }

        return null;
    }

    private static Guid? TryGetPropertyGuid(IReadOnlyDictionary<string, object> props, string key)
    {
        if (props.TryGetValue(key, out object? raw))
        {
            if (raw is Guid g)
            {
                return g;
            }

            if (raw is string s && Guid.TryParse(s, out Guid parsed))
            {
                return parsed;
            }
        }

        return null;
    }

    private static int? TryGetPropertyByteInt(IReadOnlyDictionary<string, object> props, string key)
    {
        if (!props.TryGetValue(key, out object? raw) || raw is null)
        {
            return null;
        }

        try
        {
            int val = Convert.ToInt32(raw, CultureInfo.InvariantCulture);
            return val is >= 0 and <= 100 ? val : null;
        }
        catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException)
        {
            return null;
        }
    }

    private void UnhookBluetoothWatcher(DeviceWatcher watcher)
    {
        try
        {
            watcher.Added -= OnBluetoothDeviceAdded;
            watcher.Updated -= OnBluetoothDeviceUpdated;
            watcher.Removed -= OnBluetoothDeviceRemoved;
            watcher.EnumerationCompleted -= OnBluetoothEnumerationCompleted;

            if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
            {
                watcher.Stop();
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            // Ignore watcher teardown exceptions.
        }
    }

    private void SafePush(string eventType, object payload)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _pushToIsland(eventType, payload);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"SystemStatusService push '{eventType}' failed: {ex.Message}");
        }
    }

    public void UnhookKeyboardHookImmediate()
    {
        nint hook = Interlocked.Exchange(ref _keyboardHookHandle, 0);
        if (hook != 0)
        {
            _ = Win32Interop.UnhookWindowsHookEx(hook);
        }
    }

    public void Dispose() => Dispose(skipSystemEventsUnsubscribe: false, fastShutdown: false);

    public void Dispose(bool skipSystemEventsUnsubscribe, bool fastShutdown = false)
    {
        CoreAudioEndpointClient? captureClient;
        DeviceWatcher? watcher;
        bool unhookPowerEvents;

        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            captureClient = _captureAudioClient;
            _captureAudioClient = null;
            watcher = _bluetoothWatcher;
            _bluetoothWatcher = null;
            unhookPowerEvents = _powerEventsSubscribed;
            _powerEventsSubscribed = false;
        }

        UnhookKeyboardHookImmediate();

        // Unsubscribing Microsoft.Win32.SystemEvents inside WM_ENDSESSION can deadlock Windows shutdown.
        if (unhookPowerEvents && !skipSystemEventsUnsubscribe)
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        }

        _disposeCts.Cancel();

        // Offload potentially blocking cross-process COM/WinRT teardowns (Bluetooth DeviceWatcher / AudioSrv)
        // so Dispose never stalls the UI thread or test runner when svchost.exe is slow.
        if (watcher is not null || captureClient is not null)
        {
            Task cleanupTask = Task.Run(() =>
            {
                if (watcher is not null)
                {
                    UnhookBluetoothWatcher(watcher);
                }

                if (captureClient is not null)
                {
                    captureClient.VolumeChanged -= OnCaptureVolumeChanged;
                    captureClient.DefaultDeviceChanged -= OnDefaultCaptureDeviceChanged;
                    captureClient.Dispose();
                }
            });

            if (!fastShutdown)
            {
                try
                {
                    _ = cleanupTask.Wait(TimeSpan.FromMilliseconds(350));
                }
                catch (Exception ex) when (ex is AggregateException or ObjectDisposedException)
                {
                    // Best-effort bounded wait elapsed.
                }
            }
        }

        if (!fastShutdown && WaitTaskSafely(_pulseLoopTask))
        {
            _pulseWakeup.Dispose();
            _disposeCts.Dispose();
        }
    }

    private static bool WaitTaskSafely(Task? task)
    {
        if (task is null)
        {
            return true;
        }

        try
        {
            return task.Wait(TimeSpan.FromMilliseconds(500));
        }
        catch (Exception ex) when (ex is AggregateException or OperationCanceledException or ObjectDisposedException)
        {
            return true;
        }
    }

    internal sealed class CapsLockMonitorState
    {
        private bool _hasBaseline;
        private bool _lastCapsLock;

        public TransientHudPayload? ProcessSample(bool currentCapsLock, bool systemHudEnabled)
        {
            if (!_hasBaseline)
            {
                _hasBaseline = true;
                _lastCapsLock = currentCapsLock;
                return null;
            }

            if (currentCapsLock == _lastCapsLock)
            {
                return null;
            }

            _lastCapsLock = currentCapsLock;
            if (!systemHudEnabled)
            {
                return null;
            }

            return new TransientHudPayload(
                Kind: "keyState",
                Label: currentCapsLock ? "Caps Lock On" : "Caps Lock Off");
        }
    }

    internal readonly record struct BatterySnapshot(bool HasBattery, bool IsCharging, int BatteryPercent);

    internal sealed class BatteryMonitorState
    {
        private bool _hasBaseline;
        private bool _lastIsCharging;
        private bool _lowBatteryAlertSentForDrop;

        public TransientHudPayload? ProcessSample(BatterySnapshot sample)
        {
            if (!sample.HasBattery)
            {
                return null;
            }

            if (!_hasBaseline)
            {
                _hasBaseline = true;
                _lastIsCharging = sample.IsCharging;
                _lowBatteryAlertSentForDrop = !sample.IsCharging && sample.BatteryPercent <= 20;
                return null;
            }

            if (sample.IsCharging != _lastIsCharging)
            {
                _lastIsCharging = sample.IsCharging;
                if (sample.IsCharging)
                {
                    _lowBatteryAlertSentForDrop = false;
                }

                return new TransientHudPayload(
                    Kind: "battery",
                    Label: $"{sample.BatteryPercent}%",
                    Value: Math.Round(sample.BatteryPercent / 100.0, 2),
                    Charging: sample.IsCharging);
            }

            if (sample.IsCharging || sample.BatteryPercent > 25)
            {
                _lowBatteryAlertSentForDrop = false;
            }
            else if (sample.BatteryPercent <= 20 && !_lowBatteryAlertSentForDrop)
            {
                _lowBatteryAlertSentForDrop = true;
                return new TransientHudPayload(
                    Kind: "battery",
                    Label: $"Low · {sample.BatteryPercent}%",
                    Value: Math.Round(sample.BatteryPercent / 100.0, 2),
                    Charging: false);
            }

            return null;
        }
    }

    internal sealed record BluetoothDeviceState(string Name, bool IsConnected, Guid? ContainerId, int? BatteryPercent = null);
}
