using System.Diagnostics;

namespace MyPartner.Host.Services;

/// <summary>
/// Lightweight background detector monitoring whether a dedicated desktop music player
/// (Spotify, Apple Music, YouTube Music desktop, foobar2000, AIMP, VLC, etc.) or an active SMTC session
/// is open so the Island's subtle RGB halo can react gracefully even before playback starts.
/// </summary>
internal sealed class MusicAppDetectorService : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);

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

    public void SetHasActiveMediaSession(bool active, string? appName = null)
    {
        bool changed = false;
        MusicPlayerPresencePayload snapshot;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _hasActiveSmtcSession = active;
            _smtcAppName = active ? NormalizeDisplayName(appName) : null;
            snapshot = EvaluatePresenceLocked(FindRunningMusicPlayerName());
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
        string? runningApp = FindRunningMusicPlayerName();
        bool changed = false;
        MusicPlayerPresencePayload snapshot;

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            snapshot = EvaluatePresenceLocked(runningApp);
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
            Process[] processes = Process.GetProcesses();
            string? matched = null;
            string? windowMatched = null;
            try
            {
                for (int i = 0; i < processes.Length; i++)
                {
                    Process process = processes[i];
                    if (matched is null && IsKnownMusicPlayerProcess(process.ProcessName))
                    {
                        matched = process.ProcessName;
                        break;
                    }

                    if (windowMatched is null && process.MainWindowHandle != 0)
                    {
                        try
                        {
                            windowMatched = MatchMusicWindowTitle(process.MainWindowTitle);
                        }
                        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                        {
                            // Ignore exited or inaccessible processes during window title fallback.
                        }
                    }
                }
            }
            finally
            {
                for (int i = 0; i < processes.Length; i++)
                {
                    processes[i].Dispose();
                }
            }

            return NormalizeDisplayName(matched) ?? windowMatched;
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
