using System.Runtime.InteropServices;

namespace MyPartner.Host.Interop;

internal enum EDataFlow
{
    Render = 0,
    Capture = 1,
    All = 2,
}

internal enum ERole
{
    Console = 0,
    Multimedia = 1,
    Communications = 2,
}

internal readonly record struct CoreAudioVolumeNotification(
    Guid EventContext,
    bool IsMuted,
    double ScalarVolume);

/// <summary>
/// Thread-safe Core Audio endpoint volume monitor and controller supporting both render (speaker)
/// and capture (microphone) endpoints with automatic rebinding when the Windows default device changes.
/// </summary>
internal sealed class CoreAudioEndpointClient : IDisposable
{
    private const uint ClsCtxAll = 0x17;
    private static readonly Guid ClsidMmDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidIAudioEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");

    private readonly EDataFlow _dataFlow;
    private readonly ERole _role;
    private readonly object _sync = new();
    private readonly NotificationClientSink _notificationSink;
    private readonly VolumeCallbackSink _volumeCallbackSink;

    private IMMDeviceEnumerator? _enumerator;
    private IAudioEndpointVolume? _endpointVolume;
    private bool _disposed;

    public CoreAudioEndpointClient(EDataFlow dataFlow, ERole role = ERole.Multimedia)
    {
        _dataFlow = dataFlow;
        _role = role;
        _notificationSink = new NotificationClientSink(this);
        _volumeCallbackSink = new VolumeCallbackSink(this);
    }

    public event Action<CoreAudioVolumeNotification>? VolumeChanged;
    public event Action? DefaultDeviceChanged;

