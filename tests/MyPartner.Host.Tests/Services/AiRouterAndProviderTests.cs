using System.Net;
using System.Net.Http;
using System.Text;
using MyPartner.Core.Ai;
using MyPartner.Host.Services;
using MyPartner.Host.Services.Ai;
using Xunit;

namespace MyPartner.Host.Tests.Services;

public sealed class AiRouterAndProviderTests
{
    [Fact]
    public async Task GeminiProvider_StreamsSseWithHeaderAuthAndParsesGroundingCitations()
    {
        HttpRequestMessage? captured = null;
        string? capturedBody = null;
        string sse = string.Join("\n",
            """data: {"candidates":[{"content":{"parts":[{"text":"Konbanwa "}]}}]}""",
            "",
            """data: {"candidates":[{"content":{"parts":[{"text":"sekai"}]},"groundingMetadata":{"groundingChunks":[{"web":{"uri":"https://example.com/jp","title":"Example JP"}},{"web":{"uri":"javascript:alert(1)","title":"Bad"}}]}}]}""",
            "",
            "data: [DONE]",
            "");

        using var handler = new StubHttpHandler(async (req, ct) =>
        {
            captured = req;
            capturedBody = await req.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(sse, Encoding.UTF8, "text/event-stream"),
            };
        });

        using var provider = new GeminiAiProvider(handler);
        var req = new AiExecutionRequest(
            "gemini",
            "gemini-2.5-flash",
            "Be concise",
            [new AiConversationTurn("user", "Say hello")],
            WebSearch: true,
            ApiKey: "AIzaSyTestHeaderSecret99");

        List<AiStreamChunk> chunks = [];
        await foreach (AiStreamChunk chunk in provider.StreamAsync(req))
        {
            chunks.Add(chunk);
        }

        Assert.NotNull(captured);
        Assert.DoesNotContain("AIzaSyTestHeaderSecret99", captured!.RequestUri!.AbsoluteUri);
        Assert.Equal("AIzaSyTestHeaderSecret99", captured.Headers.GetValues("x-goog-api-key").Single());
        Assert.Contains("\"google_search\"", capturedBody);

        string combined = string.Concat(chunks.Select(static c => c.DeltaText ?? string.Empty));
        Assert.Equal("Konbanwa sekai", combined);

