using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MyPartner.Core.Bridge;
using MyPartner.Core.Media;
using MyPartner.Core.Security;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace MyPartner.Host.Services;

/// <summary>
/// Monitors Windows SMTC media playback sessions, sanitizes album art strictly via <see cref="ImageSanitizer"/>,
/// extracts vibrant dominant accent colors, pushes <c>media:state</c> updates, and implements <see cref="IMediaControlService"/>.
/// </summary>
internal sealed class MediaSessionService : IMediaControlService, IDisposable
{
    internal const string DefaultAccentColor = "#38bdf8";
    private const int MaxThumbnailReadBytes = 5_242_880;
    private const int SanitizedArtMaxDimension = 256;

    private static readonly MediaStatePayload StoppedPayload = new(
        Status: "stopped",
        Title: string.Empty,
        Artist: string.Empty,
        AlbumTitle: string.Empty,
        AlbumArtDataUrl: null,
        AccentColor: null,
        PositionSec: 0,
        DurationSec: 0);

    private readonly Action<string, object> _pushToIsland;
    private readonly LyricsService? _lyricsService;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly SemaphoreSlim _playbackSignal = new(0, 1);
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly CancellationToken _lifeToken;
    private readonly object _stateLock = new();
    private readonly SessionAttachmentCoordinator<GlobalSystemMediaTransportControlsSession> _sessionCoordinator;

    private GlobalSystemMediaTransportControlsSessionManager? _sessionManager;

    private int _inFlightRefreshes;
    private bool _moduleEnabled = true;
    private volatile bool _disposed;
    private bool _started;
    private Task? _initTask;
    private Task? _progressLoopTask;

    private string _cachedArtKey = string.Empty;
    private string? _cachedArtHash;
    private string? _cachedArtDataUrl;
    private string? _cachedAccentColor;
    private string? _cachedSecondaryAccentColor;

    public event Action<MediaStatePayload>? MediaStateChanged;

    private MediaStatePayload _latestState = StoppedPayload;
    private TimeSpan _latestStartTime;
    private TimeSpan _latestEndTime;
    private TimeSpan _latestPosition;
    private DateTimeOffset _latestUpdatedTime;

