using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using MyPartner.Core.Captions;
using MyPartner.Host.Services.Captions;
using Xunit;

namespace MyPartner.Host.Tests.Services;

public sealed class SubtitleOverlayHttpServerTests
{
    [Fact]
    public async Task Server_ServesTransparentHtml_JsonState_AndLiveSseLineEvents()
    {
        using var server = new SubtitleOverlayHttpServer();
        string overlayUrl = server.EnsureStarted(preferredPort: 49201);
        Assert.StartsWith("http://127.0.0.1:", overlayUrl, StringComparison.Ordinal);

        string baseUrl = overlayUrl[..overlayUrl.LastIndexOf('/')];
        using var http = new HttpClient();

        // 1. HTML Browser Source page
        using HttpResponseMessage htmlResp = await http.GetAsync(overlayUrl);
        Assert.Equal(HttpStatusCode.OK, htmlResp.StatusCode);
        string html = await htmlResp.Content.ReadAsStringAsync();
        Assert.Contains("background: transparent !important;", html);
        Assert.Contains("EventSource('/events')", html);
        Assert.Contains("karaokeSweep", html);
        Assert.Contains("splitWordGroups", html);

        // 2. Push style & test line, verify /state JSON
        server.UpdateRuntimeState(
            CaptionOverlayStyle.Default with
            {
                Theme = "karaoke",
                FontSizePx = 44,
                DisplayMode = "words",
                WordsPerChunk = 2,
                AutoHideAfterSec = 5,
            },
            isRunning: true,
            detectedLanguage: "id");
        server.PushCaptionLine(new CaptionLineEntry(
            Id: "line-1",
            TimestampMs: 123456,
            OriginalText: "Halo semua dari MyPartner",
            TranslatedText: "Hello everyone from MyPartner",
            DetectedLanguage: "id",
            DetectedLanguageLabel: "ID",
            IsFinal: true,
            DurationMs: 2200,
            Confidence: 0.98));

        string stateJson = await http.GetStringAsync($"{baseUrl}/state");
        Assert.Contains("\"theme\":\"karaoke\"", stateJson);
        Assert.Contains("\"fontSizePx\":44", stateJson);
        Assert.Contains("\"displayMode\":\"words\"", stateJson);
        Assert.Contains("\"wordsPerChunk\":2", stateJson);
        Assert.Contains("\"autoHideAfterSec\":5", stateJson);
        Assert.Contains("Halo semua dari MyPartner", stateJson);
        Assert.Contains("Hello everyone from MyPartner", stateJson);

        // 3. Open live SSE /events stream and receive real-time push
        using var sseCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using HttpResponseMessage sseResp = await http.GetAsync(
            $"{baseUrl}/events",
            HttpCompletionOption.ResponseHeadersRead,
            sseCts.Token);
        Assert.Equal(HttpStatusCode.OK, sseResp.StatusCode);

        await using Stream stream = await sseResp.Content.ReadAsStreamAsync(sseCts.Token);
        using var reader = new StreamReader(stream);

        string? initialEvent = await reader.ReadLineAsync(sseCts.Token);
        Assert.Equal("event: state", initialEvent);
        _ = await reader.ReadLineAsync(sseCts.Token); // data line
        _ = await reader.ReadLineAsync(sseCts.Token); // blank separator

        Assert.True(server.ConnectedClientCount >= 1);

        server.PushCaptionLine(new CaptionLineEntry(
            Id: "line-2",
            TimestampMs: 125900,
            OriginalText: "ライブ字幕テスト",
            TranslatedText: "Live subtitle test",
            DetectedLanguage: "ja",
            DetectedLanguageLabel: "JA",
            IsFinal: true,
            DurationMs: 1900,
            Confidence: 0.95));

        string? pushedEvent = await reader.ReadLineAsync(sseCts.Token);
        string? pushedData = await reader.ReadLineAsync(sseCts.Token);
        Assert.Equal("event: line", pushedEvent);
        Assert.NotNull(pushedData);
        Assert.StartsWith("data: ", pushedData, StringComparison.Ordinal);
        using JsonDocument doc = JsonDocument.Parse(pushedData["data: ".Length..]);
        Assert.Equal("line-2", doc.RootElement.GetProperty("id").GetString());
        Assert.Equal("ライブ字幕テスト", doc.RootElement.GetProperty("originalText").GetString());
        Assert.Equal("Live subtitle test", doc.RootElement.GetProperty("translatedText").GetString());
    }
}
