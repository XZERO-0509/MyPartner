using System.Globalization;
using System.Runtime.InteropServices;
using MyPartner.Core.Bridge;
using MyPartner.Host.Interop;

namespace MyPartner.Host.Services;

/// <summary>
/// Controls and monitors system master audio volume/mute via Core Audio COM interop and display
/// brightness via WMI (<c>WmiMonitorBrightness*</c>) + DDC/CI (<c>dxva2.dll</c>), emitting <c>hud:transient</c>
/// only on external OS changes and reporting <c>supported: false</c> gracefully on unsupported displays.
/// </summary>
internal sealed class AudioBrightnessService :
    IAudioControlService,
    IDisplayBrightnessService,
    IDisplayBrightnessCapabilities,
    IDisposable
{
    private readonly Action<string, object> _pushToIsland;
    private readonly IBrightnessBackend _brightnessBackend;
    private readonly bool _enableAudioHardware;
    private readonly Guid _hostAudioEventContext = Guid.NewGuid();
    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _brightnessGate = new(1, 1);
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly CancellationToken _lifeToken;

    private CoreAudioEndpointClient? _audioClient;
    private IDisposable? _brightnessWatchSubscription;

    private int _inFlightBrightnessOps;
    private long _brightnessSetSeq;
    private long _probeSeq;
    private Task _lastProbeTask = Task.CompletedTask;
    private bool _hasProbedBrightness;
    private bool _systemHudEnabled = true;
    private bool _started;
    private volatile bool _disposed;

    private double _lastVolume = -1;
    private bool _lastMuted;
    private double _lastBrightness = -1;
    private double _lastHostSetBrightness = -1;
    private long _suppressBrightnessUntilTickMs;
    private nint _targetMonitorHandle;
    private volatile bool _isBrightnessSupported;

    public AudioBrightnessService(Action<string, object> pushToIsland)
        : this(pushToIsland, new WindowsDisplayBrightnessBackend(), enableAudioHardware: true)
    {
    }

    internal AudioBrightnessService(
        Action<string, object> pushToIsland,
        IBrightnessBackend brightnessBackend,
        bool enableAudioHardware = true)
    {
        _pushToIsland = pushToIsland ?? throw new ArgumentNullException(nameof(pushToIsland));
        _brightnessBackend = brightnessBackend ?? throw new ArgumentNullException(nameof(brightnessBackend));
        _enableAudioHardware = enableAudioHardware;
        _lifeToken = _disposeCts.Token;
    }

    public event Action<SystemAudioBrightnessPayload>? StateUpdated;

    public bool IsBrightnessSupported => _isBrightnessSupported;

    public SystemAudioBrightnessPayload GetCurrentSnapshot()
    {
        lock (_stateLock)
        {
            int? volumePercent = _lastVolume >= 0
                ? (int)Math.Round(ClampNormalized(_lastVolume) * 100.0)
                : null;
            bool? isMuted = _lastVolume >= 0 ? _lastMuted : null;
            bool supported = _isBrightnessSupported;
            int? brightnessPercent = supported && _lastBrightness >= 0
                ? (int)Math.Round(ClampNormalized(_lastBrightness) * 100.0)
                : null;

            return new SystemAudioBrightnessPayload(
                VolumePercent: volumePercent,
                IsMuted: isMuted,
                BrightnessPercent: brightnessPercent,
                BrightnessSupported: supported);
        }
    }

    public void PublishCurrentState()
    {
        if (_disposed)
        {
            return;
        }

        SystemAudioBrightnessPayload snapshot = GetCurrentSnapshot();
        SafePushMessage("system:audioBrightness", snapshot);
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

        if (_enableAudioHardware)
        {
            try
            {
                var client = new CoreAudioEndpointClient(EDataFlow.Render, ERole.Multimedia);
                client.VolumeChanged += OnCoreAudioVolumeChanged;
                client.DefaultDeviceChanged += OnDefaultRenderDeviceChanged;

                if (client.Initialize() && client.TryGetVolumeState(out double vol, out bool muted))
                {
                    lock (_stateLock)
                    {
                        _lastVolume = vol;
                        _lastMuted = muted;
                    }
                }

                lock (_stateLock)
                {
                    if (_disposed)
                    {
                        client.Dispose();
                        return;
                    }

                    _audioClient = client;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"AudioBrightnessService audio init failed: {ex.Message}");
            }
        }

        nint initialMonitor;
        long probeSeq = 0;
        bool shouldProbe = false;
        lock (_stateLock)
        {
            if (!_hasProbedBrightness)
            {
                _hasProbedBrightness = true;
                shouldProbe = true;
                probeSeq = ++_probeSeq;
            }

            initialMonitor = _targetMonitorHandle;
        }

        if (shouldProbe)
        {
            TrackProbeTask(RefreshBrightnessSupportAsync(initialMonitor, probeSeq));
        }

        try
        {
            IDisposable? sub = _brightnessBackend.SubscribeExternalChanges(OnExternalBrightnessChanged);
            lock (_stateLock)
            {
                if (_disposed)
                {
                    sub?.Dispose();
                }
                else
                {
                    _brightnessWatchSubscription = sub;
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"AudioBrightnessService brightness watch init failed: {ex.Message}");
        }
    }

    public void UpdateSettings(HostSettingsSnapshot settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _systemHudEnabled = settings.SystemHudEnabled;
        }
    }

    public void SetTargetMonitorHandle(nint monitorHandle)
    {
        long probeSeq;
        lock (_stateLock)
        {
            if (_disposed || (_hasProbedBrightness && _targetMonitorHandle == monitorHandle))
            {
                return;
            }

            _targetMonitorHandle = monitorHandle;
            _hasProbedBrightness = true;
            probeSeq = ++_probeSeq;
        }

        TrackProbeTask(RefreshBrightnessSupportAsync(monitorHandle, probeSeq));
    }

    internal Task WaitForPendingProbeAsync()
    {
        lock (_stateLock)
        {
            return _lastProbeTask;
        }
    }

    private void TrackProbeTask(Task probeTask)
    {
        lock (_stateLock)
        {
            _lastProbeTask = _lastProbeTask.IsCompleted
                ? probeTask
                : Task.WhenAll(_lastProbeTask, probeTask);
        }
    }

    public Task SetVolumeAsync(double normalizedVolume, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        double clamped = ClampNormalized(normalizedVolume);

        CoreAudioEndpointClient? client;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return Task.CompletedTask;
            }

            client = _audioClient;
        }

        if (client is null)
        {
            return Task.CompletedTask;
        }

        try
        {
            if (clamped > 0 && client.TryGetVolumeState(out _, out bool currentlyMuted) && currentlyMuted)
            {
                _ = client.TrySetMute(false, _hostAudioEventContext);
            }

            if (client.TrySetMasterVolumeScalar(clamped, _hostAudioEventContext))
            {
                lock (_stateLock)
                {
                    _lastVolume = clamped;
                    if (clamped > 0)
                    {
                        _lastMuted = false;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException or InvalidOperationException)
        {
            System.Diagnostics.Debug.WriteLine($"Core Audio SetVolume failed: {ex.Message}");
        }

        return Task.CompletedTask;
    }

    public Task ToggleMuteAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        CoreAudioEndpointClient? client;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return Task.CompletedTask;
            }

            client = _audioClient;
        }

        if (client is null)
        {
            return Task.CompletedTask;
        }

        try
        {
            if (client.TryGetVolumeState(out _, out bool currentlyMuted))
            {
                bool nextMuted = !currentlyMuted;
                if (client.TrySetMute(nextMuted, _hostAudioEventContext))
                {
                    lock (_stateLock)
                    {
                        _lastMuted = nextMuted;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException or InvalidOperationException)
        {
            System.Diagnostics.Debug.WriteLine($"Core Audio ToggleMute failed: {ex.Message}");
        }

        return Task.CompletedTask;
    }

    public Task SetBrightnessAsync(double normalizedBrightness, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        double clamped = ClampNormalized(normalizedBrightness);

        nint targetHandle;
        long sequence;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return Task.CompletedTask;
            }

            sequence = ++_brightnessSetSeq;
            targetHandle = _targetMonitorHandle;
            _lastHostSetBrightness = clamped;
            _suppressBrightnessUntilTickMs = Environment.TickCount64 + 800;
        }

        return SetBrightnessSerializedAsync(targetHandle, clamped, sequence, cancellationToken);
    }

    private async Task SetBrightnessSerializedAsync(
        nint targetHandle,
        double clamped,
        long sequence,
        CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _inFlightBrightnessOps);
        bool gateAcquired = false;
        CancellationTokenSource? linkedCts = null;

        try
        {
            if (_disposed || _lifeToken.IsCancellationRequested)
            {
                return;
            }

            CancellationToken effectiveToken = _lifeToken;
            if (cancellationToken.CanBeCanceled)
            {
                linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_lifeToken, cancellationToken);
                effectiveToken = linkedCts.Token;
            }

            await _brightnessGate.WaitAsync(effectiveToken).ConfigureAwait(false);
            gateAcquired = true;

            if (_disposed || effectiveToken.IsCancellationRequested)
            {
                return;
            }

            // Coalesce superseded rapid slider drags while preserving strict serialized execution order.
            if (sequence != Volatile.Read(ref _brightnessSetSeq))
            {
                return;
            }

            await Task.Run(() =>
            {
                if (_disposed || effectiveToken.IsCancellationRequested)
                {
                    return;
                }

                bool applied = _brightnessBackend.TrySetBrightness(targetHandle, clamped);
                bool supported = applied || _brightnessBackend.TryReadBrightness(targetHandle, out _);
                _isBrightnessSupported = supported;

                if (applied)
                {
                    lock (_stateLock)
                    {
                        _lastBrightness = clamped;
                    }
                }
            }, effectiveToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && !_disposed)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            // Service disposed during pending brightness update.
        }
        catch (ObjectDisposedException)
        {
            // Service disposed during pending brightness update.
        }
        catch (Exception ex)
        {
            _isBrightnessSupported = false;
            System.Diagnostics.Debug.WriteLine($"Display SetBrightness failed safely: {ex.Message}");
        }
        finally
        {
            if (gateAcquired)
            {
                try
                {
                    _brightnessGate.Release();
                }
                catch (ObjectDisposedException)
                {
                }
            }

            linkedCts?.Dispose();
            _ = Interlocked.Decrement(ref _inFlightBrightnessOps);
        }
    }

    internal static double ClampNormalized(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, 0.0, 1.0) : 0.0;

    internal static double NormalizeDdcBrightness(uint current, uint min, uint max)
    {
        if (max <= min)
        {
            return 0.0;
        }

        double clamped = Math.Clamp(current, min, max);
        return Math.Clamp((clamped - min) / (double)(max - min), 0.0, 1.0);
    }

    internal static uint ScaleToDdcBrightness(double normalized, uint min, uint max)
    {
        if (max <= min)
        {
            return min;
        }

        double clamped = ClampNormalized(normalized);
        long scaled = (long)Math.Round(min + (clamped * (max - min)));
        return (uint)Math.Clamp(scaled, min, max);
    }

    internal static byte ScaleToWmiBrightness(double normalized, IReadOnlyList<byte>? supportedLevels)
    {
        double clamped = ClampNormalized(normalized);
        byte targetPct = (byte)Math.Clamp((int)Math.Round(clamped * 100.0), 0, 100);

        if (supportedLevels is null || supportedLevels.Count == 0)
        {
            return targetPct;
        }

        byte best = supportedLevels[0];
        int bestDiff = Math.Abs(best - targetPct);
        for (int i = 1; i < supportedLevels.Count; i++)
        {
            int diff = Math.Abs(supportedLevels[i] - targetPct);
            if (diff < bestDiff)
            {
                best = supportedLevels[i];
                bestDiff = diff;
            }
        }

        return best;
    }

    internal static bool ShouldEmitExternalVolumeHud(
        bool systemHudEnabled,
        Guid eventContext,
        Guid hostEventContext,
        double previousVolume,
        bool previousMuted,
        double currentVolume,
        bool currentMuted)
    {
        if (!systemHudEnabled || eventContext == hostEventContext)
        {
            return false;
        }

        if (previousVolume < 0)
        {
            return true;
        }

        int prevPct = (int)Math.Round(ClampNormalized(previousVolume) * 100.0);
        int currPct = (int)Math.Round(ClampNormalized(currentVolume) * 100.0);
        return prevPct != currPct || previousMuted != currentMuted;
    }

    internal static bool ShouldSuppressBrightnessEcho(
        double targetBrightness,
        double reportedBrightness,
        long nowTickMs,
        long suppressUntilTickMs)
    {
        if (targetBrightness < 0 || nowTickMs > suppressUntilTickMs)
        {
            return false;
        }

        return Math.Abs(targetBrightness - reportedBrightness) <= 0.025;
    }

    internal Task RefreshBrightnessSupportAsync(nint targetHandle, long probeSeq)
    {
        return Task.Run(async () =>
        {
            Interlocked.Increment(ref _inFlightBrightnessOps);
            bool gateAcquired = false;
            try
            {
                if (_disposed || _lifeToken.IsCancellationRequested || probeSeq != Volatile.Read(ref _probeSeq))
                {
                    return;
                }

                await _brightnessGate.WaitAsync(_lifeToken).ConfigureAwait(false);
                gateAcquired = true;

                if (_disposed || _lifeToken.IsCancellationRequested || probeSeq != Volatile.Read(ref _probeSeq))
                {
                    return;
                }

                bool supported = _brightnessBackend.TryReadBrightness(targetHandle, out double current);
                if (probeSeq != Volatile.Read(ref _probeSeq))
                {
                    return;
                }

                lock (_stateLock)
                {
                    _isBrightnessSupported = supported;
                    if (supported)
                    {
                        _lastBrightness = current;
                    }
                }

                if (!_disposed && !_lifeToken.IsCancellationRequested)
                {
                    NotifyStateUpdated();
                }
            }
            catch (OperationCanceledException)
            {
                // Shutdown.
            }
            catch (ObjectDisposedException)
            {
                // Shutdown.
            }
            catch (Exception ex)
            {
                _isBrightnessSupported = false;
                System.Diagnostics.Debug.WriteLine($"Brightness probe failed safely: {ex.Message}");
            }
            finally
            {
                if (gateAcquired)
                {
                    try
                    {
                        _brightnessGate.Release();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }

                _ = Interlocked.Decrement(ref _inFlightBrightnessOps);
            }
        });
    }

    private void OnCoreAudioVolumeChanged(CoreAudioVolumeNotification notification)
    {
        TransientHudPayload? hudToEmit = null;

        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            if (ShouldEmitExternalVolumeHud(
                    _systemHudEnabled,
                    notification.EventContext,
                    _hostAudioEventContext,
                    _lastVolume,
                    _lastMuted,
                    notification.ScalarVolume,
                    notification.IsMuted))
            {
                int pct = (int)Math.Round(notification.ScalarVolume * 100.0);
                hudToEmit = new TransientHudPayload(
                    Kind: "volume",
                    Label: notification.IsMuted ? "Muted" : $"{pct}%",
                    Value: Math.Round(notification.ScalarVolume, 4),
                    Muted: notification.IsMuted);
            }

            _lastVolume = notification.ScalarVolume;
            _lastMuted = notification.IsMuted;
        }

        if (hudToEmit is not null)
        {
            SafePushTransientHud(hudToEmit);
        }
    }

    private void OnDefaultRenderDeviceChanged()
    {
        CoreAudioEndpointClient? client;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            client = _audioClient;
        }

        if (client is not null && client.TryGetVolumeState(out double vol, out bool muted))
        {
            lock (_stateLock)
            {
                _lastVolume = vol;
                _lastMuted = muted;
            }

            if (!_disposed)
            {
                NotifyStateUpdated();
            }
        }
    }

    private void OnExternalBrightnessChanged(double normalizedBrightness)
    {
        double clamped = ClampNormalized(normalizedBrightness);
        TransientHudPayload? hudToEmit = null;

        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _isBrightnessSupported = true;
            long nowTick = Environment.TickCount64;
            bool suppressEcho = ShouldSuppressBrightnessEcho(
                _lastHostSetBrightness,
                clamped,
                nowTick,
                _suppressBrightnessUntilTickMs);

            int prevPct = _lastBrightness >= 0 ? (int)Math.Round(_lastBrightness * 100.0) : -1;
            int nextPct = (int)Math.Round(clamped * 100.0);

            if (_systemHudEnabled && !suppressEcho && prevPct != nextPct)
            {
                hudToEmit = new TransientHudPayload(
                    Kind: "brightness",
                    Label: $"{nextPct}%",
                    Value: Math.Round(clamped, 4));
            }

            _lastBrightness = clamped;
        }

        if (hudToEmit is not null)
        {
            SafePushTransientHud(hudToEmit);
        }
    }

    private void SafePushTransientHud(TransientHudPayload payload) =>
        SafePushMessage("hud:transient", payload);

    private void NotifyStateUpdated()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            StateUpdated?.Invoke(GetCurrentSnapshot());
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"AudioBrightnessService StateUpdated listener failed: {ex.Message}");
        }
    }

    private void SafePushMessage(string type, object payload)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _pushToIsland(type, payload);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"AudioBrightnessService push failed: {ex.Message}");
        }
    }

    public void Dispose()
    {
        CoreAudioEndpointClient? client;
        IDisposable? brightnessWatch;
        Task pendingProbe;

        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            client = _audioClient;
            _audioClient = null;
            brightnessWatch = _brightnessWatchSubscription;
            _brightnessWatchSubscription = null;
            pendingProbe = _lastProbeTask;
        }

        _disposeCts.Cancel();

        if (client is not null)
        {
            client.VolumeChanged -= OnCoreAudioVolumeChanged;
            client.DefaultDeviceChanged -= OnDefaultRenderDeviceChanged;
            client.Dispose();
        }

        brightnessWatch?.Dispose();

        bool probeCompleted = true;
        try
        {
            probeCompleted = pendingProbe.Wait(TimeSpan.FromMilliseconds(500));
        }
        catch (Exception ex) when (ex is AggregateException or OperationCanceledException or ObjectDisposedException)
        {
            probeCompleted = true;
        }

        bool opsDrained = SpinWait.SpinUntil(() => Volatile.Read(ref _inFlightBrightnessOps) == 0, TimeSpan.FromMilliseconds(500));
        if (probeCompleted && opsDrained)
        {
            _disposeCts.Dispose();
            _brightnessGate.Dispose();
        }
    }

    internal interface IBrightnessBackend
    {
        bool TryReadBrightness(nint preferredMonitorHandle, out double normalizedBrightness);
        bool TrySetBrightness(nint preferredMonitorHandle, double normalizedBrightness);
        IDisposable? SubscribeExternalChanges(Action<double> onExternalBrightnessChanged);
    }

    private sealed class WindowsDisplayBrightnessBackend : IBrightnessBackend
    {
        public bool TryReadBrightness(nint preferredMonitorHandle, out double normalizedBrightness)
        {
            if (WmiBrightnessInterop.TryReadBrightness(out normalizedBrightness))
            {
                return true;
            }

            return TryReadDdcBrightness(preferredMonitorHandle, out normalizedBrightness);
        }

        public bool TrySetBrightness(nint preferredMonitorHandle, double normalizedBrightness)
        {
            if (WmiBrightnessInterop.TrySetBrightness(normalizedBrightness))
            {
                return true;
            }

            return TrySetDdcBrightness(preferredMonitorHandle, normalizedBrightness);
        }

        public IDisposable? SubscribeExternalChanges(Action<double> onExternalBrightnessChanged) =>
            WmiBrightnessInterop.SubscribeExternalChanges(onExternalBrightnessChanged);

        private static bool TryReadDdcBrightness(nint preferredMonitorHandle, out double normalizedBrightness)
        {
            normalizedBrightness = 0;
            foreach (nint hMonitor in ResolveCandidateMonitorHandles(preferredMonitorHandle))
            {
                if (TryWithPhysicalMonitors(hMonitor, physicalMonitors =>
                {
                    foreach (Win32Interop.PHYSICAL_MONITOR pm in physicalMonitors)
                    {
                        if (Win32Interop.GetMonitorBrightness(pm.hPhysicalMonitor, out uint min, out uint cur, out uint max) &&
                            max > min)
                        {
                            return (true, NormalizeDdcBrightness(cur, min, max));
                        }
                    }

                    return (false, 0.0);
                }, out double result))
                {
                    normalizedBrightness = result;
                    return true;
                }
            }

            return false;
        }

        private static bool TrySetDdcBrightness(nint preferredMonitorHandle, double normalizedBrightness)
        {
            bool anySuccess = false;
            foreach (nint hMonitor in ResolveCandidateMonitorHandles(preferredMonitorHandle))
            {
                bool monitorSucceeded = TryWithPhysicalMonitors(hMonitor, physicalMonitors =>
                {
                    bool setAny = false;
                    foreach (Win32Interop.PHYSICAL_MONITOR pm in physicalMonitors)
                    {
                        if (Win32Interop.GetMonitorBrightness(pm.hPhysicalMonitor, out uint min, out _, out uint max) &&
                            max > min)
                        {
                            uint scaled = ScaleToDdcBrightness(normalizedBrightness, min, max);
                            if (Win32Interop.SetMonitorBrightness(pm.hPhysicalMonitor, scaled))
                            {
                                setAny = true;
                            }
                        }
                    }

                    return (setAny, 0.0);
                }, out _);

                if (monitorSucceeded)
                {
                    anySuccess = true;
                    if (preferredMonitorHandle != 0 && hMonitor == preferredMonitorHandle)
                    {
                        return true;
                    }
                }
            }

            return anySuccess;
        }

        private static IReadOnlyList<nint> ResolveCandidateMonitorHandles(nint preferredMonitorHandle)
        {
            if (preferredMonitorHandle != 0)
            {
                return [preferredMonitorHandle];
            }

            IReadOnlyList<DisplayMonitorInfo> monitors = MonitorHelper.EnumerateMonitors();
            if (monitors.Count == 0)
            {
                return [];
            }

            var handles = new List<nint>(monitors.Count);
            foreach (DisplayMonitorInfo monitor in monitors)
            {
                if (monitor.Handle != 0)
                {
                    handles.Add(monitor.Handle);
                }
            }

            return handles;
        }

        private static bool TryWithPhysicalMonitors(
            nint hMonitor,
            Func<Win32Interop.PHYSICAL_MONITOR[], (bool Success, double Value)> action,
            out double resultValue)
        {
            resultValue = 0;
            if (hMonitor == 0)
            {
                return false;
            }

            try
            {
                if (!Win32Interop.GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0 || count > 32)
                {
                    return false;
                }

                var physicalMonitors = new Win32Interop.PHYSICAL_MONITOR[count];
                if (!Win32Interop.GetPhysicalMonitorsFromHMONITOR(hMonitor, count, physicalMonitors))
                {
                    return false;
                }

                try
                {
                    (bool success, double value) = action(physicalMonitors);
                    resultValue = value;
                    return success;
                }
                finally
                {
                    _ = Win32Interop.DestroyPhysicalMonitors(count, physicalMonitors);
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or COMException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Native COM <c>IWbemLocator</c> / <c>IWbemServices</c> wrapper for <c>root\wmi</c>
    /// (<c>WmiMonitorBrightness</c>, <c>WmiMonitorBrightnessMethods</c>, and <c>WmiMonitorBrightnessEvent</c>)
    /// without external NuGet dependencies.
    /// </summary>
    internal static class WmiBrightnessInterop
    {
        private const int WbemFlagForwardOnly = 0x20;
        private const int WbemFlagReturnImmediately = 0x10;
        private const int WbemTimedOut = 0x40004;
        private const uint RpcCAuthnWinnt = 10;
        private const uint RpcCAuthzNone = 0;
        private const uint RpcCAuthnLevelCall = 3;
        private const uint RpcCImpLevelImpersonate = 3;

        private static readonly Guid ClsidWbemLocator = new("4590F811-1D3A-11D0-891F-00AA004B2E24");

        public static bool TryReadBrightness(out double normalizedBrightness)
        {
            normalizedBrightness = 0;
            IWbemServices? services = null;
            IEnumWbemClassObject? enumerator = null;

            try
            {
                services = ConnectRootWmi();
                if (services is null)
                {
                    return false;
                }

                int hr = services.ExecQuery(
                    "WQL",
                    "SELECT InstanceName, CurrentBrightness FROM WmiMonitorBrightness WHERE Active = TRUE",
                    WbemFlagForwardOnly | WbemFlagReturnImmediately,
                    nint.Zero,
                    out enumerator);
                if (hr < 0 || enumerator is null)
                {
                    return false;
                }

                ApplyProxyBlanket(enumerator);
                IWbemClassObject[] objects = new IWbemClassObject[1];
                int nextHr = enumerator.Next(2000, 1, objects, out uint returned);
                if (nextHr != 0 || returned == 0 || objects[0] is null)
                {
                    ReleaseCom(enumerator);
                    enumerator = null;
                    int fallbackHr = services.ExecQuery(
                        "WQL",
                        "SELECT InstanceName, CurrentBrightness FROM WmiMonitorBrightness",
                        WbemFlagForwardOnly | WbemFlagReturnImmediately,
                        nint.Zero,
                        out enumerator);
                    if (fallbackHr < 0 || enumerator is null)
                    {
                        return false;
                    }

                    ApplyProxyBlanket(enumerator);
                    nextHr = enumerator.Next(2000, 1, objects, out returned);
                    if (nextHr != 0 || returned == 0 || objects[0] is null)
                    {
                        return false;
                    }
                }

                try
                {
                    if (objects[0].Get("CurrentBrightness", 0, out object? rawVal, out _, out _) >= 0 && rawVal is not null)
                    {
                        byte pct = Convert.ToByte(rawVal, CultureInfo.InvariantCulture);
                        normalizedBrightness = Math.Clamp(pct / 100.0, 0.0, 1.0);
                        return true;
                    }
                }
                finally
                {
                    ReleaseCom(objects[0]);
                }

                return false;
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or FormatException or OverflowException)
            {
                return false;
            }
            finally
            {
                ReleaseCom(enumerator);
                ReleaseCom(services);
            }
        }

        public static bool TrySetBrightness(double normalizedBrightness)
        {
            IWbemServices? services = null;
            IEnumWbemClassObject? enumerator = null;
            IWbemClassObject? methodClass = null;
            IWbemClassObject? inParamsDef = null;

            try
            {
                services = ConnectRootWmi();
                if (services is null)
                {
                    return false;
                }

                int hrQuery = services.ExecQuery(
                    "WQL",
                    "SELECT InstanceName, Level FROM WmiMonitorBrightness WHERE Active = TRUE",
                    WbemFlagForwardOnly | WbemFlagReturnImmediately,
                    nint.Zero,
                    out enumerator);
                if (hrQuery < 0 || enumerator is null)
                {
                    return false;
                }

                ApplyProxyBlanket(enumerator);
                var targets = new List<(string InstanceName, byte[]? Levels)>();
                IWbemClassObject[] objects = new IWbemClassObject[1];

                void CollectTargets(IEnumWbemClassObject enumObj)
                {
                    while (enumObj.Next(2000, 1, objects, out uint returned) == 0 && returned > 0)
                    {
                        IWbemClassObject item = objects[0];
                        try
                        {
                            if (item.Get("InstanceName", 0, out object? nameObj, out _, out _) >= 0 &&
                                nameObj is string instanceName &&
                                !string.IsNullOrWhiteSpace(instanceName))
                            {
                                byte[]? levels = null;
                                if (item.Get("Level", 0, out object? levelsObj, out _, out _) >= 0 &&
                                    levelsObj is byte[] byteLevels)
                                {
                                    levels = byteLevels;
                                }

                                targets.Add((instanceName, levels));
                            }
                        }
                        finally
                        {
                            ReleaseCom(item);
                        }
                    }
                }

                CollectTargets(enumerator);
                if (targets.Count == 0)
                {
                    ReleaseCom(enumerator);
                    enumerator = null;
                    if (services.ExecQuery(
                            "WQL",
                            "SELECT InstanceName, Level FROM WmiMonitorBrightness",
                            WbemFlagForwardOnly | WbemFlagReturnImmediately,
                            nint.Zero,
                            out enumerator) >= 0 &&
                        enumerator is not null)
                    {
                        ApplyProxyBlanket(enumerator);
                        CollectTargets(enumerator);
                    }
                }

                if (targets.Count == 0)
                {
                    return false;
                }

                if (services.GetObject("WmiMonitorBrightnessMethods", 0, nint.Zero, out methodClass, nint.Zero) < 0 ||
                    methodClass is null)
                {
                    return false;
                }

                if (methodClass.GetMethod("WmiSetBrightness", 0, out inParamsDef, out _) < 0 ||
                    inParamsDef is null)
                {
                    return false;
                }

                bool anySucceeded = false;
                foreach ((string instanceName, byte[]? levels) in targets)
                {
                    if (inParamsDef.SpawnInstance(0, out IWbemClassObject? inParams) < 0 || inParams is null)
                    {
                        continue;
                    }

                    try
                    {
                        byte targetLevel = ScaleToWmiBrightness(normalizedBrightness, levels);
                        object timeoutVal = (int)0;
                        object brightnessVal = targetLevel;
                        _ = inParams.Put("Timeout", 0, ref timeoutVal, 0);
                        _ = inParams.Put("Brightness", 0, ref brightnessVal, 0);

                        string escaped = instanceName.Replace("\\", "\\\\", StringComparison.Ordinal)
                                                     .Replace("'", "\\'", StringComparison.Ordinal);
                        string objectPath = $"WmiMonitorBrightnessMethods.InstanceName='{escaped}'";
                        if (services.ExecMethod(objectPath, "WmiSetBrightness", 0, nint.Zero, inParams, out IWbemClassObject? outParams, nint.Zero) >= 0)
                        {
                            anySucceeded = true;
                        }

                        ReleaseCom(outParams);
                    }
                    finally
                    {
                        ReleaseCom(inParams);
                    }
                }

                return anySucceeded;
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or FormatException or OverflowException or UnauthorizedAccessException)
            {
                return false;
            }
            finally
            {
                ReleaseCom(inParamsDef);
                ReleaseCom(methodClass);
                ReleaseCom(enumerator);
                ReleaseCom(services);
            }
        }

        public static IDisposable? SubscribeExternalChanges(Action<double> onExternalBrightnessChanged)
        {
            var watcher = new WmiBrightnessEventSubscription(onExternalBrightnessChanged);
            watcher.Start();
            return watcher;
        }

        private static IWbemServices? ConnectRootWmi()
        {
            IWbemLocator? locator = null;
            try
            {
                Type? locatorType = Type.GetTypeFromCLSID(ClsidWbemLocator);
                if (locatorType is null)
                {
                    return null;
                }

                locator = Activator.CreateInstance(locatorType) as IWbemLocator;
                if (locator is null)
                {
                    return null;
                }

                int hr = locator.ConnectServer(
                    @"root\wmi",
                    null,
                    null,
                    null,
                    0,
                    null,
                    nint.Zero,
                    out IWbemServices? services);

                if (hr < 0 || services is null)
                {
                    return null;
                }

                ApplyProxyBlanket(services);
                return services;
            }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidCastException)
            {
                return null;
            }
            finally
            {
                ReleaseCom(locator);
            }
        }

        private static void ApplyProxyBlanket(object comObject)
        {
            _ = Win32Interop.CoSetProxyBlanket(
                comObject,
                RpcCAuthnWinnt,
                RpcCAuthzNone,
                nint.Zero,
                RpcCAuthnLevelCall,
                RpcCImpLevelImpersonate,
                nint.Zero,
                0);
        }

        private static void ReleaseCom(object? obj)
        {
            if (obj is not null && Marshal.IsComObject(obj))
            {
                try
                {
                    _ = Marshal.ReleaseComObject(obj);
                }
                catch (COMException)
                {
                }
            }
        }

        internal sealed class WmiBrightnessEventSubscription : IDisposable
        {
            private readonly Action<double> _onChanged;
            private readonly Action<CancellationToken, Action<double>>? _loopOverride;
            private readonly int _joinTimeoutMs;
            private readonly CancellationTokenSource _cts = new();
            private readonly CancellationToken _token;
            private Thread? _thread;
            private int _disposed;
            private int _ctsDisposed;

            public WmiBrightnessEventSubscription(
                Action<double> onChanged,
                Action<CancellationToken, Action<double>>? loopOverride = null,
                int joinTimeoutMs = 1500)
            {
                _onChanged = onChanged ?? throw new ArgumentNullException(nameof(onChanged));
                _loopOverride = loopOverride;
                _joinTimeoutMs = Math.Max(0, joinTimeoutMs);
                _token = _cts.Token;
            }

            internal bool IsCancellationSourceDisposed => Volatile.Read(ref _ctsDisposed) == 1;

            public void Start()
            {
                _thread = new Thread(RunLoop)
                {
                    IsBackground = true,
                    Name = "WmiBrightnessWatcher",
                };
                _thread.SetApartmentState(ApartmentState.MTA);
                _thread.Start();
            }

            private void RunLoop()
            {
                try
                {
                    if (_loopOverride is not null)
                    {
                        _loopOverride(_token, _onChanged);
                    }
                    else
                    {
                        RunNativeWmiLoop();
                    }
                }
                catch (Exception ex) when (ex is FormatException
                                               or OverflowException
                                               or ObjectDisposedException
                                               or UnauthorizedAccessException
                                               or COMException
                                               or InvalidCastException
                                               or OperationCanceledException)
                {
                    System.Diagnostics.Debug.WriteLine($"WmiBrightnessWatcher stopped safely: {ex.Message}");
                }
                catch (Exception ex)
                {
                    // Guard raw Thread against any WMI/COM/conversion/disposal errors so host never crashes.
                    System.Diagnostics.Debug.WriteLine($"WmiBrightnessWatcher stopped safely: {ex.Message}");
                }
            }

            private void RunNativeWmiLoop()
            {
                IWbemServices? services = null;
                IEnumWbemClassObject? enumerator = null;

                try
                {
                    services = ConnectRootWmi();
                    if (services is null || _token.IsCancellationRequested)
                    {
                        return;
                    }

                    int hr = services.ExecNotificationQuery(
                        "WQL",
                        "SELECT * FROM WmiMonitorBrightnessEvent",
                        WbemFlagForwardOnly | WbemFlagReturnImmediately,
                        nint.Zero,
                        out enumerator);

                    if (hr < 0 || enumerator is null)
                    {
                        return;
                    }

                    ApplyProxyBlanket(enumerator);
                    IWbemClassObject[] objects = new IWbemClassObject[1];

                    while (!_token.IsCancellationRequested)
                    {
                        int nextHr = enumerator.Next(1000, 1, objects, out uint returned);
                        if (_token.IsCancellationRequested)
                        {
                            break;
                        }

                        if (nextHr == WbemTimedOut)
                        {
                            continue;
                        }

                        if (nextHr != 0 || returned == 0 || objects[0] is null)
                        {
                            break;
                        }

                        try
                        {
                            if (objects[0].Get("Brightness", 0, out object? rawVal, out _, out _) >= 0 && rawVal is not null)
                            {
                                byte pct = Convert.ToByte(rawVal, CultureInfo.InvariantCulture);
                                _onChanged(Math.Clamp(pct / 100.0, 0.0, 1.0));
                            }
                        }
                        catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException)
                        {
                            // Skip malformed event payload without crashing background watcher thread.
                        }
                        finally
                        {
                            ReleaseCom(objects[0]);
                        }
                    }
                }
                finally
                {
                    ReleaseCom(enumerator);
                    ReleaseCom(services);
                }
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                {
                    return;
                }

                _cts.Cancel();
                bool joined = _thread?.Join(TimeSpan.FromMilliseconds(_joinTimeoutMs)) ?? true;
                if (joined)
                {
                    _cts.Dispose();
                    Volatile.Write(ref _ctsDisposed, 1);
                }
            }
        }

        [ComImport]
        [Guid("DC12A687-737F-11CF-884D-00AA004B2E24")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IWbemLocator
        {
            [PreserveSig]
            int ConnectServer(
                [MarshalAs(UnmanagedType.BStr)] string strNetworkResource,
                [MarshalAs(UnmanagedType.BStr)] string? strUser,
                [MarshalAs(UnmanagedType.BStr)] string? strPassword,
                [MarshalAs(UnmanagedType.BStr)] string? strLocale,
                int lSecurityFlags,
                [MarshalAs(UnmanagedType.BStr)] string? strAuthority,
                nint pCtx,
                out IWbemServices? ppNamespace);
        }

        [ComImport]
        [Guid("9556DC99-828C-11CF-A37E-00AA003240C7")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IWbemServices
        {
            [PreserveSig] int OpenNamespace([MarshalAs(UnmanagedType.BStr)] string strNamespace, int lFlags, nint pCtx, out IWbemServices? ppWorkingNamespace, nint ppResult);
            [PreserveSig] int CancelAsyncCall(nint pSink);
            [PreserveSig] int QueryObjectSink(int lFlags, out nint ppResponseHandler);
            [PreserveSig] int GetObject([MarshalAs(UnmanagedType.BStr)] string strObjectPath, int lFlags, nint pCtx, out IWbemClassObject? ppObject, nint ppCallResult);
            [PreserveSig] int GetObjectAsync([MarshalAs(UnmanagedType.BStr)] string strObjectPath, int lFlags, nint pCtx, nint pResponseHandler);
            [PreserveSig] int PutClass(IWbemClassObject pObject, int lFlags, nint pCtx, nint ppCallResult);
            [PreserveSig] int PutClassAsync(IWbemClassObject pObject, int lFlags, nint pCtx, nint pResponseHandler);
            [PreserveSig] int DeleteClass([MarshalAs(UnmanagedType.BStr)] string strClass, int lFlags, nint pCtx, nint ppCallResult);
            [PreserveSig] int DeleteClassAsync([MarshalAs(UnmanagedType.BStr)] string strClass, int lFlags, nint pCtx, nint pResponseHandler);
            [PreserveSig] int CreateClassEnum([MarshalAs(UnmanagedType.BStr)] string strSuperclass, int lFlags, nint pCtx, out IEnumWbemClassObject? ppEnum);
            [PreserveSig] int CreateClassEnumAsync([MarshalAs(UnmanagedType.BStr)] string strSuperclass, int lFlags, nint pCtx, nint pResponseHandler);
            [PreserveSig] int PutInstance(IWbemClassObject pInst, int lFlags, nint pCtx, nint ppCallResult);
            [PreserveSig] int PutInstanceAsync(IWbemClassObject pInst, int lFlags, nint pCtx, nint pResponseHandler);
            [PreserveSig] int DeleteInstance([MarshalAs(UnmanagedType.BStr)] string strObjectPath, int lFlags, nint pCtx, nint ppCallResult);
            [PreserveSig] int DeleteInstanceAsync([MarshalAs(UnmanagedType.BStr)] string strObjectPath, int lFlags, nint pCtx, nint pResponseHandler);
            [PreserveSig] int CreateInstanceEnum([MarshalAs(UnmanagedType.BStr)] string strFilter, int lFlags, nint pCtx, out IEnumWbemClassObject? ppEnum);
            [PreserveSig] int CreateInstanceEnumAsync([MarshalAs(UnmanagedType.BStr)] string strFilter, int lFlags, nint pCtx, nint pResponseHandler);
            [PreserveSig] int ExecQuery([MarshalAs(UnmanagedType.BStr)] string strQueryLanguage, [MarshalAs(UnmanagedType.BStr)] string strQuery, int lFlags, nint pCtx, out IEnumWbemClassObject? ppEnum);
            [PreserveSig] int ExecQueryAsync([MarshalAs(UnmanagedType.BStr)] string strQueryLanguage, [MarshalAs(UnmanagedType.BStr)] string strQuery, int lFlags, nint pCtx, nint pResponseHandler);
            [PreserveSig] int ExecNotificationQuery([MarshalAs(UnmanagedType.BStr)] string strQueryLanguage, [MarshalAs(UnmanagedType.BStr)] string strQuery, int lFlags, nint pCtx, out IEnumWbemClassObject? ppEnum);
            [PreserveSig] int ExecNotificationQueryAsync([MarshalAs(UnmanagedType.BStr)] string strQueryLanguage, [MarshalAs(UnmanagedType.BStr)] string strQuery, int lFlags, nint pCtx, nint pResponseHandler);
            [PreserveSig] int ExecMethod([MarshalAs(UnmanagedType.BStr)] string strObjectPath, [MarshalAs(UnmanagedType.BStr)] string strMethodName, int lFlags, nint pCtx, IWbemClassObject? pInParams, out IWbemClassObject? ppOutParams, nint ppCallResult);
            [PreserveSig] int ExecMethodAsync([MarshalAs(UnmanagedType.BStr)] string strObjectPath, [MarshalAs(UnmanagedType.BStr)] string strMethodName, int lFlags, nint pCtx, IWbemClassObject? pInParams, nint pResponseHandler);
        }

        [ComImport]
        [Guid("027947E1-D731-11CE-A357-000000000001")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IEnumWbemClassObject
        {
            [PreserveSig] int Reset();
            [PreserveSig] int Next(int lTimeout, uint uCount, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] IWbemClassObject[] apObjects, out uint puReturned);
            [PreserveSig] int NextAsync(uint uCount, nint pSink);
            [PreserveSig] int Clone(out IEnumWbemClassObject ppEnum);
            [PreserveSig] int Skip(int lTimeout, uint nCount);
        }

        [ComImport]
        [Guid("DC12A681-737F-11CF-884D-00AA004B2E24")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IWbemClassObject
        {
            [PreserveSig] int GetQualifierSet(out nint ppQualSet);
            [PreserveSig] int Get([MarshalAs(UnmanagedType.LPWStr)] string wszName, int lFlags, [MarshalAs(UnmanagedType.Struct)] out object? pVal, out int pType, out int plFlavor);
            [PreserveSig] int Put([MarshalAs(UnmanagedType.LPWStr)] string wszName, int lFlags, [In, MarshalAs(UnmanagedType.Struct)] ref object pVal, int lType);
            [PreserveSig] int Delete([MarshalAs(UnmanagedType.LPWStr)] string wszName);
            [PreserveSig] int GetNames([MarshalAs(UnmanagedType.LPWStr)] string? wszQualifierName, int lFlags, nint pQualifierVal, out nint pNames);
            [PreserveSig] int BeginEnumeration(int lEnumFlags);
            [PreserveSig] int Next(int lFlags, [MarshalAs(UnmanagedType.BStr)] out string strName, [MarshalAs(UnmanagedType.Struct)] out object pVal, out int pType, out int plFlavor);
            [PreserveSig] int EndEnumeration();
            [PreserveSig] int GetPropertyQualifierSet([MarshalAs(UnmanagedType.LPWStr)] string wszProperty, out nint ppQualSet);
            [PreserveSig] int Clone(out IWbemClassObject ppCopy);
            [PreserveSig] int GetObjectText(int lFlags, [MarshalAs(UnmanagedType.BStr)] out string pstrObjectText);
            [PreserveSig] int SpawnDerivedClass(int lFlags, out IWbemClassObject ppNewClass);
            [PreserveSig] int SpawnInstance(int lFlags, out IWbemClassObject? ppNewInstance);
            [PreserveSig] int CompareTo(int lFlags, IWbemClassObject pCompareTo);
            [PreserveSig] int GetPropertyOrigin([MarshalAs(UnmanagedType.LPWStr)] string wszName, [MarshalAs(UnmanagedType.BStr)] out string pstrClassName);
            [PreserveSig] int InheritsFrom([MarshalAs(UnmanagedType.LPWStr)] string strAncestor);
            [PreserveSig] int GetMethod([MarshalAs(UnmanagedType.LPWStr)] string wszName, int lFlags, out IWbemClassObject? ppInSignature, out IWbemClassObject? ppOutSignature);
        }
    }
}
