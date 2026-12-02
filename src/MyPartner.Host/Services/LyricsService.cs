using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MyPartner.Core.Media;

namespace MyPartner.Host.Services;

/// <summary>
/// Fetches and caches synced (.lrc) and plain lyrics with an offline-first disk/memory cache
/// and zero-credit LRCLIB lookup fallback.
/// </summary>
internal sealed partial class LyricsService : IDisposable
{
    private const long MaxResponseBytes = 1_048_576;
    private const int MaxMemoryCacheEntries = 64;

    [GeneratedRegex(@"\s*[\(\[](?:(?:feat\.?|ft\.?|with)\b[^)\]]*|official\s+(?:music\s+)?video[^)\]]*|official\s+audio[^)\]]*|lyric\s+video[^)\]]*|audio|lyrics?|remaster(?:ed)?[^)\]]*|deluxe[^)\]]*|live[^)\]]*)[\)\]]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TitleParenTagRegex();

    [GeneratedRegex(@"\s+-\s+(?:remaster(?:ed)?.*|radio\s+edit|single\s+version|acoustic.*|live.*|mono.*|stereo.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TitleDashSuffixRegex();

    [GeneratedRegex(@"\s+(?:feat\.?|ft\.?)\s+.*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArtistFeatRegex();

    private static readonly JsonSerializerOptions CacheJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _diskCacheDir;
    private readonly string _localLrcDir;
    private readonly Action<string, object> _pushToIsland;
    private readonly HttpClient _httpClient;
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly object _lookupLock = new();
    private readonly ConcurrentDictionary<string, CachedLyricsEntry> _memoryCache = new(StringComparer.Ordinal);

    private CancellationTokenSource? _activeLookupCts;
    private string _currentTrackKey = string.Empty;
    private MediaLyricsPayload _latestPayload = new(string.Empty, "none", false, [], "none");
    private bool _enabled = true;
    private volatile bool _disposed;

    public LyricsService(
        string cacheRootDir,
        Action<string, object> pushToIsland,
        HttpMessageHandler? httpHandler = null)
    {
        if (string.IsNullOrWhiteSpace(cacheRootDir))
        {
            throw new ArgumentException("Cache root directory is required.", nameof(cacheRootDir));
        }

        _pushToIsland = pushToIsland ?? throw new ArgumentNullException(nameof(pushToIsland));
        _diskCacheDir = Path.Combine(Path.GetFullPath(cacheRootDir), "lyrics_cache");
        _localLrcDir = Path.Combine(Path.GetFullPath(cacheRootDir), "lyrics");
        Directory.CreateDirectory(_diskCacheDir);
        Directory.CreateDirectory(_localLrcDir);

        _httpClient = httpHandler is not null
            ? new HttpClient(httpHandler, disposeHandler: true)
            : new HttpClient(CreateIpv4PreferredHandler(), disposeHandler: true);
        _httpClient.Timeout = TimeSpan.FromSeconds(10);
        _httpClient.MaxResponseContentBufferSize = MaxResponseBytes;
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("MyPartner/1.0 (https://github.com/XZERO-0509/MyPartner)");
    }

    private static SocketsHttpHandler CreateIpv4PreferredHandler() => new()
    {
        ConnectTimeout = TimeSpan.FromSeconds(5),
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
        ConnectCallback = async (context, cancellationToken) =>
        {
            IPAddress[] addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken)
                .ConfigureAwait(false);
            IPAddress[] ordered = addresses
                .OrderBy(static a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
                .ToArray();

            Exception? lastException = null;
            foreach (IPAddress address in ordered)
            {
                var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
                {
                    NoDelay = true,
                };
                try
                {
                    await socket.ConnectAsync(address, context.DnsEndPoint.Port, cancellationToken)
                        .ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch (Exception ex) when (ex is SocketException or OperationCanceledException)
                {
                    socket.Dispose();
                    lastException = ex;
                    if (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                }
            }

            throw lastException ?? new HttpRequestException($"Unable to connect to {context.DnsEndPoint.Host}.");
        },
    };

    public void UpdateSettings(HostSettingsSnapshot settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        bool nextEnabled = settings.ModuleMediaEnabled && settings.LyricsEnabled;
        bool turnedOff = false;

        lock (_lookupLock)
        {
            if (_disposed)
            {
                return;
            }

            if (_enabled && !nextEnabled)
            {
                turnedOff = true;
                CancelActiveLookupLocked();
                _currentTrackKey = string.Empty;
                _latestPayload = new MediaLyricsPayload(string.Empty, "none", false, [], "none");
            }

            _enabled = nextEnabled;
        }

        if (turnedOff)
        {
            SafePush(_latestPayload);
        }
    }

    public void PublishCurrentState()
    {
        MediaLyricsPayload snapshot;
        lock (_lookupLock)
        {
            if (_disposed)
            {
                return;
            }

            snapshot = _enabled
                ? _latestPayload
                : new MediaLyricsPayload(string.Empty, "none", false, [], "none");
        }

        SafePush(snapshot);
    }

    public void Clear()
    {
        lock (_lookupLock)
        {
            if (_disposed)
            {
                return;
            }

            if (_latestPayload.Status == "none" && string.IsNullOrEmpty(_currentTrackKey))
            {
                return;
            }

            CancelActiveLookupLocked();
            _currentTrackKey = string.Empty;
            _latestPayload = new MediaLyricsPayload(string.Empty, "none", false, [], "none");
        }

        SafePush(_latestPayload);
    }

    public void RequestLyricsForTrack(
        string trackKey,
        string title,
        string artist,
        string albumTitle,
        double durationSec)
    {
        if (string.IsNullOrWhiteSpace(trackKey) || string.IsNullOrWhiteSpace(title))
        {
            Clear();
            return;
        }

        CancellationToken lookupToken;
        lock (_lookupLock)
        {
            if (_disposed || !_enabled)
            {
                return;
            }

            if (string.Equals(_currentTrackKey, trackKey, StringComparison.Ordinal) &&
                _latestPayload.Status is "ready" or "loading" or "notFound")
            {
                return;
            }

            _currentTrackKey = trackKey;
            CancelActiveLookupLocked();
            _activeLookupCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token);
            lookupToken = _activeLookupCts.Token;
        }

        _ = ResolveLyricsAsync(trackKey, title.Trim(), artist.Trim(), albumTitle.Trim(), durationSec, lookupToken);
    }

    internal async Task ResolveLyricsAsync(
        string trackKey,
        string title,
        string artist,
        string albumTitle,
        double durationSec,
        CancellationToken cancellationToken)
    {
        try
        {
            string cleanTitle = NormalizeTitle(title);
            string cleanArtist = NormalizePrimaryArtist(artist);
            string effectiveTitle = string.IsNullOrEmpty(cleanTitle) ? title.Trim() : cleanTitle;
            string effectiveArtist = string.IsNullOrEmpty(cleanArtist) ? artist.Trim() : cleanArtist;
            string cacheKey = BuildNormalizedCacheKey(effectiveArtist, effectiveTitle);

            // 1. In-memory cache (instant, 0 network)
            if (_memoryCache.TryGetValue(cacheKey, out CachedLyricsEntry? memEntry))
            {
                EmitResolvedEntry(trackKey, memEntry, "cache", cancellationToken);
                return;
            }

            // 2. Disk cache (100% offline across restarts)
            CachedLyricsEntry? diskEntry = await TryReadDiskCacheAsync(cacheKey, cancellationToken).ConfigureAwait(false);
            if (diskEntry is not null)
            {
                SetMemoryCache(cacheKey, diskEntry);
                EmitResolvedEntry(trackKey, diskEntry, "cache", cancellationToken);
                return;
            }

            // 3. Optional user-provided local .lrc file under %LOCALAPPDATA%\MyPartner\lyrics\
            CachedLyricsEntry? localEntry = await TryReadLocalLrcAsync(effectiveArtist, effectiveTitle, cancellationToken).ConfigureAwait(false);
            if (localEntry is not null)
            {
                SetMemoryCache(cacheKey, localEntry);
                EmitResolvedEntry(trackKey, localEntry, "local", cancellationToken);
                return;
            }

            // 4. Online zero-credit lookup via LRCLIB
            EmitLoading(trackKey, cancellationToken);
            LrcFetchResult fetchResult = await FetchFromLrcLibAsync(
                effectiveTitle,
                effectiveArtist,
                albumTitle,
                durationSec,
                cancellationToken).ConfigureAwait(false);

            if (cancellationToken.IsCancellationRequested || _disposed)
            {
                return;
            }

            if (fetchResult.Entry is null && !fetchResult.NetworkFailed && !string.IsNullOrWhiteSpace(effectiveArtist))
            {
                LrcFetchResult ovhResult = await FetchFromLyricsOvhAsync(
                    effectiveTitle,
                    effectiveArtist,
                    cancellationToken).ConfigureAwait(false);
                if (cancellationToken.IsCancellationRequested || _disposed)
                {
                    return;
                }

                if (ovhResult.Entry is not null)
                {
                    SetMemoryCache(cacheKey, ovhResult.Entry);
                    await TryWriteDiskCacheAsync(cacheKey, ovhResult.Entry, cancellationToken).ConfigureAwait(false);
                    EmitResolvedEntry(trackKey, ovhResult.Entry, "lyrics.ovh", cancellationToken);
                    return;
                }
            }

            if (fetchResult.NetworkFailed)
            {
                EmitOffline(trackKey, cancellationToken);
                return;
            }

            if (fetchResult.Entry is null)
            {
                EmitNotFound(trackKey, cancellationToken);
                return;
            }

            SetMemoryCache(cacheKey, fetchResult.Entry);
            await TryWriteDiskCacheAsync(cacheKey, fetchResult.Entry, cancellationToken).ConfigureAwait(false);
            EmitResolvedEntry(trackKey, fetchResult.Entry, "lrclib", cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Expected when user skips tracks or shuts down.
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"LyricsService lookup failed: {ex.Message}");
            EmitNotFound(trackKey, cancellationToken);
        }
    }

    internal static string NormalizeTitle(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string cleaned = TitleParenTagRegex().Replace(raw, string.Empty);
        cleaned = TitleDashSuffixRegex().Replace(cleaned, string.Empty);
        return Regex.Replace(cleaned.Trim(), @"\s+", " ");
    }

    internal static string NormalizePrimaryArtist(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string text = raw.Trim();
        // Spotify SMTC frequently appends album title with em-dash or en-dash: "Artist — Album"
        int dashIdx = text.IndexOf(" \u2014 ", StringComparison.Ordinal);
        if (dashIdx < 0)
        {
            dashIdx = text.IndexOf(" \u2013 ", StringComparison.Ordinal);
        }

        if (dashIdx > 0)
        {
            text = text[..dashIdx].Trim();
        }

        text = ArtistFeatRegex().Replace(text, string.Empty).Trim();
        string[] split = text.Split([',', ';', '&'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return split.Length > 0 ? split[0] : text;
    }

    internal static string BuildNormalizedCacheKey(string artist, string title)
    {
        string combined = $"{NormalizePrimaryArtist(artist).ToLowerInvariant()}|{NormalizeTitle(title).ToLowerInvariant()}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(combined));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private void EmitLoading(string trackKey, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var payload = new MediaLyricsPayload(trackKey, "loading", false, [], "lrclib");
        PublishIfCurrent(trackKey, payload);
    }

    private void EmitNotFound(string trackKey, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var payload = new MediaLyricsPayload(trackKey, "notFound", false, [], "none");
        PublishIfCurrent(trackKey, payload);
    }

    private void EmitOffline(string trackKey, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var payload = new MediaLyricsPayload(trackKey, "offline", false, [], "none");
        PublishIfCurrent(trackKey, payload);
    }

    private void EmitResolvedEntry(
        string trackKey,
        CachedLyricsEntry entry,
        string source,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        if (entry.Lines.Count == 0)
        {
            EmitNotFound(trackKey, cancellationToken);
            return;
        }

        var payload = new MediaLyricsPayload(
            TrackKey: trackKey,
            Status: "ready",
            IsSynced: entry.IsSynced,
            Lines: entry.Lines,
            Source: source);
        PublishIfCurrent(trackKey, payload);
    }

    private void PublishIfCurrent(string trackKey, MediaLyricsPayload payload)
    {
        lock (_lookupLock)
        {
            if (_disposed || !_enabled || !string.Equals(_currentTrackKey, trackKey, StringComparison.Ordinal))
            {
                return;
            }

            _latestPayload = payload;
        }

        SafePush(payload);
    }

    private async Task<CachedLyricsEntry?> TryReadDiskCacheAsync(string cacheKey, CancellationToken cancellationToken)
    {
        string path = Path.Combine(_diskCacheDir, $"{cacheKey}.json");
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            string json = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Deserialize<CachedLyricsEntry>(json, CacheJsonOptions);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private async Task TryWriteDiskCacheAsync(string cacheKey, CachedLyricsEntry entry, CancellationToken cancellationToken)
    {
        string path = Path.Combine(_diskCacheDir, $"{cacheKey}.json");
        try
        {
            string json = JsonSerializer.Serialize(entry, CacheJsonOptions);
            await File.WriteAllTextAsync(path, json, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Non-fatal cache write failure.
        }
    }

    private async Task<CachedLyricsEntry?> TryReadLocalLrcAsync(
        string artist,
        string title,
        CancellationToken cancellationToken)
    {
        string[] candidates =
        [
            SanitizeFileName($"{artist} - {title}"),
            SanitizeFileName(title),
        ];

        foreach (string name in candidates)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            string candidatePath = Path.GetFullPath(Path.Combine(_localLrcDir, $"{name}.lrc"));
            if (!candidatePath.StartsWith(_localLrcDir, StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(candidatePath))
            {
                continue;
            }

            try
            {
                string raw = await File.ReadAllTextAsync(candidatePath, cancellationToken).ConfigureAwait(false);
                ParsedLyrics parsed = LrcParser.Parse(raw);
                if (parsed.Lines.Count > 0)
                {
                    return ToCachedEntry(parsed);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Ignore unreadable local .lrc file.
            }
        }

        return null;
    }

    private async Task<LrcFetchResult> FetchFromLrcLibAsync(
        string title,
        string artist,
        string albumTitle,
        double durationSec,
        CancellationToken cancellationToken)
    {
        var queryParts = new List<string>
        {
            $"track_name={Uri.EscapeDataString(title)}",
        };
        if (!string.IsNullOrWhiteSpace(artist))
        {
            queryParts.Add($"artist_name={Uri.EscapeDataString(artist)}");
        }

        if (double.IsFinite(durationSec) && durationSec >= 5)
        {
            queryParts.Add($"duration={(int)Math.Round(durationSec)}");
        }

        string exactUrl = $"https://lrclib.net/api/get?{string.Join('&', queryParts)}";
        LrcFetchResult exact = await FetchSingleLrcLibEndpointAsync(exactUrl, isArray: false, durationSec, cancellationToken)
            .ConfigureAwait(false);
        if (exact.Entry is not null || exact.NetworkFailed)
        {
            return exact;
        }

        if (!string.IsNullOrWhiteSpace(artist))
        {
            string strictSearchUrl =
                $"https://lrclib.net/api/search?track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}";
            LrcFetchResult strictSearch = await FetchSingleLrcLibEndpointAsync(strictSearchUrl, isArray: true, durationSec, cancellationToken)
                .ConfigureAwait(false);
            if (strictSearch.Entry is not null || strictSearch.NetworkFailed)
            {
                return strictSearch;
            }
        }

        string combinedQuery = string.IsNullOrWhiteSpace(artist) ? title : $"{title} {artist}";
        string fuzzyUrl = $"https://lrclib.net/api/search?q={Uri.EscapeDataString(combinedQuery)}";
        return await FetchSingleLrcLibEndpointAsync(fuzzyUrl, isArray: true, durationSec, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<LrcFetchResult> FetchSingleLrcLibEndpointAsync(
        string url,
        bool isArray,
        double targetDurationSec,
        CancellationToken cancellationToken)
    {
        try
        {
            using HttpResponseMessage response = await _httpClient
                .GetAsync(url, HttpCompletionOption.ResponseContentRead, cancellationToken)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound || !response.IsSuccessStatusCode)
            {
                return new LrcFetchResult(null, NetworkFailed: false);
            }

            string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(json);

            if (!isArray)
            {
                return new LrcFetchResult(TryExtractLrcLibRecord(doc.RootElement), NetworkFailed: false);
            }

            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return new LrcFetchResult(null, NetworkFailed: false);
            }

            CachedLyricsEntry? bestSynced = null;
            double bestDurationDiff = double.PositiveInfinity;
            CachedLyricsEntry? plainFallback = null;

            foreach (JsonElement item in doc.RootElement.EnumerateArray())
            {
                CachedLyricsEntry? candidate = TryExtractLrcLibRecord(item);
                if (candidate is null)
                {
                    continue;
                }

                if (candidate.IsSynced)
                {
                    if (double.IsFinite(targetDurationSec) &&
                        targetDurationSec > 0 &&
                        item.TryGetProperty("duration", out JsonElement durProp) &&
                        durProp.ValueKind == JsonValueKind.Number &&
                        durProp.TryGetDouble(out double itemDuration))
                    {
                        double diff = Math.Abs(itemDuration - targetDurationSec);
                        if (diff < bestDurationDiff)
                        {
                            bestDurationDiff = diff;
                            bestSynced = candidate;
                        }
                    }
                    else
                    {
                        bestSynced ??= candidate;
                    }
                }
                else
                {
                    plainFallback ??= candidate;
                }
            }

            return new LrcFetchResult(bestSynced ?? plainFallback, NetworkFailed: false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            return new LrcFetchResult(null, NetworkFailed: true);
        }
        catch (JsonException)
        {
            return new LrcFetchResult(null, NetworkFailed: false);
        }
    }

    private async Task<LrcFetchResult> FetchFromLyricsOvhAsync(
        string title,
        string artist,
        CancellationToken cancellationToken)
    {
        string url = $"https://api.lyrics.ovh/v1/{Uri.EscapeDataString(artist)}/{Uri.EscapeDataString(title)}";
        try
        {
            using HttpResponseMessage response = await _httpClient
                .GetAsync(url, HttpCompletionOption.ResponseContentRead, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new LrcFetchResult(null, NetworkFailed: false);
            }

            string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("lyrics", out JsonElement lyricsProp) ||
                lyricsProp.ValueKind != JsonValueKind.String)
            {
                return new LrcFetchResult(null, NetworkFailed: false);
            }

            string? plain = lyricsProp.GetString();
            ParsedLyrics parsed = LrcParser.Parse(null, plain);
            return parsed.Lines.Count > 0
                ? new LrcFetchResult(ToCachedEntry(parsed), NetworkFailed: false)
                : new LrcFetchResult(null, NetworkFailed: false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException)
        {
            return new LrcFetchResult(null, NetworkFailed: false);
        }
    }

    private static CachedLyricsEntry? TryExtractLrcLibRecord(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        string? synced = element.TryGetProperty("syncedLyrics", out JsonElement syncedProp) &&
                         syncedProp.ValueKind == JsonValueKind.String
            ? syncedProp.GetString()
            : null;
        string? plain = element.TryGetProperty("plainLyrics", out JsonElement plainProp) &&
                        plainProp.ValueKind == JsonValueKind.String
            ? plainProp.GetString()
            : null;

        ParsedLyrics parsed = LrcParser.Parse(synced, plain);
        return parsed.Lines.Count > 0 ? ToCachedEntry(parsed) : null;
    }

    private static CachedLyricsEntry ToCachedEntry(ParsedLyrics parsed)
    {
        var lines = parsed.Lines
            .Select(static l => new MediaLyricLinePayload(l.TimeSec, l.Text))
            .ToArray();
        return new CachedLyricsEntry(parsed.IsSynced, lines);
    }

    private static string SanitizeFileName(string raw)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(raw.Length);
        foreach (char ch in raw.Trim())
        {
            if (Array.IndexOf(invalid, ch) >= 0)
            {
                sb.Append('_');
            }
            else
            {
                sb.Append(ch);
            }
        }

        return sb.ToString().Trim();
    }

    private void SetMemoryCache(string key, CachedLyricsEntry entry)
    {
        if (_memoryCache.Count >= MaxMemoryCacheEntries)
        {
            _memoryCache.Clear();
        }

        _memoryCache[key] = entry;
    }

    private void CancelActiveLookupLocked()
    {
        try
        {
            _activeLookupCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed.
        }
        finally
        {
            _activeLookupCts?.Dispose();
            _activeLookupCts = null;
        }
    }

    private void SafePush(MediaLyricsPayload payload)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _pushToIsland("media:lyrics", payload);
        }
        catch
        {
            // Host shutdown race; ignore safely.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (_lookupLock)
        {
            CancelActiveLookupLocked();
        }

        try
        {
            _disposeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed.
        }

        _httpClient.Dispose();
        _disposeCts.Dispose();
    }

    internal sealed record CachedLyricsEntry(bool IsSynced, IReadOnlyList<MediaLyricLinePayload> Lines);

    private readonly record struct LrcFetchResult(CachedLyricsEntry? Entry, bool NetworkFailed);
}
