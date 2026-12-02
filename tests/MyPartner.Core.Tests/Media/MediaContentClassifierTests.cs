using MyPartner.Core.Media;
using Xunit;

namespace MyPartner.Core.Tests.Media;

public sealed class MediaContentClassifierTests
{
    [Theory]
    [InlineData("Spotify.exe", MediaPlaybackKind.Music, "Never Mine", "After Nourway", "Single", 327.0)]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", MediaPlaybackKind.Unknown, "Yellow", "Coldplay", "", 266.0)]
    [InlineData("msedge.exe", MediaPlaybackKind.Music, "Blinding Lights", "", "", 200.0)]
    [InlineData("chrome.exe", MediaPlaybackKind.Unknown, "Lofi Beats", "ChilledCow", "", 180.0)]
    public void IsMusicForLyrics_ReturnsTrue_ForMusicPlayback(
        string appId,
        MediaPlaybackKind kind,
        string title,
        string artist,
        string album,
        double durationSec)
    {
        Assert.True(MediaContentClassifier.IsMusicForLyrics(appId, kind, title, artist, album, durationSec));
    }

    [Theory]
    [InlineData("4DF9E0F8.Netflix_mcm4njqhnhss8!App", MediaPlaybackKind.Unknown, "Stranger Things", "Season 4", "", 300.0)]
    [InlineData("msedge.exe", MediaPlaybackKind.Unknown, "Teach You a Lesson", "Netflix", "", 240.0)]
    [InlineData("msedge.exe", MediaPlaybackKind.Unknown, "Teach You a Lesson Episode 10: Ep. 10", "Drama", "", 240.0)]
    [InlineData("msedge.exe", MediaPlaybackKind.Unknown, "Breaking Bad S01E02", "Vince Gilligan", "", 240.0)]
    [InlineData("RiotClientServices.exe", MediaPlaybackKind.Unknown, "Riot Client", "", "", 0.0)]
    [InlineData("Spotify.exe", MediaPlaybackKind.Video, "Podcast Video", "Host", "", 300.0)]
    [InlineData("chrome.exe", MediaPlaybackKind.Unknown, "Long Movie", "Director", "", 5400.0)]
    [InlineData("msedge.exe", MediaPlaybackKind.Unknown, "Random Video Tab", "youtube.com", "", 180.0)]
    public void IsMusicForLyrics_ReturnsFalse_ForNetflixVideoEpisodesAndNonMusic(
        string appId,
        MediaPlaybackKind kind,
        string title,
        string artist,
        string album,
        double durationSec)
    {
        Assert.False(MediaContentClassifier.IsMusicForLyrics(appId, kind, title, artist, album, durationSec));
    }
}