    public MediaSessionService(Action<string, object> pushToIsland, LyricsService? lyricsService = null)
    {
        _pushToIsland = pushToIsland ?? throw new ArgumentNullException(nameof(pushToIsland));
        _lyricsService = lyricsService;
        _lifeToken = _disposeCts.Token;
        _sessionCoordinator = new SessionAttachmentCoordinator<GlobalSystemMediaTransportControlsSession>(
            attachHandlers: AttachSessionHandlers,
            detachHandlers: DetachSessionHandlers);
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
            _initTask = InitializeAndRunAsync(_lifeToken);
        }
    }

    public void UpdateSettings(HostSettingsSnapshot settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        bool shouldEmitStopped = false;
        bool shouldRefresh = false;

        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            bool prev = _moduleEnabled;
            _moduleEnabled = settings.ModuleMediaEnabled;
            if (prev && !_moduleEnabled)
            {
                _latestState = StoppedPayload;
                shouldEmitStopped = true;
            }
            else if (!prev && _moduleEnabled)
            {
                shouldRefresh = true;
            }
        }

        if (shouldEmitStopped)
        {
            SafePushMediaState(StoppedPayload);
            _lyricsService?.Clear();
        }
        else if (shouldRefresh && _started)
        {
            _ = RefreshCurrentSessionAsync(recheckSession: true, forceReloadArtwork: true, _lifeToken);
        }
    }

    public void PublishCurrentState()
    {
        MediaStatePayload snapshot;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            snapshot = _moduleEnabled ? BuildLiveSnapshotLocked(DateTimeOffset.UtcNow) : StoppedPayload;
        }

        SafePushMediaState(snapshot);
    }

    public async Task PlayPauseAsync(CancellationToken cancellationToken = default)
    {
        GlobalSystemMediaTransportControlsSession? session = GetActiveSessionSnapshot();
        if (session is null)
        {
            return;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            GlobalSystemMediaTransportControlsSessionPlaybackInfo playback = session.GetPlaybackInfo();
            bool toggled = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                ? await session.TryPauseAsync().AsTask(cancellationToken).ConfigureAwait(false)
                : await session.TryPlayAsync().AsTask(cancellationToken).ConfigureAwait(false);

            if (!toggled)
            {
                toggled = await session.TryTogglePlayPauseAsync().AsTask(cancellationToken).ConfigureAwait(false);
            }

            if (toggled)
            {
                _ = RefreshCurrentSessionAsync(recheckSession: false, forceReloadArtwork: false, _lifeToken);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (IsExpectedWinRtException(ex))
        {
            System.Diagnostics.Debug.WriteLine($"SMTC PlayPause failed: {ex.Message}");
        }
    }

    public async Task NextAsync(CancellationToken cancellationToken = default)
    {
        GlobalSystemMediaTransportControlsSession? session = GetActiveSessionSnapshot();
        if (session is null)
        {
            return;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool skipped = await session.TrySkipNextAsync().AsTask(cancellationToken).ConfigureAwait(false);
            if (skipped)
            {
                _ = RefreshCurrentSessionAsync(recheckSession: false, forceReloadArtwork: false, _lifeToken);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (IsExpectedWinRtException(ex))
        {
            System.Diagnostics.Debug.WriteLine($"SMTC Next failed: {ex.Message}");
        }
    }

    public async Task PreviousAsync(CancellationToken cancellationToken = default)
    {
        GlobalSystemMediaTransportControlsSession? session = GetActiveSessionSnapshot();
        if (session is null)
        {
            return;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool skipped = await session.TrySkipPreviousAsync().AsTask(cancellationToken).ConfigureAwait(false);
            if (skipped)
            {
                _ = RefreshCurrentSessionAsync(recheckSession: false, forceReloadArtwork: false, _lifeToken);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (IsExpectedWinRtException(ex))
        {
            System.Diagnostics.Debug.WriteLine($"SMTC Previous failed: {ex.Message}");
        }
    }

    public async Task SeekAsync(double positionSeconds, CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(positionSeconds) || positionSeconds < 0)
        {
            return;
        }

        GlobalSystemMediaTransportControlsSession? session = GetActiveSessionSnapshot();
        if (session is null)
        {
            return;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            GlobalSystemMediaTransportControlsSessionTimelineProperties timeline = session.GetTimelineProperties();
            TimeSpan start = timeline.StartTime;
            TimeSpan end = timeline.EndTime;
            TimeSpan target = start + TimeSpan.FromSeconds(positionSeconds);
            if (end > start && target > end)
            {
                target = end;
            }

            _ = await session.TryChangePlaybackPositionAsync(target.Ticks).AsTask(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (IsExpectedWinRtException(ex))
        {
            System.Diagnostics.Debug.WriteLine($"SMTC Seek failed: {ex.Message}");
        }
    }

    internal static string MapPlaybackStatus(
        GlobalSystemMediaTransportControlsSessionPlaybackStatus status,
        string? previousStatus = null) =>
        status switch
        {
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => "playing",
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => "paused",
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing =>
                previousStatus is "playing" or "paused" ? previousStatus : "paused",
            _ => "stopped",
        };

    internal static (double PositionSec, double DurationSec) ComputeTimelineSeconds(
        TimeSpan startTime,
        TimeSpan endTime,
        TimeSpan position,
        DateTimeOffset lastUpdatedTime,
        string status,
        DateTimeOffset now)
    {
        if (endTime <= startTime)
        {
            return (0.0, 0.0);
        }

        double durationSec = Math.Max(0.0, (endTime - startTime).TotalSeconds);
        double rawPositionSec = Math.Max(0.0, (position - startTime).TotalSeconds);

        if (string.Equals(status, "playing", StringComparison.Ordinal) &&
            lastUpdatedTime != default &&
            now > lastUpdatedTime)
        {
            rawPositionSec += (now - lastUpdatedTime).TotalSeconds;
        }

        double clampedPosition = durationSec > 0
            ? Math.Clamp(rawPositionSec, 0.0, durationSec)
            : Math.Max(0.0, rawPositionSec);

        return (Math.Round(clampedPosition, 2), Math.Round(durationSec, 2));
    }

    internal static (string? AlbumArtDataUrl, string AccentColor) BuildAlbumArtResult(byte[]? rawImageBytes)
    {
        (string? dataUrl, string primary, _) = BuildAlbumArtPaletteResult(rawImageBytes);
        return (dataUrl, primary);
    }

    internal static (string? AlbumArtDataUrl, string AccentColor, string SecondaryAccentColor) BuildAlbumArtPaletteResult(byte[]? rawImageBytes)
    {
        byte[]? sanitizedPng = ImageSanitizer.SanitizeToPng(
            rawImageBytes,
            maxWidth: SanitizedArtMaxDimension,
            maxHeight: SanitizedArtMaxDimension);

        if (sanitizedPng is null || sanitizedPng.Length == 0)
        {
            return (null, DefaultAccentColor, SynthesizeHarmoniousSecondaryHex(DefaultAccentColor));
        }

        string dataUrl = $"data:image/png;base64,{Convert.ToBase64String(sanitizedPng)}";
        (string primary, string secondary) = ExtractAlbumArtPalette(sanitizedPng, DefaultAccentColor);
        return (dataUrl, primary, secondary);
    }

    internal static string ExtractDominantAccentHex(byte[]? pngBytes, string fallback = DefaultAccentColor) =>
        ExtractAlbumArtPalette(pngBytes, fallback).Primary;

    internal static (string Primary, string Secondary) ExtractAlbumArtPalette(byte[]? pngBytes, string fallback = DefaultAccentColor)
    {
        if (pngBytes is null || pngBytes.Length == 0)
        {
            return (fallback, SynthesizeHarmoniousSecondaryHex(fallback));
        }

        try
        {
            using var ms = new MemoryStream(pngBytes, writable: false);
            BitmapDecoder decoder = BitmapDecoder.Create(
                ms,
                BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.OnLoad);

            if (decoder.Frames.Count == 0)
            {
                return (fallback, SynthesizeHarmoniousSecondaryHex(fallback));
            }

            BitmapSource frame = decoder.Frames[0];
            int width = frame.PixelWidth;
            int height = frame.PixelHeight;
            if (width <= 0 || height <= 0)
            {
                return (fallback, SynthesizeHarmoniousSecondaryHex(fallback));
            }

            BitmapSource bgra = frame.Format == PixelFormats.Bgra32
                ? frame
                : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);

            int stepX = Math.Max(1, width / 32);
            int stepY = Math.Max(1, height / 32);
            int stride = width * 4;
            byte[] rowBuffer = new byte[stride];

            var vibrantBuckets = new Dictionary<int, ColorBucket>();
            var neutralBuckets = new Dictionary<int, ColorBucket>();

            for (int y = 0; y < height; y += stepY)
            {
                bgra.CopyPixels(new System.Windows.Int32Rect(0, y, width, 1), rowBuffer, stride, 0);
                for (int x = 0; x < width; x += stepX)
                {
                    int offset = x * 4;
                    byte b = rowBuffer[offset];
                    byte g = rowBuffer[offset + 1];
                    byte r = rowBuffer[offset + 2];
                    byte a = rowBuffer[offset + 3];

                    if (a < 128)
                    {
                        continue;
                    }

                    byte max = Math.Max(r, Math.Max(g, b));
                    byte min = Math.Min(r, Math.Min(g, b));
                    if (max < 35 || min > 230)
                    {
                        continue;
                    }

                    int chroma = max - min;
                    int key = ((r >> 4) << 8) | ((g >> 4) << 4) | (b >> 4);
                    double weight = 1.0 + ((chroma / 255.0) * 3.0);

                    Dictionary<int, ColorBucket> targetDict = chroma >= 18 ? vibrantBuckets : neutralBuckets;
                    if (!targetDict.TryGetValue(key, out ColorBucket bucket))
                    {
                        bucket = new ColorBucket();
                    }

                    bucket.WeightSum += weight;
                    bucket.RSum += r * weight;
                    bucket.GSum += g * weight;
                    bucket.BSum += b * weight;
                    targetDict[key] = bucket;
                }
            }

            Dictionary<int, ColorBucket> chosenPool = vibrantBuckets.Count > 0 ? vibrantBuckets : neutralBuckets;
            if (chosenPool.Count == 0)
            {
                return (fallback, SynthesizeHarmoniousSecondaryHex(fallback));
            }

            List<(string Hex, byte R, byte G, byte B, double Weight)> ranked = new(chosenPool.Count);
            foreach (ColorBucket bucket in chosenPool.Values)
            {
                if (bucket.WeightSum <= 0)
                {
                    continue;
                }

                byte outR = (byte)Math.Clamp((int)Math.Round(bucket.RSum / bucket.WeightSum), 0, 255);
                byte outG = (byte)Math.Clamp((int)Math.Round(bucket.GSum / bucket.WeightSum), 0, 255);
                byte outB = (byte)Math.Clamp((int)Math.Round(bucket.BSum / bucket.WeightSum), 0, 255);
                ranked.Add(($"#{outR:x2}{outG:x2}{outB:x2}", outR, outG, outB, bucket.WeightSum));
            }

            if (ranked.Count == 0)
            {
                return (fallback, SynthesizeHarmoniousSecondaryHex(fallback));
            }

            ranked.Sort(static (a, b) => b.Weight.CompareTo(a.Weight));
            var primary = ranked[0];
            string? secondaryHex = null;

            for (int i = 1; i < ranked.Count; i++)
            {
                var candidate = ranked[i];
                int dr = primary.R - candidate.R;
                int dg = primary.G - candidate.G;
                int db = primary.B - candidate.B;
                if ((dr * dr) + (dg * dg) + (db * db) >= 65 * 65)
                {
                    secondaryHex = candidate.Hex;
                    break;
                }
            }

            secondaryHex ??= SynthesizeHarmoniousSecondaryHex(primary.Hex);
            return (primary.Hex, secondaryHex);
        }
        catch (Exception ex) when (ex is NotSupportedException
                                      or FileFormatException
                                      or InvalidOperationException
                                      or IOException
                                      or COMException
                                      or NullReferenceException
                                      or ArgumentException)
        {
            return (fallback, SynthesizeHarmoniousSecondaryHex(fallback));
        }
    }

    internal static string SynthesizeHarmoniousSecondaryHex(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || hex.Length != 7 || hex[0] != '#' ||
            !byte.TryParse(hex.AsSpan(1, 2), System.Globalization.NumberStyles.HexNumber, null, out byte rb) ||
            !byte.TryParse(hex.AsSpan(3, 2), System.Globalization.NumberStyles.HexNumber, null, out byte gb) ||
            !byte.TryParse(hex.AsSpan(5, 2), System.Globalization.NumberStyles.HexNumber, null, out byte bb))
        {
            return "#a78bfa";
        }

        double r = rb / 255.0;
        double g = gb / 255.0;
        double b = bb / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;
        double l = Math.Clamp((max + min) / 2.0, 0.42, 0.68);
        double s = delta == 0 ? 0.62 : Math.Clamp(delta / (1 - Math.Abs(max + min - 1)), 0.50, 0.90);
        double h = 0;
        if (delta > 0)
        {
            if (max == r) h = 60 * (((g - b) / delta) % 6);
            else if (max == g) h = 60 * (((b - r) / delta) + 2);
            else h = 60 * (((r - g) / delta) + 4);
        }

        h = ((h + 38.0) % 360.0 + 360.0) % 360.0;
        double c = (1 - Math.Abs(2 * l - 1)) * s;
        double x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
        double m = l - c / 2.0;
        (double rp, double gp, double bp) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };

        byte outR = (byte)Math.Clamp((int)Math.Round((rp + m) * 255), 0, 255);
        byte outG = (byte)Math.Clamp((int)Math.Round((gp + m) * 255), 0, 255);
        byte outB = (byte)Math.Clamp((int)Math.Round((bp + m) * 255), 0, 255);
        return $"#{outR:x2}{outG:x2}{outB:x2}";
    }

    private async Task InitializeAndRunAsync(CancellationToken cancellationToken)
    {
        try
        {
            GlobalSystemMediaTransportControlsSessionManager manager =
                await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(cancellationToken).ConfigureAwait(false);

            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            manager.CurrentSessionChanged += OnCurrentSessionChanged;
            manager.SessionsChanged += OnSessionsChanged;

            bool registered = false;
            lock (_stateLock)
            {
                if (!_disposed)
                {
                    _sessionManager = manager;
                    registered = true;
                }
            }

            if (!registered)
            {
                manager.CurrentSessionChanged -= OnCurrentSessionChanged;
                manager.SessionsChanged -= OnSessionsChanged;
                return;
            }

            await RefreshCurrentSessionAsync(recheckSession: true, forceReloadArtwork: true, cancellationToken).ConfigureAwait(false);

            _progressLoopTask = RunProgressLoopAsync(cancellationToken);
            await _progressLoopTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"MediaSessionService initialization failed: {ex.Message}");
        }
    }

    private async Task RunProgressLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        while (!cancellationToken.IsCancellationRequested)
        {
            bool activelyPlaying;
            lock (_stateLock)
            {
                if (_disposed)
                {
                    break;
                }

                activelyPlaying = _moduleEnabled &&
                                  string.Equals(_latestState.Status, "playing", StringComparison.Ordinal) &&
                                  _latestState.DurationSec > 0;
            }

            if (!activelyPlaying)
            {
                // Zero periodic wakeups while idle, paused, stopped, or module disabled.
                await _playbackSignal.WaitAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (!await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                break;
            }

            MediaStatePayload? tickPayload = null;
            lock (_stateLock)
            {
                if (_disposed)
                {
                    break;
                }

                if (_moduleEnabled &&
                    string.Equals(_latestState.Status, "playing", StringComparison.Ordinal) &&
                    _latestState.DurationSec > 0)
                {
                    MediaStatePayload updated = BuildLiveSnapshotLocked(DateTimeOffset.UtcNow);
                    if (Math.Abs(updated.PositionSec - _latestState.PositionSec) >= 0.45)
                    {
                        _latestState = updated;
                        tickPayload = updated;
                    }
                }
            }

            if (tickPayload is not null)
            {
                SafePushMediaState(tickPayload);
            }
        }
    }

    private void SignalPlaybackActive()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            if (_playbackSignal.CurrentCount == 0)
            {
                _ = _playbackSignal.Release();
            }
        }
        catch (Exception ex) when (ex is SemaphoreFullException or ObjectDisposedException)
        {
            // Ignore benign concurrent signal or shutdown races.
        }
    }

    private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        _ = RefreshCurrentSessionAsync(recheckSession: true, forceReloadArtwork: true, _lifeToken);
    }

    private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        _ = RefreshCurrentSessionAsync(recheckSession: true, forceReloadArtwork: false, _lifeToken);
    }

    private void OnSessionMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
    {
        if (_disposed || !ReferenceEquals(sender, _sessionCoordinator.Current))
        {
            return;
        }

        _ = RefreshCurrentSessionAsync(recheckSession: false, forceReloadArtwork: true, _lifeToken);
    }

    private void OnSessionPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args)
    {
        if (_disposed || !ReferenceEquals(sender, _sessionCoordinator.Current))
        {
            return;
        }

        _ = RefreshCurrentSessionAsync(recheckSession: false, forceReloadArtwork: false, _lifeToken);
    }

    private void OnSessionTimelinePropertiesChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args)
    {
        if (_disposed || !ReferenceEquals(sender, _sessionCoordinator.Current))
        {
            return;
        }

        _ = RefreshCurrentSessionAsync(recheckSession: false, forceReloadArtwork: false, _lifeToken);
    }

    internal async Task RefreshCurrentSessionAsync(
        bool recheckSession,
        bool forceReloadArtwork,
        CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _inFlightRefreshes);
        bool gateAcquired = false;
        try
        {
            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            await _refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            gateAcquired = true;

            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            bool switchedSession = false;
            if (recheckSession)
            {
                GlobalSystemMediaTransportControlsSessionManager? manager;
                lock (_stateLock)
                {
                    manager = _disposed ? null : _sessionManager;
                }

                if (manager is not null)
                {
                    GlobalSystemMediaTransportControlsSession? resolved = ResolveActiveSession(manager);
                    switchedSession = _sessionCoordinator.AttachOrReplace(resolved);
                }
            }

            GlobalSystemMediaTransportControlsSession? session = GetActiveSessionSnapshot();
            bool enabled;
            lock (_stateLock)
            {
                enabled = _moduleEnabled;
            }

            if (!enabled || session is null)
            {
                MediaStatePayload? emitStopped = null;
                lock (_stateLock)
                {
                    if (_latestState != StoppedPayload)
                    {
                        _latestState = StoppedPayload;
                        _latestStartTime = TimeSpan.Zero;
                        _latestEndTime = TimeSpan.Zero;
                        _latestPosition = TimeSpan.Zero;
                        _latestUpdatedTime = default;
                        emitStopped = StoppedPayload;
                    }
                }

                if (emitStopped is not null)
                {
                    SafePushMediaState(emitStopped);
                    _lyricsService?.Clear();
                }

                return;
            }

            GlobalSystemMediaTransportControlsSessionPlaybackInfo playbackInfo = session.GetPlaybackInfo();
            string previousStatus;
            lock (_stateLock)
            {
                previousStatus = _latestState.Status;
            }

            string status = MapPlaybackStatus(playbackInfo.PlaybackStatus, previousStatus);

            GlobalSystemMediaTransportControlsSessionMediaProperties? props = null;
            try
            {
                props = await session.TryGetMediaPropertiesAsync().AsTask(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsExpectedWinRtException(ex))
            {
                // Some apps briefly reject TryGetMediaPropertiesAsync during track transitions.
            }

            GlobalSystemMediaTransportControlsSessionTimelineProperties timeline = session.GetTimelineProperties();

            string title = props?.Title?.Trim() ?? string.Empty;
            string artist = props?.Artist?.Trim() ?? string.Empty;
            string albumTitle = props?.AlbumTitle?.Trim() ?? string.Empty;
            string trackKey = $"{session.SourceAppUserModelId}|{title}|{artist}|{albumTitle}";

            string? artDataUrl;
            string? accentColor;
            string? secondaryAccentColor;
            bool needsThumbnailRead;
            lock (_stateLock)
            {
                needsThumbnailRead = forceReloadArtwork || switchedSession || !string.Equals(_cachedArtKey, trackKey, StringComparison.Ordinal);
                artDataUrl = _cachedArtDataUrl;
                accentColor = _cachedAccentColor;
                secondaryAccentColor = _cachedSecondaryAccentColor;
            }

            if (needsThumbnailRead)
            {
                byte[]? rawThumb = await ReadThumbnailBytesAsync(props?.Thumbnail, cancellationToken).ConfigureAwait(false);
                if (rawThumb is null)
                {
                    artDataUrl = null;
                    accentColor = DefaultAccentColor;
                    secondaryAccentColor = SynthesizeHarmoniousSecondaryHex(DefaultAccentColor);
                    lock (_stateLock)
                    {
                        _cachedArtKey = trackKey;
                        _cachedArtHash = null;
                        _cachedArtDataUrl = null;
                        _cachedAccentColor = DefaultAccentColor;
                        _cachedSecondaryAccentColor = secondaryAccentColor;
                    }
                }
                else
                {
                    string hash = Convert.ToHexString(SHA256.HashData(rawThumb));
                    bool sameArtwork;
                    lock (_stateLock)
                    {
                        sameArtwork = string.Equals(_cachedArtHash, hash, StringComparison.Ordinal) && _cachedArtDataUrl is not null;
                        if (sameArtwork)
                        {
                            artDataUrl = _cachedArtDataUrl;
                            accentColor = _cachedAccentColor;
                            secondaryAccentColor = _cachedSecondaryAccentColor;
                            _cachedArtKey = trackKey;
                        }
                    }

                    if (!sameArtwork)
                    {
                        (artDataUrl, accentColor, secondaryAccentColor) = BuildAlbumArtPaletteResult(rawThumb);
                        lock (_stateLock)
                        {
                            _cachedArtKey = trackKey;
                            _cachedArtHash = hash;
                            _cachedArtDataUrl = artDataUrl;
                            _cachedAccentColor = accentColor;
                            _cachedSecondaryAccentColor = secondaryAccentColor;
                        }
                    }
                }
            }

            (double posSec, double durSec) = ComputeTimelineSeconds(
                timeline.StartTime,
                timeline.EndTime,
                timeline.Position,
                timeline.LastUpdatedTime,
                status,
                DateTimeOffset.UtcNow);

            MediaPlaybackKind playbackKind = props?.PlaybackType switch
            {
                MediaPlaybackType.Music => MediaPlaybackKind.Music,
                MediaPlaybackType.Video => MediaPlaybackKind.Video,
                MediaPlaybackType.Image => MediaPlaybackKind.Image,
                _ => MediaPlaybackKind.Unknown,
            };
            bool isMusic = MediaContentClassifier.IsMusicForLyrics(
                session.SourceAppUserModelId,
                playbackKind,
                title,
                artist,
                albumTitle,
                durSec);

            var nextPayload = new MediaStatePayload(
                Status: status,
                Title: title,
                Artist: artist,
                AlbumTitle: albumTitle,
                AlbumArtDataUrl: artDataUrl,
                AccentColor: accentColor ?? DefaultAccentColor,
                PositionSec: posSec,
                DurationSec: durSec,
                IsMusic: isMusic,
                SecondaryAccentColor: secondaryAccentColor ?? SynthesizeHarmoniousSecondaryHex(accentColor ?? DefaultAccentColor));

            bool shouldEmit;
            bool shouldSignalPlayback;
            lock (_stateLock)
            {
                _latestStartTime = timeline.StartTime;
                _latestEndTime = timeline.EndTime;
                _latestPosition = timeline.Position;
                _latestUpdatedTime = timeline.LastUpdatedTime;

                shouldEmit = _moduleEnabled && nextPayload != _latestState;
                if (shouldEmit)
                {
                    _latestState = nextPayload;
                }

                shouldSignalPlayback = _moduleEnabled &&
                                       string.Equals(nextPayload.Status, "playing", StringComparison.Ordinal) &&
                                       nextPayload.DurationSec > 0;
            }

            if (shouldSignalPlayback)
            {
                SignalPlaybackActive();
            }

            if (shouldEmit)
            {
                SafePushMediaState(nextPayload);
            }

            if (_moduleEnabled && isMusic && !string.IsNullOrWhiteSpace(title))
            {
                _lyricsService?.RequestLyricsForTrack(trackKey, title, artist, albumTitle, durSec);
            }
            else
            {
                _lyricsService?.Clear();
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown or cancellation.
        }
        catch (ObjectDisposedException)
        {
            // Disposed concurrently during shutdown.
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"MediaSessionService refresh failed: {ex.Message}");
        }
        finally
        {
            if (gateAcquired)
            {
                try
                {
                    _refreshGate.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Gate disposed during shutdown.
                }
            }

            _ = Interlocked.Decrement(ref _inFlightRefreshes);
        }
    }

    private MediaStatePayload BuildLiveSnapshotLocked(DateTimeOffset now)
    {
        if (_latestState == StoppedPayload)
        {
            return StoppedPayload;
        }

        if (!string.Equals(_latestState.Status, "playing", StringComparison.Ordinal))
        {
            return _latestState;
        }

        (double posSec, double durSec) = ComputeTimelineSeconds(
            _latestStartTime,
            _latestEndTime,
            _latestPosition,
            _latestUpdatedTime,
            _latestState.Status,
            now);

        return _latestState with { PositionSec = posSec, DurationSec = durSec };
    }

    private void AttachSessionHandlers(GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            session.MediaPropertiesChanged += OnSessionMediaPropertiesChanged;
            session.PlaybackInfoChanged += OnSessionPlaybackInfoChanged;
            session.TimelinePropertiesChanged += OnSessionTimelinePropertiesChanged;
        }
        catch (Exception ex) when (IsExpectedWinRtException(ex))
        {
            System.Diagnostics.Debug.WriteLine($"SMTC session subscribe failed: {ex.Message}");
        }
    }

    private void DetachSessionHandlers(GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            session.MediaPropertiesChanged -= OnSessionMediaPropertiesChanged;
            session.PlaybackInfoChanged -= OnSessionPlaybackInfoChanged;
            session.TimelinePropertiesChanged -= OnSessionTimelinePropertiesChanged;
        }
        catch (Exception ex) when (IsExpectedWinRtException(ex))
        {
            // Session may have already closed.
        }
    }

    private GlobalSystemMediaTransportControlsSession? GetActiveSessionSnapshot()
    {
        return _disposed ? null : _sessionCoordinator.Current;
    }

    private static GlobalSystemMediaTransportControlsSession? ResolveActiveSession(
        GlobalSystemMediaTransportControlsSessionManager manager)
    {
        GlobalSystemMediaTransportControlsSession? current = manager.GetCurrentSession();
        if (current is not null &&
            current.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
        {
            return current;
        }

        IReadOnlyList<GlobalSystemMediaTransportControlsSession>? sessions = manager.GetSessions();
        if (sessions is null || sessions.Count == 0)
        {
            return current;
        }

        for (int i = 0; i < sessions.Count; i++)
        {
            if (sessions[i].GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
            {
                return sessions[i];
            }
        }

        return current ?? sessions[0];
    }

    private static async Task<byte[]?> ReadThumbnailBytesAsync(
        IRandomAccessStreamReference? thumbnailRef,
        CancellationToken cancellationToken)
    {
        if (thumbnailRef is null)
        {
            return null;
        }

        try
        {
            using IRandomAccessStreamWithContentType stream =
                await thumbnailRef.OpenReadAsync().AsTask(cancellationToken).ConfigureAwait(false);
            if (stream.Size == 0 || stream.Size > MaxThumbnailReadBytes)
            {
                return null;
            }

            using Stream netStream = stream.AsStreamForRead();
            using var ms = new MemoryStream((int)Math.Min(stream.Size, MaxThumbnailReadBytes));
            byte[] buffer = new byte[16_384];
            int totalRead = 0;

            while (true)
            {
                int read = await netStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                totalRead += read;
                if (totalRead > MaxThumbnailReadBytes)
                {
                    return null;
                }

                ms.Write(buffer, 0, read);
            }

            return ms.ToArray();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (IsExpectedWinRtException(ex) || ex is IOException or NotSupportedException)
        {
            return null;
        }
    }

    private void SafePushMediaState(MediaStatePayload payload)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _pushToIsland("media:state", payload);
            MediaStateChanged?.Invoke(payload);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"MediaSessionService push failed: {ex.Message}");
        }
    }

    private static bool IsExpectedWinRtException(Exception ex) =>
        ex is COMException or InvalidOperationException or UnauthorizedAccessException or ObjectDisposedException or ArgumentException;

    public void Dispose()
    {
        GlobalSystemMediaTransportControlsSessionManager? manager;
        Task? initTask;

        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            manager = _sessionManager;
            _sessionManager = null;
            initTask = _initTask;
        }

        _disposeCts.Cancel();
        _sessionCoordinator.DetachAllAndDispose();

        if (manager is not null)
        {
            try
            {
                manager.CurrentSessionChanged -= OnCurrentSessionChanged;
                manager.SessionsChanged -= OnSessionsChanged;
            }
            catch (Exception ex) when (IsExpectedWinRtException(ex))
            {
                // Ignore manager teardown exceptions.
            }
        }

        bool initCompleted = WaitTaskCompleted(initTask, TimeSpan.FromMilliseconds(500));
        bool loopCompleted = WaitTaskCompleted(Volatile.Read(ref _progressLoopTask), TimeSpan.FromMilliseconds(500));
        bool refreshesDrained = SpinWait.SpinUntil(() => Volatile.Read(ref _inFlightRefreshes) == 0, TimeSpan.FromMilliseconds(500));
        if (initCompleted && loopCompleted && refreshesDrained)
        {
            _disposeCts.Dispose();
            _refreshGate.Dispose();
            _playbackSignal.Dispose();
        }
    }

    private static bool WaitTaskCompleted(Task? task, TimeSpan timeout)
    {
        if (task is null)
        {
            return true;
        }

        try
        {
            return task.Wait(timeout);
        }
        catch (Exception ex) when (ex is AggregateException or OperationCanceledException or ObjectDisposedException)
        {
            return true;
        }
    }

    internal sealed class SessionAttachmentCoordinator<TSession> where TSession : class
    {
        private readonly object _lock = new();
        private readonly Action<TSession> _attachHandlers;
        private readonly Action<TSession> _detachHandlers;
        private TSession? _current;
        private bool _disposed;

        public SessionAttachmentCoordinator(Action<TSession> attachHandlers, Action<TSession> detachHandlers)
        {
            _attachHandlers = attachHandlers ?? throw new ArgumentNullException(nameof(attachHandlers));
            _detachHandlers = detachHandlers ?? throw new ArgumentNullException(nameof(detachHandlers));
        }

        public TSession? Current
        {
            get
            {
                lock (_lock)
                {
                    return _disposed ? null : _current;
                }
            }
        }

        public bool AttachOrReplace(TSession? nextSession)
        {
            lock (_lock)
            {
                if (_disposed || ReferenceEquals(_current, nextSession))
                {
                    return false;
                }

                TSession? previous = _current;
                _current = nextSession;

                if (previous is not null)
                {
                    _detachHandlers(previous);
                }

                if (nextSession is not null && !_disposed)
                {
                    _attachHandlers(nextSession);
                }

                return true;
            }
        }

        public void DetachAllAndDispose()
        {
            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                TSession? previous = _current;
                _current = null;
                if (previous is not null)
                {
                    _detachHandlers(previous);
                }
            }
        }
    }

    private struct ColorBucket
    {
        public double WeightSum;
        public double RSum;
        public double GSum;
        public double BSum;
    }
}
