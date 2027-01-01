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
    private static readonly Guid IidIAudioSessionManager2 = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
    private static readonly Guid ClsidPolicyConfig = new("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");
    private static readonly PROPERTYKEY PkeyDeviceFriendlyName = new()
    {
        fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
        pid = 14,
    };

    private const uint DeviceStateActive = 0x00000001;
    private const uint StgmRead = 0x00000000;
    private const ushort VtLpwstr = 31;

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
    public event Action? DevicesChanged;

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

    internal static string ClassifyAudioOutputKind(string? deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            return "speaker";
        }

        string lower = deviceName.ToLowerInvariant();
        if (lower.Contains("bluetooth") || lower.Contains("hands-free") || lower.Contains("airpods") || lower.Contains("buds") || lower.Contains("tws") || lower.Contains("bose") || lower.Contains("wh-1000"))
        {
            return "bluetooth";
        }

        if (lower.Contains("headphone") || lower.Contains("headset") || lower.Contains("earphone"))
        {
            return "headphones";
        }

        if (lower.Contains("hdmi") || lower.Contains("displayport") || lower.Contains("nvidia") || lower.Contains("amd") || lower.Contains("monitor"))
        {
            return "hdmi";
        }

        return "speaker";
    }

    public IReadOnlyList<MyPartner.Core.Bridge.AudioOutputDeviceInfo> ListActiveRenderEndpoints()
    {
        IMMDeviceEnumerator? enumeratorSnapshot;
        lock (_sync)
        {
            if (_disposed || _enumerator is null)
            {
                return [];
            }

            enumeratorSnapshot = _enumerator;
        }

        return EnumerateEndpoints(enumeratorSnapshot, _dataFlow, _role)
            .Select(static d => new MyPartner.Core.Bridge.AudioOutputDeviceInfo(
                d.Id,
                d.Name,
                d.IsDefault,
                ClassifyAudioOutputKind(d.Name)))
            .ToArray();
    }

    public IReadOnlyList<MyPartner.Core.Bridge.AppAudioSessionInfo> ListAppAudioSessions()
    {
        IMMDeviceEnumerator? enumeratorSnapshot;
        lock (_sync)
        {
            if (_disposed || _enumerator is null)
            {
                return [];
            }

            enumeratorSnapshot = _enumerator;
        }

        var results = new List<MyPartner.Core.Bridge.AppAudioSessionInfo>();
        IMMDevice? defaultDevice = null;
        object? managerObj = null;
        IAudioSessionEnumerator? sessionEnum = null;

        try
        {
            if (enumeratorSnapshot.GetDefaultAudioEndpoint((int)_dataFlow, (int)_role, out defaultDevice) < 0 ||
                defaultDevice is null)
            {
                return [];
            }

            Guid iid = IidIAudioSessionManager2;
            if (defaultDevice.Activate(ref iid, ClsCtxAll, 0, out managerObj) < 0 ||
                managerObj is not IAudioSessionManager2 manager)
            {
                return [];
            }

            if (manager.GetSessionEnumerator(out sessionEnum) < 0 || sessionEnum is null)
            {
                return [];
            }

            if (sessionEnum.GetCount(out int count) < 0 || count <= 0)
            {
                return [];
            }

            var seenSessionIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                IAudioSessionControl? control = null;
                try
                {
                    if (sessionEnum.GetSession(i, out control) < 0 || control is null)
                    {
                        continue;
                    }

                    if (control.GetState(out int state) < 0 || state == 2) // AudioSessionStateExpired = 2
                    {
                        continue;
                    }

                    if (control is not IAudioSessionControl2 control2 ||
                        control is not ISimpleAudioVolume simpleVol)
                    {
                        continue;
                    }

                    bool isSystemSounds = control2.IsSystemSoundsSession() == 0;
                    _ = control2.GetProcessId(out uint pidRaw);
                    int pid = (int)pidRaw;

                    string sessionId = string.Empty;
                    if (control2.GetSessionInstanceIdentifier(out string? instanceId) >= 0 &&
                        !string.IsNullOrWhiteSpace(instanceId))
                    {
                        sessionId = instanceId;
                    }
                    else if (control2.GetSessionIdentifier(out string? genericId) >= 0 &&
                             !string.IsNullOrWhiteSpace(genericId))
                    {
                        sessionId = genericId;
                    }

                    if (string.IsNullOrWhiteSpace(sessionId) || !seenSessionIds.Add(sessionId))
                    {
                        continue;
                    }

                    string rawDisplayName = string.Empty;
                    if (control.GetDisplayName(out string? dn) >= 0 && !string.IsNullOrWhiteSpace(dn))
                    {
                        rawDisplayName = dn;
                    }

                    (string displayName, string processName) = ResolveSessionAppName(rawDisplayName, pid, isSystemSounds);

                    float level = 1.0f;
                    bool isMuted = false;
                    _ = simpleVol.GetMasterVolume(out level);
                    _ = simpleVol.GetMute(out isMuted);

                    int volumePct = (int)Math.Round(Math.Clamp(float.IsFinite(level) ? level : 0f, 0f, 1f) * 100f);
                    string accent = ClassifyAppAccentColor(processName, displayName, isSystemSounds);

                    results.Add(new MyPartner.Core.Bridge.AppAudioSessionInfo(
                        SessionId: sessionId,
                        ProcessId: pid,
                        DisplayName: displayName,
                        ProcessName: processName,
                        VolumePercent: volumePct,
                        IsMuted: isMuted,
                        IsActive: state == 1, // AudioSessionStateActive = 1
                        AccentColor: accent));
                }
                catch (COMException)
                {
                    // Skip transient audio sessions that vanished during enumeration.
                }
                finally
                {
                    ReleaseComObjectSafely(control);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException or NotSupportedException)
        {
            return [];
        }
        finally
        {
            ReleaseComObjectSafely(sessionEnum);
            ReleaseComObjectSafely(managerObj);
            ReleaseComObjectSafely(defaultDevice);
        }

        return results
            .OrderByDescending(static s => s.IsActive)
            .ThenBy(static s => s.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public bool TrySetAppSessionVolume(string sessionId, double normalizedVolume, Guid eventContext)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return false;
        }

        float clamped = (float)Math.Clamp(double.IsFinite(normalizedVolume) ? normalizedVolume : 0.0, 0.0, 1.0);
        return WithMatchingAppSession(sessionId, simpleVol =>
        {
            Guid ctx = eventContext;
            if (clamped > 0f && simpleVol.GetMute(out bool muted) >= 0 && muted)
            {
                _ = simpleVol.SetMute(false, ref ctx);
            }

            return simpleVol.SetMasterVolume(clamped, ref ctx) >= 0;
        });
    }

    public bool TrySetAppSessionMute(string sessionId, bool muted, Guid eventContext)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return false;
        }

        return WithMatchingAppSession(sessionId, simpleVol =>
        {
            Guid ctx = eventContext;
            return simpleVol.SetMute(muted, ref ctx) >= 0;
        });
    }

    private bool WithMatchingAppSession(string targetSessionId, Func<ISimpleAudioVolume, bool> action)
    {
        IMMDeviceEnumerator? enumeratorSnapshot;
        lock (_sync)
        {
            if (_disposed || _enumerator is null)
            {
                return false;
            }

            enumeratorSnapshot = _enumerator;
        }

        IMMDevice? defaultDevice = null;
        object? managerObj = null;
        IAudioSessionEnumerator? sessionEnum = null;

        try
        {
            if (enumeratorSnapshot.GetDefaultAudioEndpoint((int)_dataFlow, (int)_role, out defaultDevice) < 0 ||
                defaultDevice is null)
            {
                return false;
            }

            Guid iid = IidIAudioSessionManager2;
            if (defaultDevice.Activate(ref iid, ClsCtxAll, 0, out managerObj) < 0 ||
                managerObj is not IAudioSessionManager2 manager)
            {
                return false;
            }

            if (manager.GetSessionEnumerator(out sessionEnum) < 0 || sessionEnum is null)
            {
                return false;
            }

            if (sessionEnum.GetCount(out int count) < 0 || count <= 0)
            {
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                IAudioSessionControl? control = null;
                try
                {
                    if (sessionEnum.GetSession(i, out control) < 0 || control is null)
                    {
                        continue;
                    }

                    if (control is not IAudioSessionControl2 control2 ||
                        control is not ISimpleAudioVolume simpleVol)
                    {
                        continue;
                    }

                    string? instanceId = null;
                    string? genericId = null;
                    _ = control2.GetSessionInstanceIdentifier(out instanceId);
                    _ = control2.GetSessionIdentifier(out genericId);

                    if (string.Equals(instanceId, targetSessionId, StringComparison.Ordinal) ||
                        string.Equals(genericId, targetSessionId, StringComparison.Ordinal))
                    {
                        return action(simpleVol);
                    }
                }
                catch (COMException)
                {
                    // Session disappeared mid-loop; keep scanning.
                }
                finally
                {
                    ReleaseComObjectSafely(control);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
        finally
        {
            ReleaseComObjectSafely(sessionEnum);
            ReleaseComObjectSafely(managerObj);
            ReleaseComObjectSafely(defaultDevice);
        }

        return false;
    }

    private static (string DisplayName, string ProcessName) ResolveSessionAppName(string rawDisplayName, int pid, bool isSystemSounds)
    {
        if (isSystemSounds)
        {
            return ("System Sounds", "system");
        }

        string processName = string.Empty;
        if (pid > 0)
        {
            try
            {
                using var proc = System.Diagnostics.Process.GetProcessById(pid);
                processName = proc.ProcessName ?? string.Empty;
            }
            catch
            {
                // Access denied or process exited.
            }
        }

        if (!string.IsNullOrWhiteSpace(rawDisplayName) &&
            !rawDisplayName.StartsWith("@%", StringComparison.Ordinal) &&
            !rawDisplayName.Contains("AudioSrv.Dll", StringComparison.OrdinalIgnoreCase))
        {
            string display = rawDisplayName.Trim();
            if (display.Length > 48)
            {
                display = display[..48];
            }

            return (display, string.IsNullOrWhiteSpace(processName) ? display : processName);
        }

        if (!string.IsNullOrWhiteSpace(processName))
        {
            string pretty = FormatProcessDisplayName(processName);
            return (pretty, processName);
        }

        return ($"App #{pid}", "app");
    }

    private static string FormatProcessDisplayName(string processName)
    {
        return processName.ToLowerInvariant() switch
        {
            "spotify" => "Spotify",
            "discord" => "Discord",
            "chrome" => "Google Chrome",
            "msedge" => "Microsoft Edge",
            "firefox" => "Firefox",
            "brave" => "Brave",
            "opera" => "Opera",
            "steam" => "Steam",
            "vlc" => "VLC Media Player",
            "foobar2000" => "foobar2000",
            "mpv" => "mpv",
            "obs64" => "OBS Studio",
            "tiktoklivestudio" => "TikTok LIVE Studio",
            "telegram" => "Telegram",
            "whatsapp" => "WhatsApp",
            "slack" => "Slack",
            "teams" or "ms-teams" => "Microsoft Teams",
            "zoom" => "Zoom",
            _ => char.ToUpperInvariant(processName[0]) + (processName.Length > 1 ? processName[1..] : string.Empty),
        };
    }

    internal static string ClassifyAppAccentColor(string processName, string displayName, bool isSystemSounds)
    {
        if (isSystemSounds)
        {
            return "#64D2FF";
        }

        string combined = $"{processName} {displayName}".ToLowerInvariant();
        if (combined.Contains("spotify"))
        {
            return "#1DB954";
        }

        if (combined.Contains("discord"))
        {
            return "#5865F2";
        }

        if (combined.Contains("chrome") || combined.Contains("edge") || combined.Contains("firefox") || combined.Contains("brave") || combined.Contains("opera"))
        {
            return "#4285F4";
        }

        if (combined.Contains("steam") || combined.Contains("rocketleague") || combined.Contains("valorant") || combined.Contains("game") || combined.Contains("unity") || combined.Contains("unreal") || combined.Contains("epic"))
        {
            return "#FF9F0A";
        }

        if (combined.Contains("obs") || combined.Contains("tiktok") || combined.Contains("twitch") || combined.Contains("youtube"))
        {
            return "#EC4899";
        }

        if (combined.Contains("vlc") || combined.Contains("mpv") || combined.Contains("music"))
        {
            return "#C084FC";
        }

        // Deterministic gentle palette fallback per app name.
        string[] palette = ["#38BDF8", "#8B5CF6", "#30D158", "#F59E0B", "#06B6D4", "#EC4899"];
        int hash = StringComparer.OrdinalIgnoreCase.GetHashCode(combined);
        return palette[Math.Abs(hash % palette.Length)];
    }

    public static IReadOnlyList<MyPartner.Core.Captions.CaptionAudioInputDevice> EnumerateActiveCaptureEndpoints()
    {
        IMMDeviceEnumerator? enumerator = null;
        try
        {
            Type? enumeratorType = Type.GetTypeFromCLSID(ClsidMmDeviceEnumerator);
            if (enumeratorType is null)
            {
                return [];
            }

            enumerator = Activator.CreateInstance(enumeratorType) as IMMDeviceEnumerator;
            if (enumerator is null)
            {
                return [];
            }

            return EnumerateEndpoints(enumerator, EDataFlow.Capture, ERole.Communications)
                .Select(static d => new MyPartner.Core.Captions.CaptionAudioInputDevice(d.Id, d.Name, d.IsDefault))
                .ToArray();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException or NotSupportedException)
        {
            return [];
        }
        finally
        {
            ReleaseComObjectSafely(enumerator);
        }
    }

    private static List<(string Id, string Name, bool IsDefault)> EnumerateEndpoints(
        IMMDeviceEnumerator enumeratorSnapshot,
        EDataFlow dataFlow,
        ERole role)
    {
        var devices = new List<(string Id, string Name, bool IsDefault)>();
        string? defaultId = null;
        IMMDevice? defaultDevice = null;
        IMMDeviceCollection? collection = null;

        try
        {
            if (enumeratorSnapshot.GetDefaultAudioEndpoint((int)dataFlow, (int)role, out defaultDevice) >= 0 &&
                defaultDevice is not null &&
                defaultDevice.GetId(out string id) >= 0)
            {
                defaultId = id;
            }

            int hrEnum = enumeratorSnapshot.EnumAudioEndpoints((int)dataFlow, DeviceStateActive, out collection);
            if (hrEnum < 0 || collection is null || collection.GetCount(out uint count) < 0)
            {
                return [];
            }

            for (uint i = 0; i < count; i++)
            {
                IMMDevice? dev = null;
                IPropertyStore? props = null;
                try
                {
                    if (collection.Item(i, out dev) < 0 || dev is null || dev.GetId(out string devId) < 0 || string.IsNullOrWhiteSpace(devId))
                    {
                        continue;
                    }

                    string name = "Audio Device";
                    if (dev.OpenPropertyStore(StgmRead, out props) >= 0 && props is not null)
                    {
                        PROPERTYKEY key = PkeyDeviceFriendlyName;
                        PROPVARIANT pv = default;
                        try
                        {
                            if (props.GetValue(ref key, out pv) >= 0 && pv.vt == VtLpwstr && pv.pointerValue != 0)
                            {
                                string? readName = Marshal.PtrToStringUni(pv.pointerValue);
                                if (!string.IsNullOrWhiteSpace(readName))
                                {
                                    name = readName.Trim();
                                }
                            }
                        }
                        finally
                        {
                            _ = PropVariantClear(ref pv);
                        }
                    }

                    bool isDefault = string.Equals(devId, defaultId, StringComparison.OrdinalIgnoreCase);
                    devices.Add((devId, name, isDefault));
                }
                catch (COMException)
                {
                    // Skip unavailable or transient audio endpoint.
                }
                finally
                {
                    ReleaseComObjectSafely(props);
                    ReleaseComObjectSafely(dev);
                }
            }
        }
        catch (COMException)
        {
            return [];
        }
        finally
        {
            ReleaseComObjectSafely(collection);
            ReleaseComObjectSafely(defaultDevice);
        }

        devices.Sort(static (a, b) =>
        {
            int defCmp = b.IsDefault.CompareTo(a.IsDefault);
            return defCmp != 0 ? defCmp : StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
        });

        return devices;
    }

    public bool TrySetDefaultRenderEndpoint(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return false;
        }

        lock (_sync)
        {
            if (_disposed)
            {
                return false;
            }
        }

        object? policyObj = null;
        try
        {
            Type? policyType = Type.GetTypeFromCLSID(ClsidPolicyConfig);
            if (policyType is null)
            {
                return false;
            }

            policyObj = Activator.CreateInstance(policyType);
            if (policyObj is not IPolicyConfig policy)
            {
                return false;
            }

            int hr1 = policy.SetDefaultEndpoint(deviceId, (int)ERole.Console);
            int hr2 = policy.SetDefaultEndpoint(deviceId, (int)ERole.Multimedia);
            int hr3 = policy.SetDefaultEndpoint(deviceId, (int)ERole.Communications);

            if (hr1 < 0 && hr2 < 0 && hr3 < 0)
            {
                return false;
            }

            lock (_sync)
            {
                if (!_disposed)
                {
                    _ = BindCurrentEndpointLocked();
                }
            }

            try
            {
                DefaultDeviceChanged?.Invoke();
                DevicesChanged?.Invoke();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Audio output switch notify failed: {ex.Message}");
            }

            return true;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
        finally
        {
            ReleaseComObjectSafely(policyObj);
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
                client.DevicesChanged?.Invoke();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"CoreAudio DefaultDeviceChanged callback failed: {ex.Message}");
            }
        }, this);
    }

    private void OnDeviceTopologyChangedAsync()
    {
        if (_disposed)
        {
            return;
        }

        _ = ThreadPool.QueueUserWorkItem(static state =>
        {
            var client = (CoreAudioEndpointClient)state!;
            if (client._disposed)
            {
                return;
            }

            try
            {
                client.DevicesChanged?.Invoke();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"CoreAudio DevicesChanged callback failed: {ex.Message}");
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
        public int OnDeviceStateChanged(string pwstrDeviceId, uint dwNewState)
        {
            owner.OnDeviceTopologyChangedAsync();
            return 0;
        }

        public int OnDeviceAdded(string pwstrDeviceId)
        {
            owner.OnDeviceTopologyChangedAsync();
            return 0;
        }

        public int OnDeviceRemoved(string pwstrDeviceId)
        {
            owner.OnDeviceTopologyChangedAsync();
            return 0;
        }

        public int OnDefaultDeviceChanged(int flow, int role, string? pwstrDefaultDeviceId)
        {
            owner.OnDefaultDeviceChangedAsync((EDataFlow)flow, (ERole)role);
            return 0;
        }

        public int OnPropertyValueChanged(string pwstrDeviceId, PROPERTYKEY key) => 0;
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int PropVariantClear(ref PROPVARIANT pvar);

    [StructLayout(LayoutKind.Sequential)]
    internal struct PROPVARIANT
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public nint pointerValue;
        public nint pointerValue2;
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
        int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IMMDeviceCollection? ppDevices);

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
    [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceCollection
    {
        [PreserveSig]
        int GetCount(out uint pcDevices);

        [PreserveSig]
        int Item(uint nDevice, out IMMDevice? ppDevice);
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        [PreserveSig]
        int GetCount(out uint cProps);

        [PreserveSig]
        int GetAt(uint iProp, out PROPERTYKEY pkey);

        [PreserveSig]
        int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);

        [PreserveSig]
        int SetValue(ref PROPERTYKEY key, ref PROPVARIANT propvar);

        [PreserveSig]
        int Commit();
    }

    [ComImport]
    [Guid("F8679F50-850A-41CF-9C72-430F290290C8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPolicyConfig
    {
        [PreserveSig]
        int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, out nint ppFormat);

        [PreserveSig]
        int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, [MarshalAs(UnmanagedType.Bool)] bool bDefault, out nint ppFormat);

        [PreserveSig]
        int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName);

        [PreserveSig]
        int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, nint pEndpointFormat, nint mixFormat);

        [PreserveSig]
        int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, [MarshalAs(UnmanagedType.Bool)] bool bDefault, out long pmftDefaultPeriod, out long pmftMinimumPeriod);

        [PreserveSig]
        int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ref long pmftPeriod);

        [PreserveSig]
        int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, nint pMode);

        [PreserveSig]
        int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, nint mode);

        [PreserveSig]
        int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, [MarshalAs(UnmanagedType.Bool)] bool bFxStore, ref PROPERTYKEY key, out PROPVARIANT pv);

        [PreserveSig]
        int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, [MarshalAs(UnmanagedType.Bool)] bool bFxStore, ref PROPERTYKEY key, ref PROPVARIANT propvar);

        [PreserveSig]
        int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string wszDeviceId, int role);

        [PreserveSig]
        int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string wszDeviceId, [MarshalAs(UnmanagedType.Bool)] bool bVisible);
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
        int OpenPropertyStore(uint stgmAccess, out IPropertyStore? ppProperties);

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

    [ComImport]
    [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionManager2
    {
        // IAudioSessionManager methods (slots 3..4)
        [PreserveSig]
        int GetAudioSessionControl(nint audioSessionGuid, uint streamFlags, out IAudioSessionControl? sessionControl);

        [PreserveSig]
        int GetSimpleAudioVolume(nint audioSessionGuid, uint streamFlags, out ISimpleAudioVolume? audioVolume);

        // IAudioSessionManager2 methods (slots 5..9)
        [PreserveSig]
        int GetSessionEnumerator(out IAudioSessionEnumerator? sessionEnum);

        [PreserveSig]
        int RegisterSessionNotification(nint sessionNotification);

        [PreserveSig]
        int UnregisterSessionNotification(nint sessionNotification);

        [PreserveSig]
        int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, nint duckNotification);

        [PreserveSig]
        int UnregisterDuckNotification(nint duckNotification);
    }

    [ComImport]
    [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionEnumerator
    {
        [PreserveSig]
        int GetCount(out int sessionCount);

        [PreserveSig]
        int GetSession(int sessionIndex, out IAudioSessionControl? session);
    }

    [ComImport]
    [Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionControl
    {
        [PreserveSig]
        int GetState(out int state);

        [PreserveSig]
        int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string? displayName);

        [PreserveSig]
        int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);

        [PreserveSig]
        int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string? iconPath);

        [PreserveSig]
        int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);

        [PreserveSig]
        int GetGroupingParam(out Guid groupingId);

        [PreserveSig]
        int SetGroupingParam(ref Guid groupingId, ref Guid eventContext);

        [PreserveSig]
        int RegisterAudioSessionNotification(nint newNotifications);

        [PreserveSig]
        int UnregisterAudioSessionNotification(nint newNotifications);
    }

    [ComImport]
    [Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionControl2
    {
        // IAudioSessionControl methods (slots 3..11)
        [PreserveSig]
        int GetState(out int state);

        [PreserveSig]
        int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string? displayName);

        [PreserveSig]
        int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);

        [PreserveSig]
        int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string? iconPath);

        [PreserveSig]
        int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);

        [PreserveSig]
        int GetGroupingParam(out Guid groupingId);

        [PreserveSig]
        int SetGroupingParam(ref Guid groupingId, ref Guid eventContext);

        [PreserveSig]
        int RegisterAudioSessionNotification(nint newNotifications);

        [PreserveSig]
        int UnregisterAudioSessionNotification(nint newNotifications);

        // IAudioSessionControl2 methods (slots 12..16)
        [PreserveSig]
        int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string? sessionIdentifier);

        [PreserveSig]
        int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string? sessionInstanceIdentifier);

        [PreserveSig]
        int GetProcessId(out uint processId);

        [PreserveSig]
        int IsSystemSoundsSession();

        [PreserveSig]
        int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
    }

    [ComImport]
    [Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISimpleAudioVolume
    {
        [PreserveSig]
        int SetMasterVolume(float level, ref Guid eventContext);

        [PreserveSig]
        int GetMasterVolume(out float level);

        [PreserveSig]
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);

        [PreserveSig]
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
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
        Pcm24 = 3,
        Pcm32 = 4,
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

        if (fmt.wFormatTag == WaveFormatPcm && fmt.wBitsPerSample == 24)
        {
            return WasapiSampleEncoding.Pcm24;
        }

        if (fmt.wFormatTag == WaveFormatPcm && fmt.wBitsPerSample == 32)
        {
            return WasapiSampleEncoding.Pcm32;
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

            if (subFormat == KsDataFormatSubtypePcm && fmt.wBitsPerSample == 24)
            {
                return WasapiSampleEncoding.Pcm24;
            }

            if (subFormat == KsDataFormatSubtypePcm && fmt.wBitsPerSample == 32)
            {
                return WasapiSampleEncoding.Pcm32;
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
