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
