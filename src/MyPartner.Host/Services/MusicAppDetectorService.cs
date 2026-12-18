using System.Runtime.InteropServices;
using MyPartner.Host.Interop;

namespace MyPartner.Host.Services;

/// <summary>
/// Lightweight background detector monitoring whether a dedicated desktop music player
/// (Spotify, Apple Music, YouTube Music desktop, foobar2000, AIMP, VLC, etc.) or an active SMTC session
/// is open so the Island's subtle RGB halo can react gracefully even before playback starts.
/// </summary>
internal sealed class MusicAppDetectorService : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(6);

    private static readonly HashSet<string> KnownMusicPlayerProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "spotify",
        "applemusic",
        "itunes",
        "musicbee",
        "foobar2000",
        "aimp",
        "aimp3",
        "vlc",
        "tidal",
        "ytmdesktop",
        "youtube music",
        "youtube-music",
        "deezer",
        "amazon music",
        "qobuz",
        "winamp",
        "clementine",
        "strawberry",
        "microsoft.media.player",
        "mediamonkey",
        "mediamonkeyengine",
        "dopamine",
        "potplayermini64",
        "potplayermini",
        "audacious",
        "soundcloud",
        "qqmusic",
        "cloudmusic",
        "kugou",
        "kuwo",
        "joox",
    };

    private readonly Action<string, object> _pushToIsland;
    private readonly object _sync = new();
    private readonly CancellationTokenSource _disposeCts = new();

    private Task? _loopTask;
    private bool _started;
    private bool _disposed;
    private bool _detectionEnabled = true;
    private bool _hasActiveSmtcSession;
    private string? _smtcAppName;
    private MusicPlayerPresencePayload _latest = new(MusicAppDetected: false, AppName: null);

    public MusicAppDetectorService(Action<string, object> pushToIsland)
    {
        _pushToIsland = pushToIsland ?? throw new ArgumentNullException(nameof(pushToIsland));
    }

    public event Action<MusicPlayerPresencePayload>? PresenceChanged;

    internal static bool IsKnownMusicPlayerProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return false;
        }

        string trimmed = processName.Trim();
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^4];
        }

        return KnownMusicPlayerProcesses.Contains(trimmed);
    }

    public void Start()
    {
        lock (_sync)
        {
            if (_disposed || _started)
            {
                return;
            }

            _started = true;
            _loopTask = RunLoopAsync(_disposeCts.Token);
        }
    }

    public void SetDetectionEnabled(bool enabled)
    {
        MusicPlayerPresencePayload? cleared = null;
        bool shouldRefresh = false;

        lock (_sync)
        {
            if (_disposed || _detectionEnabled == enabled)
            {
                return;
            }

            _detectionEnabled = enabled;
            if (!enabled)
            {
                var off = new MusicPlayerPresencePayload(false, null);
                if (off != _latest)
                {
                    _latest = off;
                    cleared = off;
                }
            }
            else
            {
                shouldRefresh = _started && !_hasActiveSmtcSession;
                if (_hasActiveSmtcSession)
                {
                    var smtc = new MusicPlayerPresencePayload(true, _smtcAppName);
                    if (smtc != _latest)
                    {
                        _latest = smtc;
                        cleared = smtc;
                    }
                }
            }
        }

        if (cleared is not null)
        {
            EmitPresence(cleared);
        }

        if (shouldRefresh)
        {
            RefreshNow();
        }
    }

    public void SetHasActiveMediaSession(bool active, string? appName = null)
    {
        MusicPlayerPresencePayload? toEmit = null;
        bool shouldRefresh = false;

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _hasActiveSmtcSession = active;
            _smtcAppName = active ? NormalizeDisplayName(appName) : null;

            if (active)
            {
                MusicPlayerPresencePayload snapshot = _detectionEnabled
                    ? new MusicPlayerPresencePayload(true, _smtcAppName)
                    : new MusicPlayerPresencePayload(false, null);
                if (snapshot != _latest)
                {
                    _latest = snapshot;
                    toEmit = snapshot;
                }
            }
            else if (!_detectionEnabled)
            {
                var off = new MusicPlayerPresencePayload(false, null);
                if (off != _latest)
                {
                    _latest = off;
                    toEmit = off;
                }
            }
            else
            {
                shouldRefresh = true;
            }
        }

        if (toEmit is not null)
        {
            EmitPresence(toEmit);
        }

        if (shouldRefresh)
        {
            RefreshNow();
        }
    }

    public void PublishCurrentState()
    {
        MusicPlayerPresencePayload snapshot;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            snapshot = _latest;
        }

        EmitPresence(snapshot);
    }

    private async Task RunLoopAsync(CancellationToken token)
    {
        RefreshNow();

        using var timer = new PeriodicTimer(PollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                RefreshNow();
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    private void RefreshNow()
    {
        MusicPlayerPresencePayload? earlyEmit = null;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            if (!_detectionEnabled)
            {
                var off = new MusicPlayerPresencePayload(false, null);
                if (off != _latest)
                {
                    _latest = off;
                    earlyEmit = off;
                }

                if (earlyEmit is null)
                {
                    return;
                }
            }
            else if (_hasActiveSmtcSession)
            {
                // Avoid process/window enumeration whenever an active SMTC session already confirms media presence.
                var smtc = new MusicPlayerPresencePayload(true, _smtcAppName);
                if (smtc != _latest)
                {
                    _latest = smtc;
                    earlyEmit = smtc;
                }

                if (earlyEmit is null)
                {
                    return;
                }
            }
        }

        if (earlyEmit is not null)
        {
            EmitPresence(earlyEmit);
            return;
        }

        string? runningApp = FindRunningMusicPlayerName();
        bool changed = false;
        MusicPlayerPresencePayload snapshot;

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            snapshot = _detectionEnabled
                ? EvaluatePresenceLocked(runningApp)
                : new MusicPlayerPresencePayload(false, null);
            if (snapshot != _latest)
            {
                _latest = snapshot;
                changed = true;
            }
        }

        if (changed)
        {
            EmitPresence(snapshot);
        }
    }

    private MusicPlayerPresencePayload EvaluatePresenceLocked(string? runningApp)
    {
        if (!string.IsNullOrWhiteSpace(runningApp))
        {
            return new MusicPlayerPresencePayload(true, runningApp);
        }

        if (_hasActiveSmtcSession)
        {
            return new MusicPlayerPresencePayload(true, _smtcAppName);
        }

        return new MusicPlayerPresencePayload(false, null);
    }

    private static readonly string[] KnownMusicWindowKeywords =
    [
        "YouTube Music",
        "Spotify",
        "Apple Music",
        "SoundCloud",
        "TIDAL",
        "Deezer",
        "Amazon Music",
        "Qobuz",
    ];

    internal static string? MatchMusicWindowTitle(string? windowTitle)
    {
        if (string.IsNullOrWhiteSpace(windowTitle) ||
            windowTitle.Contains("MyPartner", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        for (int i = 0; i < KnownMusicWindowKeywords.Length; i++)
        {
            if (windowTitle.Contains(KnownMusicWindowKeywords[i], StringComparison.OrdinalIgnoreCase))
            {
                return KnownMusicWindowKeywords[i];
            }
        }

        return null;
    }

    private static string? FindRunningMusicPlayerName()
    {
        try
        {
            string? matched = null;
            nint snapshot = Win32Interop.CreateToolhelp32Snapshot(Win32Interop.TH32CS_SNAPPROCESS, 0);
            if (snapshot != 0 && snapshot != new nint(-1))
            {
                try
                {
                    var entry = new Win32Interop.PROCESSENTRY32W
                    {
                        dwSize = (uint)Marshal.SizeOf<Win32Interop.PROCESSENTRY32W>(),
                    };

                    if (Win32Interop.Process32FirstW(snapshot, ref entry))
                    {
                        do
                        {
                            if (IsKnownMusicPlayerProcess(entry.szExeFile))
                            {
                                matched = entry.szExeFile;
                                break;
                            }
                        }
                        while (Win32Interop.Process32NextW(snapshot, ref entry));
                    }
                }
                finally
                {
                    _ = Win32Interop.CloseHandle(snapshot);
                }
            }

            if (matched is not null)
            {
                return NormalizeDisplayName(matched);
            }

            char[] titleBuffer = new char[256];
            string? windowMatched = null;
            _ = Win32Interop.EnumWindows((hwnd, _) =>
            {
                if (!Win32Interop.IsWindowVisible(hwnd))
                {
                    return true;
                }

                int len = Win32Interop.GetWindowTextLengthW(hwnd);
                if (len <= 0 || len >= titleBuffer.Length)
                {
                    return true;
                }

                int copied = Win32Interop.GetWindowTextW(hwnd, titleBuffer, titleBuffer.Length);
                if (copied <= 0)
                {
                    return true;
                }

                string title = new(titleBuffer, 0, Math.Min(copied, titleBuffer.Length - 1));
                windowMatched = MatchMusicWindowTitle(title);
                return windowMatched is null;
            }, 0);

            return windowMatched;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return null;
        }
    }

    private static string? NormalizeDisplayName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string trimmed = raw.Trim();
        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^4]
            : trimmed;
    }

    private void EmitPresence(MusicPlayerPresencePayload payload)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _pushToIsland("media:playerPresence", payload);
            PresenceChanged?.Invoke(payload);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"MusicAppDetectorService push failed: {ex.Message}");
        }
    }

    public void Dispose()
    {
        Task? loopTask;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            loopTask = _loopTask;
            _loopTask = null;
        }

        _disposeCts.Cancel();
        if (loopTask is not null)
        {
            try
            {
                _ = loopTask.Wait(TimeSpan.FromMilliseconds(400));
            }
            catch (Exception ex) when (ex is AggregateException or OperationCanceledException or ObjectDisposedException)
            {
                // Ignore task wait errors during teardown.
            }
        }

        _disposeCts.Dispose();
    }
}
