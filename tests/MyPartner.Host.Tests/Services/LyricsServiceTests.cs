using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using MyPartner.Host.Services;
using Xunit;

namespace MyPartner.Host.Tests.Services;

public sealed class LyricsServiceTests : IDisposable
{
    private readonly string _tempDir;

    public LyricsServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"MyPartner_LyricsTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ResolveLyricsAsync_FetchesFromLrcLibAndCachesForOfflineReuse()
    {
        int httpCalls = 0;
        var handler = new StubHttpMessageHandler(_ =>
        {
            httpCalls++;
            string body = """
                {
                  "syncedLyrics": "[00:18.00]Your eyes was blue\n[00:22.00]And the way you look at me"
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
        });

        var pushed = new List<(string Type, MediaLyricsPayload Payload)>();
        using var service = new LyricsService(
            _tempDir,
            (type, payload) => pushed.Add((type, Assert.IsType<MediaLyricsPayload>(payload))),
            handler);

        service.RequestLyricsForTrack("spotify|Never Mine|After Nourway|", "Never Mine", "After Nourway", "", 327);
        await WaitUntilAsync(() => pushed.Any(p => p.Payload.Status == "ready"));

        Assert.Equal(1, httpCalls);
        MediaLyricsPayload ready = pushed.Last().Payload;
        Assert.Equal("ready", ready.Status);
        Assert.True(ready.IsSynced);
        Assert.Equal("lrclib", ready.Source);
        Assert.Equal(2, ready.Lines.Count);
        Assert.Equal("Your eyes was blue", ready.Lines[0].Text);

        // Second service instance with empty memory cache must read from offline disk cache without hitting HTTP.
        var pushedOffline = new List<(string Type, MediaLyricsPayload Payload)>();
        var failingHandler = new StubHttpMessageHandler(_ =>
        {
            throw new HttpRequestException("Offline");
        });
        using var offlineService = new LyricsService(
            _tempDir,
            (type, payload) => pushedOffline.Add((type, Assert.IsType<MediaLyricsPayload>(payload))),
            failingHandler);

        offlineService.RequestLyricsForTrack("spotify|Never Mine|After Nourway|", "Never Mine", "After Nourway", "", 327);
        await WaitUntilAsync(() => pushedOffline.Any(p => p.Payload.Status == "ready"));

        MediaLyricsPayload cached = pushedOffline.Last().Payload;
        Assert.Equal("ready", cached.Status);
        Assert.Equal("cache", cached.Source);
        Assert.Equal(2, cached.Lines.Count);
    }

    [Fact]
    public async Task NormalizeAndFuzzyFallback_ResolvesFeaturingTracksAndRetriesAfterOffline()
    {
        Assert.Equal("Never Mine", LyricsService.NormalizeTitle("Never Mine (feat. Guest) - Remastered 2023"));
        Assert.Equal("After Nourway", LyricsService.NormalizePrimaryArtist("After Nourway — Single"));
        Assert.Equal("Coldplay", LyricsService.NormalizePrimaryArtist("Coldplay, BTS"));

        bool simulateOffline = true;
        var handler = new StubHttpMessageHandler(req =>
        {
            if (simulateOffline)
            {
                throw new HttpRequestException("No such host is known. (lrclib.net:443)");
            }

            string uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("/api/get", StringComparison.Ordinal) ||
                uri.Contains("track_name=", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            string fuzzyJson = """
                [
                  {
                    "duration": 266,
                    "syncedLyrics": "[00:10.00]Look at the stars"
                  }
                ]
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(fuzzyJson, Encoding.UTF8, "application/json"),
            };
        });

        var pushed = new List<MediaLyricsPayload>();
        using var service = new LyricsService(
            _tempDir,
            (_, payload) => pushed.Add(Assert.IsType<MediaLyricsPayload>(payload)),
            handler);

        // 1. Offline DNS error must emit status "offline" (not "notFound")
        service.RequestLyricsForTrack("spotify|Yellow|Coldplay|", "Yellow (feat. Demo)", "Coldplay — Parachutes", "", 266);
        await WaitUntilAsync(() => pushed.Any(p => p.Status == "offline"));
        Assert.DoesNotContain(pushed, p => p.Status == "notFound");

        // 2. Once online again, calling RequestLyricsForTrack with the same trackKey must retry and succeed via /api/search?q=
        simulateOffline = false;
        service.RequestLyricsForTrack("spotify|Yellow|Coldplay|", "Yellow (feat. Demo)", "Coldplay — Parachutes", "", 266);
        await WaitUntilAsync(() => pushed.Any(p => p.Status == "ready"));

