using System.Buffers.Binary;
using System.IO;
using System.Security;
using Microsoft.Win32;
using MyPartner.Host.Interop;

namespace MyPartner.Host.Services;

/// <summary>
/// Monitors Windows <c>CapabilityAccessManager\ConsentStore\webcam</c> and <c>microphone</c>
/// across <c>HKCU</c> and <c>HKLM</c> (both packaged and <c>NonPackaged</c> subkeys) using
/// <c>RegNotifyChangeKeyValue</c> plus a 5s verification fallback, emitting <c>privacy:state</c>.
/// </summary>
internal sealed class PrivacyIndicatorService : IDisposable
{
    private const string WebcamConsentSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam";
    private const string MicConsentSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
    private const int PeriodicFallbackMs = 5000;

    private static readonly PrivacyStatePayload InactivePayload = new(
        CameraActive: false,
        CameraApps: [],
        MicActive: false,
        MicApps: []);

    private readonly Action<string, object> _pushToIsland;
    private readonly ManualResetEventSlim _stopEvent = new(initialState: false);
    private readonly object _stateLock = new();

    private Thread? _watcherThread;
    private bool _privacyIndicatorEnabled = true;
    private bool _started;
    private bool _disposed;
    private PrivacyStatePayload _latestState = InactivePayload;

    public PrivacyIndicatorService(Action<string, object> pushToIsland)
    {
        _pushToIsland = pushToIsland ?? throw new ArgumentNullException(nameof(pushToIsland));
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

        RefreshAndEmitIfChanged();

        _watcherThread = new Thread(WatcherLoop)
        {
            IsBackground = true,
            Name = "PrivacyIndicatorWatcher",
        };
        _watcherThread.Start();
    }

    public void UpdateSettings(HostSettingsSnapshot settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        bool enabledChanged;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            enabledChanged = _privacyIndicatorEnabled != settings.PrivacyIndicatorEnabled;
            _privacyIndicatorEnabled = settings.PrivacyIndicatorEnabled;
        }