        IReadOnlyList<AiCitation> finalCites = chunks.Last(static c => c.Citations is not null).Citations!;
        Assert.Single(finalCites);
        Assert.Equal("https://example.com/jp", finalCites[0].Url);
        Assert.Equal("Example JP", finalCites[0].Title);
    }

    [Fact]
    public async Task AutoOfflineFailover_RetriesOnOllamaBeforeFirstTokenAndMarksWebSearchDegraded()
    {
        using var failingCloudHandler = new StubHttpHandler((_, _) =>
            throw new HttpRequestException("Simulated DNS/network failure"));

        Uri? capturedOllamaUri = null;
        string ndjson = string.Join("\n",
            """{"message":{"role":"assistant","content":"Local "},"done":false}""",
            """{"message":{"role":"assistant","content":"Ollama reply"},"done":true}""",
            "");

        using var ollamaHandler = new StubHttpHandler((req, _) =>
        {
            capturedOllamaUri = req.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(ndjson, Encoding.UTF8, "application/x-ndjson"),
            });
        });

        using var gemini = new GeminiAiProvider(failingCloudHandler);
        using var openAi = new OpenAiCompatibleProvider(failingCloudHandler, skipDnsCheckForMock: true);
        using var ollama = new OllamaLocalProvider(ollamaHandler);
        using var router = new AiProviderRouter(
            gemini,
            openAi,
            ollama,
            isNetworkAvailable: () => true,
            subscribeNetworkEvents: false);

        HostSettingsSnapshot settings = HostSettingsSnapshot.Default with
        {
            AiActiveCloudProvider = "gemini",
            AiRoutingMode = "auto",
            AiOllamaModel = "gemma3:4b",
            AiOllamaPort = 11434,
        };

        List<AiRoutedChunk> results = [];
        await foreach (AiRoutedChunk chunk in router.RouteStreamAsync(
            settings,
            geminiKey: "AIzaSy-Valid-Key-1234",
            openAiKey: null,
            systemPrompt: "Helpful assistant",
            turns: [new AiConversationTurn("user", "Latest Rust release?")],
            webSearchRequested: true))
        {
            results.Add(chunk);
        }

        Assert.NotNull(capturedOllamaUri);
        Assert.Equal("127.0.0.1", capturedOllamaUri!.Host);
        Assert.Equal(11434, capturedOllamaUri.Port);

        string text = string.Concat(results.Select(static r => r.DeltaText ?? string.Empty));
        Assert.Equal("Local Ollama reply", text);
        Assert.All(results, r =>
        {
            Assert.Equal("ollama", r.UsedProvider);
            Assert.True(r.IsOfflineFallback);
            Assert.True(r.WebSearchDegraded);
        });
    }

    [Fact]
    public async Task Router_UsesOcrFallbackWhenOfflineModelLacksVision()
    {
        string? capturedOllamaBody = null;
        using var gemini = new GeminiAiProvider(new StubHttpHandler((_, _) => throw new InvalidOperationException("Unused")));
        using var openAi = new OpenAiCompatibleProvider(new StubHttpHandler((_, _) => throw new InvalidOperationException("Unused")), skipDnsCheckForMock: true);
        using var ollama = new OllamaLocalProvider(new StubHttpHandler(async (req, ct) =>
        {
            capturedOllamaBody = await req.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"message":{"content":"Explained Japanese slide"},"done":true}""" + "\n", Encoding.UTF8),
            };
        }));

        using var router = new AiProviderRouter(
            gemini,
            openAi,
            ollama,
            isNetworkAvailable: () => false,
            ocrFallback: (_, _) => Task.FromResult("第3章 アルゴリズム入門"),
            subscribeNetworkEvents: false);

        HostSettingsSnapshot settings = HostSettingsSnapshot.Default with
        {
            AiRoutingMode = "offlineOnly",
            AiOllamaModel = "qwen2.5:7b", // Text-only model
        };

        List<AiRoutedChunk> chunks = [];
        await foreach (AiRoutedChunk c in router.RouteStreamAsync(
            settings,
            null,
            null,
            "Explain slide",
            [new AiConversationTurn("user", "Explain this", ImagePngBytes: [1, 2, 3, 4])],
            webSearchRequested: false))
        {
            chunks.Add(c);
        }

        Assert.NotNull(capturedOllamaBody);
        using var bodyDoc = System.Text.Json.JsonDocument.Parse(capturedOllamaBody!);
        string? userContent = bodyDoc.RootElement.GetProperty("messages")[1].GetProperty("content").GetString();
        Assert.Contains("第3章 アルゴリズム入門", userContent);
        Assert.Equal("Explained Japanese slide", string.Concat(chunks.Select(static c => c.DeltaText ?? string.Empty)));
    }

    [Fact]
    public void ActionBlockParser_ExtractsValidActionsAndStripsFenceFromText()
    {
        string raw = """
            Here is your summary.

            ```mypartner-actions
            [
              {"kind":"saveNote","label":"Save to Notes","params":{"title":"Lecture 1","content":"Summary"}},
              {"kind":"evilShell","label":"Nope","params":{}}
            ]
            ```
            """;

        (string cleaned, IReadOnlyList<AiProposedAction> actions) = AiActionBlockParser.ExtractActions(raw);
        Assert.Equal("Here is your summary.", cleaned);
        Assert.Single(actions);
        Assert.Equal("saveNote", actions[0].Kind);
        Assert.Equal("Lecture 1", actions[0].Params["title"]);
    }

    [Fact]
    public async Task GeminiProvider_IncludesGenerationAndThinkingConfigAndListsLiveModels()
    {
        string? capturedBody = null;
        string modelsJson = """
            {
              "models": [
                { "name": "models/gemini-2.5-pro", "supportedGenerationMethods": ["generateContent"] },
                { "name": "models/gemini-custom-neon", "supportedGenerationMethods": ["generateContent"] },
                { "name": "models/text-embedding-004", "supportedGenerationMethods": ["embedContent"] }
              ]
            }
            """;

        using var handler = new StubHttpHandler(async (req, ct) =>
        {
            if (req.Method == HttpMethod.Get)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(modelsJson, Encoding.UTF8, "application/json"),
                };
            }

            capturedBody = await req.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"ok\"}]}}]}\n\ndata: [DONE]\n", Encoding.UTF8, "text/event-stream"),
            };
        });

        using var provider = new GeminiAiProvider(handler);
        IReadOnlyList<string> liveModels = await provider.ListModelsAsync("AIzaSyKey");
        Assert.Contains("gemini-custom-neon", liveModels);
        Assert.DoesNotContain("text-embedding-004", liveModels);

        var execReq = new AiExecutionRequest(
            "gemini",
            "gemini-2.5-pro",
            "Sys",
            [new AiConversationTurn("user", "Prove it")],
            ApiKey: "AIzaSyKey",
            Temperature: 1.1,
            MaxOutputTokens: 6144,
            ThinkingLevel: "high");

        await foreach (var _ in provider.StreamAsync(execReq)) { }

        Assert.NotNull(capturedBody);
        using var doc = System.Text.Json.JsonDocument.Parse(capturedBody!);
        var genCfg = doc.RootElement.GetProperty("generationConfig");
        Assert.Equal(1.1, genCfg.GetProperty("temperature").GetDouble(), 2);
        Assert.Equal(6144, genCfg.GetProperty("maxOutputTokens").GetInt32());
        Assert.Equal(16384, genCfg.GetProperty("thinkingConfig").GetProperty("thinkingBudget").GetInt32());
    }

    private sealed class StubHttpHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }
}
