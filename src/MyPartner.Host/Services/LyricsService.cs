using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MyPartner.Core.Media;
using MyPartner.Core.Security;

namespace MyPartner.Host.Services;

/// <summary>
/// Fetches and caches synced (.lrc) and plain lyrics with an offline-first disk/memory cache
/// and zero-credit LRCLIB lookup fallback.
/// </summary>
internal sealed partial class LyricsService : IDisposable
{
    private const long MaxResponseBytes = 1_048_576;
    private const int MaxMemoryCacheEntries = 64;
    private const int MaxDiskCacheFiles = 256;

    [GeneratedRegex(@"\s*[\(\[\uFF08\u3010\uFF3B](?:(?:feat\.?|ft\.?|with)\b[^\)\]\uFF09\u3011\uFF3D]*|official\s+(?:music\s+)?video[^\)\]\uFF09\u3011\uFF3D]*|official\s+audio[^\)\]\uFF09\u3011\uFF3D]*|lyric\s+video[^\)\]\uFF09\u3011\uFF3D]*|audio|lyrics?|remaster(?:ed)?[^\)\]\uFF09\u3011\uFF3D]*|deluxe[^\)\]\uFF09\u3011\uFF3D]*|live[^\)\]\uFF09\u3011\uFF3D]*|(?:japanese|korean|chinese|english|full|short|tv|movie|anime|game)\s*(?:ver\.?|version|size|edit)[^\)\]\uFF09\u3011\uFF3D]*|(?:[^\)\]\uFF09\u3011\uFF3D]*\s)?from\s+[^\)\]\uFF09\u3011\uFF3D]+|ost[^\)\]\uFF09\u3011\uFF3D]*|remix[^\)\]\uFF09\u3011\uFF3D]*|acoustic[^\)\]\uFF09\u3011\uFF3D]*|instrumental[^\)\]\uFF09\u3011\uFF3D]*|sped\s+up[^\)\]\uFF09\u3011\uFF3D]*|slowed[^\)\]\uFF09\u3011\uFF3D]*)[\)\]\uFF09\u3011\uFF3D]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TitleParenTagRegex();

    [GeneratedRegex(@"\s+[\-\u2013\u2014]\s+(?:remaster(?:ed)?.*|radio\s+edit|single\s+version|acoustic.*|live.*|mono.*|stereo.*|from\s+the\s+first\s+take.*|from\s+.*|tv\s*size.*|movie\s+ver\.?.*|anime\s+ver\.?.*|(?:japanese|korean|chinese|english)\s+ver\.?.*|remix.*|instrumental.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TitleDashSuffixRegex();

    [GeneratedRegex(@"\s*[\(\[\uFF08\u3010\uFF3B]([^\)\]\uFF09\u3011\uFF3D]+)[\)\]\uFF09\u3011\uFF3D]", RegexOptions.CultureInvariant)]
    private static partial Regex AnyParenBlockRegex();

    [GeneratedRegex(@"^(?:feat\.?|ft\.?|with\b|official\b|lyric|audio|remaster|deluxe|live\b|ver\.?|version\b|from\b|ost\b|remix\b|acoustic\b|instrumental\b|tv\s*size|movie\s*ver|anime\s*ver|sped\s*up|slowed)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GenericTagContentRegex();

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
    private bool _lastLookupHadDuration;
    private MediaLyricsPayload _latestPayload = new(string.Empty, "none", false, [], "none");
    private bool _enabled = true;
    private bool _privacyMode;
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
        AllowAutoRedirect = false,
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
        bool nextPrivacyMode = settings.PrivacyMode;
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
                _lastLookupHadDuration = false;
                _latestPayload = new MediaLyricsPayload(string.Empty, "none", false, [], "none");
            }
            else if (!_privacyMode && nextPrivacyMode)
            {
                CancelActiveLookupLocked();
                if (string.Equals(_latestPayload.Status, "loading", StringComparison.Ordinal))
                {
                    turnedOff = true;
                    _currentTrackKey = string.Empty;
                    _lastLookupHadDuration = false;
                    _latestPayload = new MediaLyricsPayload(string.Empty, "none", false, [], "none");
                }
            }

            _enabled = nextEnabled;
            _privacyMode = nextPrivacyMode;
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
            _lastLookupHadDuration = false;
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
        bool hasDuration = double.IsFinite(durationSec) && durationSec >= 5;
        lock (_lookupLock)
        {
            if (_disposed || !_enabled)
            {
                return;
            }

            if (string.Equals(_currentTrackKey, trackKey, StringComparison.Ordinal))
            {
                if (_latestPayload.Status is "ready" or "loading")
                {
                    return;
                }

                if (_latestPayload.Status == "notFound" && (_lastLookupHadDuration || !hasDuration))
                {
                    return;
                }
            }

            _currentTrackKey = trackKey;
            _lastLookupHadDuration = hasDuration;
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

            bool privacyMode;
            lock (_lookupLock)
            {
                privacyMode = _privacyMode;
            }

            if (privacyMode)
            {
                EmitNotFound(trackKey, cancellationToken);
                return;
            }

            // 4. Online zero-credit lookup via LRCLIB
            EmitLoading(trackKey, cancellationToken);
            IReadOnlyList<string> titleVariants = BuildTitleSearchVariants(title, effectiveTitle);
            LrcFetchResult fetchResult = await FetchFromLrcLibAsync(
                title,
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
                if (ovhResult.Entry is null && titleVariants.Count > 1)
                {
                    string fallbackVariant = titleVariants.FirstOrDefault(v =>
                        !string.Equals(v, effectiveTitle, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(fallbackVariant))
                    {
                        ovhResult = await FetchFromLyricsOvhAsync(
                            fallbackVariant,
                            effectiveArtist,
                            cancellationToken).ConfigureAwait(false);
                    }
                }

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

    internal static string NormalizeUnicodeInput(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string normalized = raw.Normalize(NormalizationForm.FormC).Replace('\u3000', ' ');
        return Regex.Replace(normalized.Trim(), @"\s+", " ");
    }

    internal static string NormalizeTitle(string raw)
    {
        string unicode = NormalizeUnicodeInput(raw);
        if (unicode.Length == 0)
        {
            return string.Empty;
        }

        string cleaned = TitleParenTagRegex().Replace(unicode, string.Empty);
        cleaned = TitleDashSuffixRegex().Replace(cleaned, string.Empty);
        return NormalizeUnicodeInput(cleaned);
    }

    internal static string NormalizePrimaryArtist(string raw)
    {
        string text = NormalizeUnicodeInput(raw);
        if (text.Length == 0)
        {
            return string.Empty;
        }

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
        string[] split = text.Split([',', ';', '&', '\u3001', '\uFF0F', '/', '\u00D7'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return split.Length > 0 ? split[0] : text;
    }

    internal static string FoldLatinDiacritics(string raw)
    {
        string normalized = NormalizeUnicodeInput(raw);
        if (normalized.Length == 0)
        {
            return string.Empty;
        }

        string preMapped = normalized.Replace('\u0110', 'D').Replace('\u0111', 'd');
        string decomposed = preMapped.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (char ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(ch);
            }
        }

        return NormalizeUnicodeInput(sb.ToString().Normalize(NormalizationForm.FormC));
    }

    internal static IReadOnlyList<string> BuildTitleSearchVariants(string rawTitle, string normalizedTitle)
    {
        var variants = new List<string>(4);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string? candidate)
        {
            if (variants.Count >= 4 || string.IsNullOrWhiteSpace(candidate))
            {
                return;
            }

            string trimmed = NormalizeUnicodeInput(candidate);
            if (trimmed.Length > 0 && seen.Add(trimmed))
            {
                variants.Add(trimmed);
            }
        }

        string norm = NormalizeUnicodeInput(normalizedTitle);
        string raw = NormalizeUnicodeInput(rawTitle);
        TryAdd(norm.Length > 0 ? norm : raw);

        string sourceForStrip = norm.Length > 0 ? norm : raw;
        string strippedOuter = NormalizeUnicodeInput(AnyParenBlockRegex().Replace(sourceForStrip, " "));
        TryAdd(strippedOuter);

        string baseClean = strippedOuter.Length > 0 ? strippedOuter : sourceForStrip;
        string punctTrimmed = baseClean.TrimEnd('\u3002', '\uFF01', '\uFF1F', '\u301C', '~', ' ');
        TryAdd(punctTrimmed);

        if (raw.Length > 0)
        {
            foreach (Match match in AnyParenBlockRegex().Matches(raw))
            {
                string inner = NormalizeUnicodeInput(match.Groups[1].Value);
                if (inner.Length >= 2 && !GenericTagContentRegex().IsMatch(inner))
                {
                    TryAdd(inner);
                }
            }
        }

        string foldedBase = FoldLatinDiacritics(punctTrimmed.Length > 0 ? punctTrimmed : baseClean);
        TryAdd(foldedBase);

        return variants;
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
        if (!File.Exists(path) || FilePathValidator.ContainsReparsePointInPath(path))
        {
            return null;
        }

        try
        {
            var info = new FileInfo(path);
            if (info.Length > MaxResponseBytes)
            {
                return null;
            }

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
        if (FilePathValidator.ContainsReparsePointInPath(_diskCacheDir) ||
            FilePathValidator.ContainsReparsePointInPath(path))
        {
            return;
        }

        try
        {
            string json = JsonSerializer.Serialize(entry, CacheJsonOptions);
            await File.WriteAllTextAsync(path, json, cancellationToken).ConfigureAwait(false);
            PruneDiskCacheIfNeeded();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Non-fatal cache write failure.
        }
    }

    private void PruneDiskCacheIfNeeded()
    {
        try
        {
            var files = new DirectoryInfo(_diskCacheDir)
                .GetFiles("*.json", SearchOption.TopDirectoryOnly);
            if (files.Length <= MaxDiskCacheFiles)
            {
                return;
            }

            int toDelete = files.Length - MaxDiskCacheFiles;
            foreach (FileInfo oldFile in files.OrderBy(static f => f.LastWriteTimeUtc).Take(toDelete))
            {
                try
                {
                    oldFile.Delete();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Ignore locked or already deleted cache files.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Non-fatal pruning error.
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

        string localDirPrefix = _localLrcDir.EndsWith(Path.DirectorySeparatorChar)
            ? _localLrcDir
            : _localLrcDir + Path.DirectorySeparatorChar;

        foreach (string name in candidates)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            string candidatePath = Path.GetFullPath(Path.Combine(_localLrcDir, $"{name}.lrc"));
            if (!candidatePath.StartsWith(localDirPrefix, StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(candidatePath) ||
                FilePathValidator.ContainsReparsePointInPath(candidatePath))
            {
                continue;
            }

            try
            {
                var info = new FileInfo(candidatePath);
                if (info.Length > MaxResponseBytes)
                {
                    continue;
                }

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
        string rawTitle,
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
        LrcFetchResult fuzzy = await FetchSingleLrcLibEndpointAsync(fuzzyUrl, isArray: true, durationSec, cancellationToken)
            .ConfigureAwait(false);
        if (fuzzy.Entry is not null || fuzzy.NetworkFailed)
        {
            return fuzzy;
        }

        IReadOnlyList<string> titleVariants = BuildTitleSearchVariants(rawTitle, title);
        string foldedArtist = FoldLatinDiacritics(artist);
        bool hasFoldedArtist = !string.IsNullOrWhiteSpace(foldedArtist) &&
                               !string.Equals(foldedArtist, artist, StringComparison.OrdinalIgnoreCase);

        // Step 4: Retry with bilingual/CJK-stripped/diacritic-folded title & folded artist variants.
        foreach (string variant in titleVariants)
        {
            if (!string.IsNullOrWhiteSpace(artist) &&
                !string.Equals(variant, title, StringComparison.OrdinalIgnoreCase))
            {
                string variantUrl = $"https://lrclib.net/api/search?q={Uri.EscapeDataString($"{variant} {artist}")}";
                LrcFetchResult variantResult = await FetchSingleLrcLibEndpointAsync(variantUrl, isArray: true, durationSec, cancellationToken)
                    .ConfigureAwait(false);
                if (variantResult.Entry is not null || variantResult.NetworkFailed)
                {
                    return variantResult;
                }
            }

            if (hasFoldedArtist)
            {
                string foldedUrl = $"https://lrclib.net/api/search?q={Uri.EscapeDataString($"{variant} {foldedArtist}")}";
                LrcFetchResult foldedResult = await FetchSingleLrcLibEndpointAsync(foldedUrl, isArray: true, durationSec, cancellationToken)
                    .ConfigureAwait(false);
                if (foldedResult.Entry is not null || foldedResult.NetworkFailed)
                {
                    return foldedResult;
                }
            }
        }

        // Step 5: Title-only fallback (guarded by duration / title match) when Spotify artist script differs from LRCLIB (e.g. Romanized vs Kanji/Hanzi).
        if (!string.IsNullOrWhiteSpace(artist))
        {
            foreach (string variant in titleVariants.Take(3))
            {
                string titleOnlyUrl = $"https://lrclib.net/api/search?q={Uri.EscapeDataString(variant)}";
                LrcFetchResult titleOnlyResult = await FetchSingleLrcLibEndpointAsync(
                    titleOnlyUrl,
                    isArray: true,
                    durationSec,
                    cancellationToken,
                    requireTitleOrDurationMatch: true,
                    expectedTitleVariants: titleVariants).ConfigureAwait(false);
                if (titleOnlyResult.Entry is not null || titleOnlyResult.NetworkFailed)
                {
                    return titleOnlyResult;
                }
            }
        }

        return new LrcFetchResult(null, NetworkFailed: false);
    }

    private async Task<LrcFetchResult> FetchSingleLrcLibEndpointAsync(
        string url,
        bool isArray,
        double targetDurationSec,
        CancellationToken cancellationToken,
        bool requireTitleOrDurationMatch = false,
        IReadOnlyList<string>? expectedTitleVariants = null)
    {
        try
        {
            using HttpResponseMessage response = await _httpClient
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound || !response.IsSuccessStatusCode)
            {
                return new LrcFetchResult(null, NetworkFailed: false);
            }

            string json = await ReadBoundedUtf8Async(response.Content, MaxResponseBytes, cancellationToken).ConfigureAwait(false);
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
            double bestSyncedDurationDiff = double.PositiveInfinity;
            CachedLyricsEntry? bestPlain = null;
            double bestPlainDurationDiff = double.PositiveInfinity;

            foreach (JsonElement item in doc.RootElement.EnumerateArray())
            {
                CachedLyricsEntry? candidate = TryExtractLrcLibRecord(item);
                if (candidate is null)
                {
                    continue;
                }

                double itemDuration = 0;
                bool hasItemDuration = item.TryGetProperty("duration", out JsonElement durProp) &&
                                       durProp.ValueKind == JsonValueKind.Number &&
                                       durProp.TryGetDouble(out itemDuration);
                double diff = (double.IsFinite(targetDurationSec) && targetDurationSec > 0 && hasItemDuration)
                    ? Math.Abs(itemDuration - targetDurationSec)
                    : double.PositiveInfinity;

                if (requireTitleOrDurationMatch && !IsAcceptableTitleOnlyMatch(item, targetDurationSec, hasItemDuration, diff, expectedTitleVariants))
                {
                    continue;
                }

                if (candidate.IsSynced)
                {
                    if (double.IsFinite(diff))
                    {
                        if (diff < bestSyncedDurationDiff)
                        {
                            bestSyncedDurationDiff = diff;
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
                    if (double.IsFinite(diff))
                    {
                        if (diff < bestPlainDurationDiff)
                        {
                            bestPlainDurationDiff = diff;
                            bestPlain = candidate;
                        }
                    }
                    else
                    {
                        bestPlain ??= candidate;
                    }
                }
            }

            return new LrcFetchResult(bestSynced ?? bestPlain, NetworkFailed: false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            return new LrcFetchResult(null, NetworkFailed: true);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            return new LrcFetchResult(null, NetworkFailed: false);
        }
    }

    private static bool IsAcceptableTitleOnlyMatch(
        JsonElement item,
        double targetDurationSec,
        bool hasItemDuration,
        double durationDiff,
        IReadOnlyList<string>? expectedTitleVariants)
    {
        bool titleMatches = false;
        if (expectedTitleVariants is { Count: > 0 } &&
            item.TryGetProperty("trackName", out JsonElement trackProp) &&
            trackProp.ValueKind == JsonValueKind.String)
        {
            string candidateTitle = NormalizeUnicodeInput(trackProp.GetString() ?? string.Empty);
            string strippedCandidate = NormalizeUnicodeInput(AnyParenBlockRegex().Replace(candidateTitle, " "));
            foreach (string expected in expectedTitleVariants)
            {
                if (string.IsNullOrWhiteSpace(expected))
                {
                    continue;
                }

                if (string.Equals(candidateTitle, expected, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(strippedCandidate, expected, StringComparison.OrdinalIgnoreCase) ||
                    candidateTitle.Contains(expected, StringComparison.OrdinalIgnoreCase) ||
                    expected.Contains(candidateTitle, StringComparison.OrdinalIgnoreCase))
                {
                    titleMatches = true;
                    break;
                }
            }
        }

        if (double.IsFinite(targetDurationSec) && targetDurationSec >= 5)
        {
            if (!hasItemDuration || !double.IsFinite(durationDiff) || durationDiff > 8.0)
            {
                return false;
            }

            return titleMatches || durationDiff <= 3.0;
        }

        return titleMatches;
    }

    private async Task<LrcFetchResult> FetchFromLyricsOvhAsync(
        string title,
        string artist,
        CancellationToken cancellationToken)
    {
        if (artist is "." or ".." || title is "." or "..")
        {
            return new LrcFetchResult(null, NetworkFailed: false);
        }

        string url = $"https://api.lyrics.ovh/v1/{Uri.EscapeDataString(artist)}/{Uri.EscapeDataString(title)}";
        try
        {
            using HttpResponseMessage response = await _httpClient
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new LrcFetchResult(null, NetworkFailed: false);
            }

            string json = await ReadBoundedUtf8Async(response.Content, MaxResponseBytes, cancellationToken).ConfigureAwait(false);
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
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException or InvalidDataException)
        {
            return new LrcFetchResult(null, NetworkFailed: false);
        }
    }

    private static async Task<string> ReadBoundedUtf8Async(
        HttpContent content,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        await using Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var ms = new MemoryStream();
        byte[] buffer = new byte[8192];
        long totalRead = 0;
        int bytesRead;
        while ((bytesRead = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            totalRead += bytesRead;
            if (totalRead > maxBytes)
            {
                throw new InvalidDataException($"Lyrics HTTP response exceeded {maxBytes} bytes.");
            }

            ms.Write(buffer, 0, bytesRead);
        }

        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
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