    public bool Initialize()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return false;
            }

            try
            {
                if (_enumerator is null)
                {
                    Type? enumeratorType = Type.GetTypeFromCLSID(ClsidMmDeviceEnumerator);
                    if (enumeratorType is null)
                    {
                        return false;
                    }

                    object? instance = Activator.CreateInstance(enumeratorType);
                    if (instance is not IMMDeviceEnumerator enumerator)
                    {
                        return false;
                    }

                    _enumerator = enumerator;
                    _ = _enumerator.RegisterEndpointNotificationCallback(_notificationSink);
                }

                return BindCurrentEndpointLocked();
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException or NotSupportedException)
            {
                return false;
            }
        }
    }

    public bool TryGetVolumeState(out double scalarVolume, out bool isMuted)
    {
        scalarVolume = 0;
        isMuted = false;

        lock (_sync)
        {
            if (_disposed || _endpointVolume is null)
            {
                return false;
            }

            try
            {
                int hrLevel = _endpointVolume.GetMasterVolumeLevelScalar(out float level);
                int hrMute = _endpointVolume.GetMute(out bool muted);
                if (hrLevel < 0 || hrMute < 0)
                {
                    return false;
                }

                scalarVolume = Math.Clamp(level, 0.0, 1.0);
                isMuted = muted;
                return true;
            }
            catch (COMException)
            {
                return false;
            }
        }
    }

    public bool TrySetMasterVolumeScalar(double normalizedVolume, Guid eventContext)
    {
        float clamped = (float)Math.Clamp(double.IsFinite(normalizedVolume) ? normalizedVolume : 0.0, 0.0, 1.0);
        lock (_sync)
        {
            if (_disposed || _endpointVolume is null)
            {
                return false;
            }

            try
            {
                Guid ctx = eventContext;
                return _endpointVolume.SetMasterVolumeLevelScalar(clamped, ref ctx) >= 0;
            }
            catch (COMException)
            {
                return false;
            }
        }
    }

    public bool TrySetMute(bool isMuted, Guid eventContext)
    {
        lock (_sync)
        {
            if (_disposed || _endpointVolume is null)
            {
                return false;
            }

            try
            {
                Guid ctx = eventContext;
                return _endpointVolume.SetMute(isMuted, ref ctx) >= 0;
            }
            catch (COMException)
            {
                return false;
            }
        }
    }

    private bool BindCurrentEndpointLocked()
    {
        ReleaseCurrentEndpointLocked();

        if (_enumerator is null || _disposed)
        {
            return false;
        }

        IMMDevice? device = null;
        try
        {
            int hrDevice = _enumerator.GetDefaultAudioEndpoint((int)_dataFlow, (int)_role, out device);
            if (hrDevice < 0 || device is null)
            {
                return false;
            }

            Guid iid = IidIAudioEndpointVolume;
            int hrActivate = device.Activate(ref iid, ClsCtxAll, nint.Zero, out object activated);
            if (hrActivate < 0 || activated is not IAudioEndpointVolume endpointVolume)
            {
                ReleaseComObjectSafely(activated);
                return false;
            }

            _endpointVolume = endpointVolume;
            _ = _endpointVolume.RegisterControlChangeNotify(_volumeCallbackSink);
            return true;
        }
        catch (COMException)
        {
            ReleaseCurrentEndpointLocked();
            return false;
        }
        finally
        {
            ReleaseComObjectSafely(device);
        }
    }

    private void ReleaseCurrentEndpointLocked()
    {
        if (_endpointVolume is null)
        {
            return;
        }

        try
        {
            _ = _endpointVolume.UnregisterControlChangeNotify(_volumeCallbackSink);
        }
        catch (COMException)
        {
            // Device may already be invalidated or removed.
        }
        finally
        {
            ReleaseComObjectSafely(_endpointVolume);
            _endpointVolume = null;
        }
    }

    private void OnDefaultDeviceChangedAsync(EDataFlow flow, ERole role)
    {
        if (_disposed || flow != _dataFlow || (role != _role && role != ERole.Console))
        {
            return;
        }

        // Core Audio forbids synchronous IMMDeviceEnumerator calls inside IMMNotificationClient callbacks.
        _ = ThreadPool.QueueUserWorkItem(static state =>
        {
            var client = (CoreAudioEndpointClient)state!;
            lock (client._sync)
            {
                if (client._disposed)
                {
                    return;
                }

                _ = client.BindCurrentEndpointLocked();
            }

            try
            {
                client.DefaultDeviceChanged?.Invoke();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"CoreAudio DefaultDeviceChanged callback failed: {ex.Message}");
            }
        }, this);
    }

    private void OnVolumeNotify(nint pNotifyData)
    {
        if (_disposed || pNotifyData == 0)
        {
            return;
        }

        try
        {
            AUDIO_VOLUME_NOTIFICATION_DATA data = Marshal.PtrToStructure<AUDIO_VOLUME_NOTIFICATION_DATA>(pNotifyData);
            var notification = new CoreAudioVolumeNotification(
                EventContext: data.guidEventContext,
                IsMuted: data.bMuted,
                ScalarVolume: Math.Clamp(data.fMasterVolume, 0.0, 1.0));
            VolumeChanged?.Invoke(notification);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"CoreAudio OnNotify callback failed: {ex.Message}");
        }
    }

    private static void ReleaseComObjectSafely(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            try
            {
                _ = Marshal.ReleaseComObject(comObject);
            }
            catch (COMException)
            {
                // Best-effort COM release.
            }
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ReleaseCurrentEndpointLocked();

            if (_enumerator is not null)
            {
                try
                {
                    _ = _enumerator.UnregisterEndpointNotificationCallback(_notificationSink);
                }
                catch (COMException)
                {
                    // Best-effort unregister.
                }
                finally
                {
                    ReleaseComObjectSafely(_enumerator);
                    _enumerator = null;
                }
            }
        }
    }

    private sealed class NotificationClientSink(CoreAudioEndpointClient owner) : IMMNotificationClient
    {
        public int OnDeviceStateChanged(string pwstrDeviceId, uint dwNewState) => 0;
        public int OnDeviceAdded(string pwstrDeviceId) => 0;
        public int OnDeviceRemoved(string pwstrDeviceId) => 0;

        public int OnDefaultDeviceChanged(int flow, int role, string? pwstrDefaultDeviceId)
        {
            owner.OnDefaultDeviceChangedAsync((EDataFlow)flow, (ERole)role);
            return 0;
        }

        public int OnPropertyValueChanged(string pwstrDeviceId, PROPERTYKEY key) => 0;
    }

    private sealed class VolumeCallbackSink(CoreAudioEndpointClient owner) : IAudioEndpointVolumeCallback
    {
        public int OnNotify(nint pNotifyData)
        {
            owner.OnVolumeNotify(pNotifyData);
            return 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AUDIO_VOLUME_NOTIFICATION_DATA
    {
        public Guid guidEventContext;

        [MarshalAs(UnmanagedType.Bool)]
        public bool bMuted;

        public float fMasterVolume;
        public uint nChannels;
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out nint ppDevices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? ppEndpoint);

        [PreserveSig]
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice? ppDevice);

        [PreserveSig]
        int RegisterEndpointNotificationCallback(IMMNotificationClient pClient);

        [PreserveSig]
        int UnregisterEndpointNotificationCallback(IMMNotificationClient pClient);
    }

    [ComImport]
    [Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMNotificationClient
    {
        [PreserveSig]
        int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId, uint dwNewState);

        [PreserveSig]
        int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId);

        [PreserveSig]
        int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId);

        [PreserveSig]
        int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? pwstrDefaultDeviceId);

        [PreserveSig]
        int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string pwstrDeviceId, PROPERTYKEY key);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, uint dwClsCtx, nint pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);

        [PreserveSig]
        int OpenPropertyStore(uint stgmAccess, out nint ppProperties);

        [PreserveSig]
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);

        [PreserveSig]
        int GetState(out uint pdwState);
    }

    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolume
    {
        [PreserveSig]
        int RegisterControlChangeNotify(IAudioEndpointVolumeCallback pNotify);

        [PreserveSig]
        int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback pNotify);

        [PreserveSig]
        int GetChannelCount(out uint pnChannelCount);

        [PreserveSig]
        int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);

        [PreserveSig]
        int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);

        [PreserveSig]
        int GetMasterVolumeLevel(out float pfLevelDB);

        [PreserveSig]
        int GetMasterVolumeLevelScalar(out float pfLevel);

        [PreserveSig]
        int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);

        [PreserveSig]
        int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);

        [PreserveSig]
        int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);

        [PreserveSig]
        int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);

        [PreserveSig]
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);

        [PreserveSig]
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);

        [PreserveSig]
        int GetVolumeStepInfo(out uint pnStep, out uint pnStepCount);

        [PreserveSig]
        int VolumeStepUp(ref Guid pguidEventContext);

        [PreserveSig]
        int VolumeStepDown(ref Guid pguidEventContext);

        [PreserveSig]
        int QueryHardwareSupport(out uint pdwHardwareSupportMask);

        [PreserveSig]
        int GetVolumeRange(out float pflVolumeMindB, out float pflVolumeMaxdB, out float pflVolumeIncrementdB);
    }

    [ComImport]
    [Guid("657804FA-D6AD-4496-8A60-352752AF4F89")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolumeCallback
    {
        [PreserveSig]
        int OnNotify(nint pNotifyData);
    }

    internal static readonly Guid ClsidMmDeviceEnumeratorShared = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    internal static readonly Guid IidIAudioClient = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
    internal static readonly Guid IidIAudioCaptureClient = new("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
    internal static readonly Guid KsDataFormatSubtypeIeeeFloat = new("00000003-0000-0010-8000-00AA00389B71");
    internal static readonly Guid KsDataFormatSubtypePcm = new("00000001-0000-0010-8000-00AA00389B71");

    internal const uint WasapiClsCtxAll = 0x17;
    internal const int AudioClientShareModeShared = 0;
    internal const uint AudioClientStreamFlagsLoopback = 0x00020000;
    internal const uint AudioClientBufferFlagsSilent = 0x00000002;
    internal const ushort WaveFormatPcm = 1;
    internal const ushort WaveFormatIeeeFloat = 3;
    internal const ushort WaveFormatExtensible = 0xFFFE;

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct WAVEFORMATEX
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    internal enum WasapiSampleEncoding
    {
        Unsupported = 0,
        Float32 = 1,
        Pcm16 = 2,
    }

    internal static WasapiSampleEncoding DetectWasapiEncoding(nint pWaveFormat, out int channels, out int sampleRate, out int blockAlign)
    {
        channels = 0;
        sampleRate = 0;
        blockAlign = 0;
        if (pWaveFormat == 0)
        {
            return WasapiSampleEncoding.Unsupported;
        }

        WAVEFORMATEX fmt = Marshal.PtrToStructure<WAVEFORMATEX>(pWaveFormat);
        channels = fmt.nChannels;
        sampleRate = (int)fmt.nSamplesPerSec;
        blockAlign = fmt.nBlockAlign;
        if (channels <= 0 || sampleRate <= 0 || blockAlign <= 0)
        {
            return WasapiSampleEncoding.Unsupported;
        }

        if (fmt.wFormatTag == WaveFormatIeeeFloat && fmt.wBitsPerSample == 32)
        {
            return WasapiSampleEncoding.Float32;
        }

        if (fmt.wFormatTag == WaveFormatPcm && fmt.wBitsPerSample == 16)
        {
            return WasapiSampleEncoding.Pcm16;
        }

        if (fmt.wFormatTag == WaveFormatExtensible && fmt.cbSize >= 22)
        {
            // WAVEFORMATEXTENSIBLE puts SubFormat Guid at byte offset 24 (after 18-byte WAVEFORMATEX + 2-byte Samples + 4-byte dwChannelMask).
            Guid subFormat = Marshal.PtrToStructure<Guid>(pWaveFormat + 24);
            if (subFormat == KsDataFormatSubtypeIeeeFloat && fmt.wBitsPerSample == 32)
            {
                return WasapiSampleEncoding.Float32;
            }

            if (subFormat == KsDataFormatSubtypePcm && fmt.wBitsPerSample == 16)
            {
                return WasapiSampleEncoding.Pcm16;
            }
        }

        return WasapiSampleEncoding.Unsupported;
    }

    [ComImport]
    [Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioClient
    {
        [PreserveSig]
        int Initialize(
            int shareMode,
            uint streamFlags,
            long hnsBufferDuration,
            long hnsPeriodicity,
            nint pFormat,
            nint audioSessionGuid);

        [PreserveSig]
        int GetBufferSize(out uint pNumBufferFrames);

        [PreserveSig]
        int GetStreamLatency(out long phnsLatency);

        [PreserveSig]
        int GetCurrentPadding(out uint pNumPaddingFrames);

        [PreserveSig]
        int IsFormatSupported(int shareMode, nint pFormat, out nint ppClosestMatch);

        [PreserveSig]
        int GetMixFormat(out nint ppDeviceFormat);

        [PreserveSig]
        int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);

        [PreserveSig]
        int Start();

        [PreserveSig]
        int Stop();

        [PreserveSig]
        int Reset();

        [PreserveSig]
        int SetEventHandle(nint eventHandle);

        [PreserveSig]
        int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    }

    [ComImport]
    [Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioCaptureClient
    {
        [PreserveSig]
        int GetBuffer(
            out nint ppData,
            out uint pNumFramesToRead,
            out uint pdwFlags,
            out ulong pu64DevicePosition,
            out ulong pu64QPCPosition);

        [PreserveSig]
        int ReleaseBuffer(uint numFramesRead);

        [PreserveSig]
        int GetNextPacketSize(out uint pNumFramesInNextPacket);
    }
}