        if (enabledChanged)
        {
            RefreshAndEmitIfChanged();
        }
    }

    public void PublishCurrentState()
    {
        PrivacyStatePayload snapshot;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            snapshot = _privacyIndicatorEnabled ? _latestState : InactivePayload;
        }

        SafePushPrivacyState(snapshot);
    }

    internal static bool IsEntryActive(long? lastUsedTimeStart, long? lastUsedTimeStop) =>
        lastUsedTimeStart is > 0 && lastUsedTimeStop is 0;

    internal static long? TryReadRegistryInt64(object? rawValue)
    {
        switch (rawValue)
        {
            case null:
                return null;
            case long l:
                return l;
            case int i:
                return i;
            case ulong ul when ul <= long.MaxValue:
                return (long)ul;
            case uint ui:
                return ui;
            case byte[] bytes when bytes.Length >= 8:
                return BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(0, 8));
            default:
                return null;
        }
    }

    internal static string FormatAppDisplayName(string subKeyName, bool isNonPackaged)
    {
        if (string.IsNullOrWhiteSpace(subKeyName))
        {
            return "Unknown App";
        }

        string trimmed = subKeyName.Trim();
        if (isNonPackaged)
        {
            string normalizedPath = trimmed.Replace('#', '\\');
            string stem = Path.GetFileNameWithoutExtension(normalizedPath);
            if (string.IsNullOrWhiteSpace(stem))
            {
                stem = Path.GetFileName(normalizedPath);
            }

            if (string.IsNullOrWhiteSpace(stem))
            {
                return trimmed;
            }

            if (char.IsLower(stem[0]) && stem.All(char.IsLetter))
            {
                return char.ToUpperInvariant(stem[0]) + stem[1..];
            }

            return stem;
        }

        // Packaged app subkey format: Publisher.AppName_publisherIdHash
        int underscoreIdx = trimmed.LastIndexOf('_');
        if (underscoreIdx > 0 && underscoreIdx < trimmed.Length - 1)
        {
            string suffix = trimmed[(underscoreIdx + 1)..];
            if (suffix.Length >= 8 && suffix.All(char.IsLetterOrDigit))
            {
                trimmed = trimmed[..underscoreIdx];
            }
        }

        int dotIdx = trimmed.IndexOf('.');
        if (dotIdx > 0 && dotIdx < trimmed.Length - 1)
        {
            string prefix = trimmed[..dotIdx];
            if (string.Equals(prefix, "Microsoft", StringComparison.OrdinalIgnoreCase) || IsHexPublisherPrefix(prefix))
            {
                trimmed = trimmed[(dotIdx + 1)..];
            }
        }

        return string.IsNullOrWhiteSpace(trimmed) ? subKeyName : trimmed;
    }

    internal static PrivacyStatePayload BuildPrivacyState(
        IEnumerable<string> cameraApps,
        IEnumerable<string> micApps,
        bool privacyIndicatorEnabled)
    {
        if (!privacyIndicatorEnabled)
        {
            return InactivePayload;
        }

        string[] uniqueCam = NormalizeAppList(cameraApps);
        string[] uniqueMic = NormalizeAppList(micApps);

        return new PrivacyStatePayload(
            CameraActive: uniqueCam.Length > 0,
            CameraApps: uniqueCam,
            MicActive: uniqueMic.Length > 0,
            MicApps: uniqueMic);
    }

    private static string[] NormalizeAppList(IEnumerable<string> apps)
    {
        var deduped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string app in apps)
        {
            if (!string.IsNullOrWhiteSpace(app))
            {
                _ = deduped.Add(app.Trim());
            }
        }

        string[] result = deduped.ToArray();
        Array.Sort(result, StringComparer.OrdinalIgnoreCase);
        return result;
    }

    private static bool IsHexPublisherPrefix(string prefix)
    {
        if (prefix.Length != 8)
        {
            return false;
        }

        for (int i = 0; i < prefix.Length; i++)
        {
            char c = prefix[i];
            bool isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }

    private void WatcherLoop()
    {
        var watches = new List<RegistryWatchEntry>(4);

        try
        {
            TryAddWatch(watches, RegistryHive.CurrentUser, WebcamConsentSubKey);
            TryAddWatch(watches, RegistryHive.CurrentUser, MicConsentSubKey);
            TryAddWatch(watches, RegistryHive.LocalMachine, WebcamConsentSubKey);
            TryAddWatch(watches, RegistryHive.LocalMachine, MicConsentSubKey);

            var waitHandles = new WaitHandle[1 + watches.Count];
            waitHandles[0] = _stopEvent.WaitHandle;
            for (int i = 0; i < watches.Count; i++)
            {
                waitHandles[i + 1] = watches[i].Event;
                ArmWatch(watches[i]);
            }

            while (!_stopEvent.IsSet)
            {
                int signaled = WaitHandle.WaitAny(waitHandles, PeriodicFallbackMs);
                if (signaled == 0 || _stopEvent.IsSet || _disposed)
                {
                    break;
                }

                RefreshAndEmitIfChanged();

                if (signaled > 0 && signaled <= watches.Count)
                {
                    ArmWatch(watches[signaled - 1]);
                }
                else if (signaled == WaitHandle.WaitTimeout)
                {
                    // Re-ensure watches remain armed across any edge case.
                    for (int i = 0; i < watches.Count; i++)
                    {
                        ArmWatch(watches[i]);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is ObjectDisposedException or SecurityException or UnauthorizedAccessException)
        {
            // Shutdown or restricted registry environment.
        }
        finally
        {
            for (int i = 0; i < watches.Count; i++)
            {
                watches[i].Dispose();
            }
        }
    }

    private static void TryAddWatch(List<RegistryWatchEntry> watches, RegistryHive hive, string subKeyPath)
    {
        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            RegistryKey? watchedKey = baseKey.OpenSubKey(subKeyPath, writable: false);
            if (watchedKey is not null)
            {
                watches.Add(new RegistryWatchEntry(watchedKey, new AutoResetEvent(initialState: false)));
            }
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            // Hive or key inaccessible under current user permissions.
        }
    }

    private static void ArmWatch(RegistryWatchEntry entry)
    {
        try
        {
            _ = Win32Interop.RegNotifyChangeKeyValue(
                entry.Key.Handle.DangerousGetHandle(),
                bWatchSubtree: true,
                dwNotifyFilter: Win32Interop.REG_NOTIFY_CHANGE_NAME | Win32Interop.REG_NOTIFY_CHANGE_LAST_SET,
                hEvent: entry.Event.SafeWaitHandle.DangerousGetHandle(),
                fAsynchronous: true);
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        {
            // Key or event closing during teardown.
        }
    }

    private void RefreshAndEmitIfChanged()
    {
        if (_disposed)
        {
            return;
        }

        bool enabled;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            enabled = _privacyIndicatorEnabled;
        }

        PrivacyStatePayload next;
        if (!enabled)
        {
            next = InactivePayload;
        }
        else
        {
            List<string> cameraApps = [];
            List<string> micApps = [];

            ScanConsentStore(RegistryHive.CurrentUser, WebcamConsentSubKey, cameraApps);
            ScanConsentStore(RegistryHive.LocalMachine, WebcamConsentSubKey, cameraApps);
            ScanConsentStore(RegistryHive.CurrentUser, MicConsentSubKey, micApps);
            ScanConsentStore(RegistryHive.LocalMachine, MicConsentSubKey, micApps);

            next = BuildPrivacyState(cameraApps, micApps, privacyIndicatorEnabled: true);
        }

        bool changed;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            changed = !AreStatesEqual(_latestState, next);
            if (changed)
            {
                _latestState = next;
            }
        }

        if (changed)
        {
            SafePushPrivacyState(next);
        }
    }

    private static void ScanConsentStore(RegistryHive hive, string subKeyPath, List<string> targetApps)
    {
        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using RegistryKey? rootKey = baseKey.OpenSubKey(subKeyPath, writable: false);
            if (rootKey is null)
            {
                return;
            }

            string[] subKeyNames = rootKey.GetSubKeyNames();
            for (int i = 0; i < subKeyNames.Length; i++)
            {
                string childName = subKeyNames[i];
                if (string.Equals(childName, "NonPackaged", StringComparison.OrdinalIgnoreCase))
                {
                    ScanNonPackagedContainer(rootKey, targetApps);
                    continue;
                }

                CheckSubKeyActivity(rootKey, childName, isNonPackaged: false, targetApps);
            }
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException or ObjectDisposedException)
        {
            // Ignore restricted or transiently removed registry paths.
        }
    }

    private static void ScanNonPackagedContainer(RegistryKey consentRoot, List<string> targetApps)
    {
        try
        {
            using RegistryKey? nonPackaged = consentRoot.OpenSubKey("NonPackaged", writable: false);
            if (nonPackaged is null)
            {
                return;
            }

            string[] entries = nonPackaged.GetSubKeyNames();
            for (int i = 0; i < entries.Length; i++)
            {
                CheckSubKeyActivity(nonPackaged, entries[i], isNonPackaged: true, targetApps);
            }
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException or ObjectDisposedException)
        {
            // Ignore restricted entries.
        }
    }

    private static void CheckSubKeyActivity(
        RegistryKey parent,
        string childName,
        bool isNonPackaged,
        List<string> targetApps)
    {
        try
        {
            using RegistryKey? childKey = parent.OpenSubKey(childName, writable: false);
            if (childKey is null)
            {
                return;
            }

            long? start = TryReadRegistryInt64(childKey.GetValue("LastUsedTimeStart"));
            long? stop = TryReadRegistryInt64(childKey.GetValue("LastUsedTimeStop"));
            if (IsEntryActive(start, stop))
            {
                targetApps.Add(FormatAppDisplayName(childName, isNonPackaged));
            }
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException or ObjectDisposedException)
        {
            // Ignore per-app permission errors.
        }
    }

    private static bool AreStatesEqual(PrivacyStatePayload a, PrivacyStatePayload b) =>
        a.CameraActive == b.CameraActive &&
        a.MicActive == b.MicActive &&
        a.CameraApps.SequenceEqual(b.CameraApps, StringComparer.Ordinal) &&
        a.MicApps.SequenceEqual(b.MicApps, StringComparer.Ordinal);

    private void SafePushPrivacyState(PrivacyStatePayload payload)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _pushToIsland("privacy:state", payload);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"PrivacyIndicatorService push failed: {ex.Message}");
        }
    }

    public void Dispose() => Dispose(fastShutdown: false);

    public void Dispose(bool fastShutdown)
    {
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _stopEvent.Set();
        if (!fastShutdown)
        {
            bool joined = _watcherThread?.Join(TimeSpan.FromMilliseconds(300)) ?? true;
            if (joined)
            {
                _stopEvent.Dispose();
            }
        }
    }

    private sealed class RegistryWatchEntry(RegistryKey key, AutoResetEvent waitEvent) : IDisposable
    {
        public RegistryKey Key { get; } = key;
        public AutoResetEvent Event { get; } = waitEvent;

        public void Dispose()
        {
            Event.Dispose();
            Key.Dispose();
        }
    }
}
