using System.Text.RegularExpressions;

namespace MyPartner.Core.Media;

/// <summary>
/// Platform-agnostic playback classification mirroring <c>Windows.Media.MediaPlaybackType</c>.
/// </summary>
public enum MediaPlaybackKind
{
    Unknown = 0,
    Music = 1,
    Video = 2,
    Image = 3,
}

/// <summary>
/// Determines whether a playing SMTC media session represents audio music eligible for lyrics lookup/display,
/// filtering out video/streaming apps (e.g., Netflix, Prime Video, episodes) and non-music hosts.
/// </summary>
public static partial class MediaContentClassifier
{
    private const double MaxMusicDurationSec = 1200.0; // 20 minutes

    private static readonly string[] ExcludedNonMusicMarkers =
    [
        "netflix",
        "disney",
        "prime video",
        "primevideo",
        "amazonvideo",
        "hulu",
        "crunchyroll",
        "twitch",
        "riotclient",
        "riot client",
        "zunevideo",
        "bilibili",
        "iqiyi",
        "wetv",
        "vidio",
        "max.com",
        "hbo",
    ];

    private static readonly string[] DedicatedMusicAppMarkers =
    [
        "spotify",
        "applemusic",
        "music.youtube",
        "youtubemusic",
        "tidal",
        "deezer",
        "soundcloud",
        "foobar2000",
        "musicbee",
        "aimp",
        "itunes",
        "amazonmusic",
        "zunemusic",
        "cider",
        "qobuz",
        "pandora",
    ];

    private static readonly string[] GenericBrowserArtistNames =
    [
        "microsoft edge",
        "google chrome",
        "mozilla firefox",
        "brave",
        "opera",
        "vivaldi",
        "youtube.com",
        "www.youtube.com",
        "netflix.com",
        "www.netflix.com",
        "twitch.tv",
        "www.twitch.tv",
    ];

    [GeneratedRegex(@"\b(?:S\d{1,2}\s*E\d{1,2}|Episode\s+\d+|Ep\.?\s*\d+|Season\s+\d+)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EpisodePatternRegex();

    public static bool IsMusicForLyrics(
        string? sourceAppId,
        MediaPlaybackKind playbackKind,
        string? title,
        string? artist,
        string? albumTitle,
        double durationSec)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return false;
        }

        if (playbackKind is MediaPlaybackKind.Video or MediaPlaybackKind.Image)
        {
            return false;
        }

        if (double.IsFinite(durationSec) && durationSec > MaxMusicDurationSec)
        {
            return false;
        }

        string app = sourceAppId?.Trim() ?? string.Empty;
        string trimmedTitle = title.Trim();
        string trimmedArtist = artist?.Trim() ?? string.Empty;
        string trimmedAlbum = albumTitle?.Trim() ?? string.Empty;

        if (ContainsAnyMarker(app, ExcludedNonMusicMarkers) ||
            ContainsAnyMarker(trimmedTitle, ExcludedNonMusicMarkers) ||
            ContainsAnyMarker(trimmedArtist, ExcludedNonMusicMarkers) ||
            ContainsAnyMarker(trimmedAlbum, ExcludedNonMusicMarkers))
        {
            return false;
        }

        if (EpisodePatternRegex().IsMatch(trimmedTitle) ||
            (!string.IsNullOrEmpty(trimmedArtist) && EpisodePatternRegex().IsMatch(trimmedArtist)))
        {
            return false;
        }

        if (ContainsAnyMarker(app, DedicatedMusicAppMarkers))
        {
            return true;
        }

        if (playbackKind == MediaPlaybackKind.Music)
        {
            return true;
        }

        if (!string.IsNullOrEmpty(trimmedArtist) &&
            !ContainsAnyExactIgnoreCase(trimmedArtist, GenericBrowserArtistNames))
        {
            return true;
        }

        return false;
    }

    private static bool ContainsAnyMarker(string value, string[] markers)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        foreach (string marker in markers)
        {
            if (value.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsAnyExactIgnoreCase(string value, string[] candidates)
    {
        foreach (string candidate in candidates)
        {
            if (string.Equals(value, candidate, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