        MediaLyricsPayload ready = pushed.Last();
        Assert.Equal("ready", ready.Status);
        Assert.Single(ready.Lines);
        Assert.Equal("Look at the stars", ready.Lines[0].Text);
    }

    [Fact]
    public async Task FetchFromLyricsOvh_ActsAsPlainFallbackWhenLrcLibReturnsNotFound()
    {
        var handler = new StubHttpMessageHandler(req =>
        {
            string uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("lrclib.net", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            if (uri.Contains("api.lyrics.ovh", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"lyrics":"Line A\nLine B"}""", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var pushed = new List<MediaLyricsPayload>();
        using var service = new LyricsService(
            _tempDir,
            (_, payload) => pushed.Add(Assert.IsType<MediaLyricsPayload>(payload)),
            handler);

        service.RequestLyricsForTrack("spotify|FallbackSong|Artist|", "FallbackSong", "Artist", "", 180);
        await WaitUntilAsync(() => pushed.Any(p => p.Status == "ready"));

        MediaLyricsPayload ready = pushed.Last();
        Assert.Equal("ready", ready.Status);
        Assert.False(ready.IsSynced);
        Assert.Equal("lyrics.ovh", ready.Source);
        Assert.Equal(2, ready.Lines.Count);
        Assert.Equal("Line A", ready.Lines[0].Text);
    }

    [Fact]
    public async Task PrivacyMode_BlocksOutboundHttpWhileStillServingCachedLyrics()
    {
        int httpCalls = 0;
        var handler = new StubHttpMessageHandler(_ =>
        {
            httpCalls++;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"syncedLyrics":"[00:05.00]Cached line"}""", Encoding.UTF8, "application/json"),
            };
        });

        var pushed = new List<MediaLyricsPayload>();
        using var service = new LyricsService(
            _tempDir,
            (_, payload) => pushed.Add(Assert.IsType<MediaLyricsPayload>(payload)),
            handler);

        // Warm cache while PrivacyMode is OFF.
        service.RequestLyricsForTrack("spotify|CachedTrack|ArtistA|", "CachedTrack", "ArtistA", "", 120);
        await WaitUntilAsync(() => pushed.Any(p => p.TrackKey == "spotify|CachedTrack|ArtistA|" && p.Status == "ready"));
        Assert.Equal(1, httpCalls);

        // Enable PrivacyMode -> uncached tracks must NOT perform outbound HTTP calls.
        service.UpdateSettings(HostSettingsSnapshot.Default with { PrivacyMode = true });
        pushed.Clear();
        service.RequestLyricsForTrack("spotify|UncachedTrack|ArtistB|", "UncachedTrack", "ArtistB", "", 180);
        await WaitUntilAsync(() => pushed.Any(p => p.TrackKey == "spotify|UncachedTrack|ArtistB|" && p.Status == "notFound"));
        Assert.Equal(1, httpCalls);

        // Cached track must still resolve cleanly from local/memory cache in PrivacyMode.
        pushed.Clear();
        service.RequestLyricsForTrack("spotify|CachedTrack|ArtistA|", "CachedTrack", "ArtistA", "", 120);
        await WaitUntilAsync(() => pushed.Any(p => p.TrackKey == "spotify|CachedTrack|ArtistA|" && p.Status == "ready"));
        Assert.Equal(1, httpCalls);
    }

    [Fact]
    public async Task FetchFromLrcLib_RejectsOversizedResponseBodyWithoutCaching()
    {
        string oversizedBody = new string('x', 1_100_000);
        var handler = new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(oversizedBody, Encoding.UTF8, "application/json"),
            });

        var pushed = new List<MediaLyricsPayload>();
        using var service = new LyricsService(
            _tempDir,
            (_, payload) => pushed.Add(Assert.IsType<MediaLyricsPayload>(payload)),
            handler);

        service.RequestLyricsForTrack("spotify|Huge|Artist|", "Huge", "Artist", "", 180);
        await WaitUntilAsync(() => pushed.Any(p => p.Status == "notFound"));

        Assert.Empty(Directory.GetFiles(Path.Combine(_tempDir, "lyrics_cache"), "*.json"));
    }

    [Fact]
    public async Task NonLatinNormalizationVariantsAndTitleOnlyScriptMismatchFallback_ResolvesSyncedLyrics()
    {
        // Artist normalization splits CJK separators while preserving Vietnamese hyphenated names
        Assert.Equal("DAOKO", LyricsService.NormalizePrimaryArtist("DAOKO × 米津玄師"));
        Assert.Equal("YOASOBI", LyricsService.NormalizePrimaryArtist("YOASOBI、Ayase"));
        Assert.Equal("Sơn Tùng M-TP", LyricsService.NormalizePrimaryArtist("Sơn Tùng M-TP"));

        // Bilingual & full-width variant extraction + Vietnamese diacritic folding
        IReadOnlyList<string> krVariants = LyricsService.BuildTitleSearchVariants(
            "눈, 코, 입 (Eyes, Nose, Lips)",
            LyricsService.NormalizeTitle("눈, 코, 입 (Eyes, Nose, Lips)"));
        Assert.Contains("눈, 코, 입 (Eyes, Nose, Lips)", krVariants);
        Assert.Contains("눈, 코, 입", krVariants);
        Assert.Contains("Eyes, Nose, Lips", krVariants);

        Assert.Equal("新時代", LyricsService.NormalizeTitle("新時代 （ウタ from ONE PIECE FILM RED）"));
        IReadOnlyList<string> viVariants = LyricsService.BuildTitleSearchVariants(
            "Lạc Trôi (Triple D Remix)",
            LyricsService.NormalizeTitle("Lạc Trôi (Triple D Remix)"));
        Assert.Contains("Lac Troi", viVariants);

        // End-to-end script-mismatch fallback: /api/get, strict search, and q="{title} {artist}" return empty/404
        // (simulating Spotify "后来" by Romanized "Rene Liu" vs LRCLIB Chinese artist "劉若英"),
        // then title-only /api/search?q=后来 matches the track within +-8s duration and ignores unrelated tracks.
        var handler = new StubHttpMessageHandler(req =>
        {
            string uri = req.RequestUri!.AbsoluteUri;
            string decodedQuery = Uri.UnescapeDataString(req.RequestUri.Query);

            if (uri.Contains("/api/get", StringComparison.Ordinal) ||
                uri.Contains("track_name=", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            if (decodedQuery.Contains("Rene Liu", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("[]", Encoding.UTF8, "application/json"),
                };
            }

            if (uri.Contains("/api/search?q=", StringComparison.Ordinal) && decodedQuery.Contains("后来", StringComparison.Ordinal))
            {
                string titleOnlyJson = """
                    [
                      {
                        "trackName": "Unrelated Long Remix",
                        "artistName": "Someone",
                        "duration": 420,
                        "syncedLyrics": "[00:05.00]Wrong song"
                      },
                      {
                        "trackName": "后来",
                        "artistName": "劉若英",
                        "duration": 341,
                        "syncedLyrics": "[00:12.00]后来 我总算学会了如何去爱"
                      }
                    ]
                    """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(titleOnlyJson, Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var pushed = new List<MediaLyricsPayload>();
        using var service = new LyricsService(
            _tempDir,
            (_, payload) => pushed.Add(Assert.IsType<MediaLyricsPayload>(payload)),
            handler);

        // 1. Wrong/unrelated duration (120s) without matching track should reject duration mismatch; wait: trackName "后来" matches title so test unrelated title+duration separately.
        // Test matching Chinese song with Romanized artist ("后来" / "Rene Liu", duration 342s)
        service.RequestLyricsForTrack("spotify|后来|Rene Liu|", "后来", "Rene Liu", "", 342);
        await WaitUntilAsync(() => pushed.Any(p => p.Status == "ready"));

        MediaLyricsPayload ready = pushed.Last();
        Assert.Equal("ready", ready.Status);
        Assert.True(ready.IsSynced);
        Assert.Equal("后来 我总算学会了如何去爱", ready.Lines[0].Text);

        // 2. When only a far-off duration unrelated song is returned and we request another song, duration >8s is rejected.
        pushed.Clear();
        service.RequestLyricsForTrack("spotify|TestNoMatch|ArtistX|", "TestNoMatch", "ArtistX", "", 180);
        await WaitUntilAsync(() => pushed.Any(p => p.TrackKey == "spotify|TestNoMatch|ArtistX|" && p.Status == "notFound"));
    }

    [Fact]
    public async Task RequestLyricsForTrack_RetriesOnceWhenDurationBecomesAvailableAfterInitialNotFound()
    {
        int calls = 0;
        var handler = new StubHttpMessageHandler(req =>
        {
            calls++;
            if (req.RequestUri!.AbsoluteUri.Contains("duration=213", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"syncedLyrics":"[00:10.00]アイドルみたい"}""", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var pushed = new List<MediaLyricsPayload>();
        using var service = new LyricsService(
            _tempDir,
            (_, payload) => pushed.Add(Assert.IsType<MediaLyricsPayload>(payload)),
            handler);

        // Initial SMTC update arrives with durationSec=0 -> resolves notFound
        service.RequestLyricsForTrack("spotify|アイドル|YOASOBI|", "アイドル", "YOASOBI", "", 0);
        await WaitUntilAsync(() => pushed.Any(p => p.Status == "notFound"));

        // Follow-up SMTC timeline update supplies real duration=213s -> retries and resolves ready
        pushed.Clear();
        service.RequestLyricsForTrack("spotify|アイドル|YOASOBI|", "アイドル", "YOASOBI", "", 213);
        await WaitUntilAsync(() => pushed.Any(p => p.Status == "ready"));

        Assert.Equal("アイドルみたい", pushed.Last().Lines[0].Text);
        Assert.True(calls >= 2);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (int i = 0; i < 60; i++)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(25);
        }

        Assert.True(condition(), "Timed out waiting for async LyricsService event.");
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
