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
