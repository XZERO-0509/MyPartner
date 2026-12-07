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

    [Fact]
    public void TierResolver_ReflectsSubscriptionAndDeviceAvailabilityAcrossProviders()
    {
        // 1. Gemini Flash-only key locks complex tier while unlocking everyday + deep
        HostSettingsSnapshot settings = HostSettingsSnapshot.Default with { AiActiveCloudProvider = "gemini" };
        IReadOnlyList<AiTierAvailability> flashOnly = AiTierResolver.ResolveTiers(
            settings,
            networkOnline: true,
            geminiHasKey: true,
            geminiLiveOk: true,
            liveGeminiModels: ["gemini-2.5-flash", "gemini-2.5-flash-lite"],
            openAiHasKey: false,
            openAiLiveOk: false,
            liveOpenAiModels: [],
            ollamaRunning: false,
            ollamaModels: []);

        Assert.True(flashOnly.Single(t => t.TierId == "auto").Unlocked);
        Assert.True(flashOnly.Single(t => t.TierId == "everyday").Unlocked);
        Assert.True(flashOnly.Single(t => t.TierId == "deep").Unlocked);
        Assert.False(flashOnly.Single(t => t.TierId == "complex").Unlocked);

        // 2. Gemini key with Pro model unlocks all 4 tiers
        IReadOnlyList<AiTierAvailability> fullGemini = AiTierResolver.ResolveTiers(
            settings,
            networkOnline: true,
            geminiHasKey: true,
            geminiLiveOk: true,
            liveGeminiModels: ["gemini-2.5-flash", "gemini-2.5-pro"],
            openAiHasKey: false,
            openAiLiveOk: false,
            liveOpenAiModels: [],
            ollamaRunning: false,
            ollamaModels: []);

        Assert.All(fullGemini, t => Assert.True(t.Unlocked));
        Assert.Equal("gemini-2.5-pro", fullGemini.Single(t => t.TierId == "complex").ModelId);

        // 3. OpenAI-Compatible with gpt-4o-mini, gpt-4o, and o3-mini maps every tier cleanly
        HostSettingsSnapshot openAiSettings = settings with { AiActiveCloudProvider = "openaiCompat" };
        IReadOnlyList<AiTierAvailability> fullOpenAi = AiTierResolver.ResolveTiers(
            openAiSettings,
            networkOnline: true,
            geminiHasKey: false,
            geminiLiveOk: false,
            liveGeminiModels: [],
            openAiHasKey: true,
            openAiLiveOk: true,
            liveOpenAiModels: ["gpt-4o-mini", "gpt-4o", "o3-mini"],
            ollamaRunning: false,
            ollamaModels: []);

        Assert.All(fullOpenAi, t => Assert.True(t.Unlocked));
        Assert.Equal("gpt-4o-mini", fullOpenAi.Single(t => t.TierId == "everyday").ModelId);
        Assert.Equal("gpt-4o", fullOpenAi.Single(t => t.TierId == "deep").ModelId);
        Assert.Equal("o3-mini", fullOpenAi.Single(t => t.TierId == "complex").ModelId);

        // 4. Ollama local gating: small model unlocks everyday only; pulling 7B + coder 14B unlocks deep + complex
        HostSettingsSnapshot offlineSettings = settings with { AiRoutingMode = "offlineOnly" };
        IReadOnlyList<AiTierAvailability> smallLocal = AiTierResolver.ResolveTiers(
            offlineSettings,
            networkOnline: false,
            geminiHasKey: false,
            geminiLiveOk: false,
            liveGeminiModels: [],
            openAiHasKey: false,
            openAiLiveOk: false,
            liveOpenAiModels: [],
            ollamaRunning: true,
            ollamaModels: ["gemma3:4b"]);

        Assert.True(smallLocal.Single(t => t.TierId == "everyday").Unlocked);
        Assert.False(smallLocal.Single(t => t.TierId == "deep").Unlocked);
        Assert.False(smallLocal.Single(t => t.TierId == "complex").Unlocked);

        IReadOnlyList<AiTierAvailability> fullLocal = AiTierResolver.ResolveTiers(
            offlineSettings,
            networkOnline: false,
            geminiHasKey: false,
            geminiLiveOk: false,
            liveGeminiModels: [],
            openAiHasKey: false,
            openAiLiveOk: false,
            liveOpenAiModels: [],
            ollamaRunning: true,
            ollamaModels: ["gemma3:4b", "qwen2.5:7b", "qwen2.5-coder:14b"]);

        Assert.All(fullLocal, t => Assert.True(t.Unlocked));
        Assert.Equal("qwen2.5:7b", fullLocal.Single(t => t.TierId == "deep").ModelId);
        Assert.Equal("qwen2.5-coder:14b", fullLocal.Single(t => t.TierId == "complex").ModelId);

        // 5. Smart Auto prompt classification chooses lightweight vs complex model appropriately
        string casualModel = AiTierResolver.ResolveModelForPrompt(
            settings with { AiModelTier = "auto" },
            "gemini",
            fullGemini,
            mode: "chat",
            prompt: "Selamat pagi, apa kabar?",
            webSearch: false,
            hasImage: false);
        string codingModel = AiTierResolver.ResolveModelForPrompt(
            settings with { AiModelTier = "auto" },
            "gemini",
            fullGemini,
            mode: "chat",
            prompt: "Debug this C# async exception stack trace:\n```csharp\nawait Foo();\n```",
            webSearch: false,
            hasImage: false);

        Assert.Equal("gemini-2.5-flash", casualModel);
        Assert.Equal("gemini-2.5-pro", codingModel);
    }

    [Fact]
    public async Task Router_MissingGeminiKeyAndOllamaDown_ThrowsActionableIndonesianMessage()
    {
        using var gemini = new GeminiAiProvider(new StubHttpHandler((_, _) => throw new InvalidOperationException("Unused")));
        using var openAi = new OpenAiCompatibleProvider(new StubHttpHandler((_, _) => throw new InvalidOperationException("Unused")), skipDnsCheckForMock: true);
        using var ollama = new OllamaLocalProvider(new StubHttpHandler((_, _) =>
            throw new HttpRequestException("No connection could be made because the target machine actively refused it.")));
        using var router = new AiProviderRouter(
            gemini,
            openAi,
            ollama,
            isNetworkAvailable: () => true);

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (AiRoutedChunk _ in router.RouteStreamAsync(
                HostSettingsSnapshot.Default with { AiRoutingMode = "auto", AiActiveCloudProvider = "gemini" },
                geminiKey: null,
                openAiKey: null,
                systemPrompt: "sys",
                turns: [new AiConversationTurn("user", "tolong jelaskan algebra")],
                webSearchRequested: false))
            {
            }
        });

        Assert.Contains("Gemini API key belum diatur", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Settings", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GeminiProvider_UsesThinkingLevelForGemini4_BudgetForGemini25_AndSkipsThoughtParts()
    {
        var capturedBodies = new List<string>();
        using var handler = new StubHttpHandler(async (req, ct) =>
        {
            string body = await req.Content!.ReadAsStringAsync(ct);
            capturedBodies.Add(body);
            string sse =
                "data: {\"candidates\":[{\"content\":{\"parts\":[{\"thought\":true,\"text\":\"internal chain\"},{\"text\":\"Jawaban bersih\"}]}}]}\n\n";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(sse, System.Text.Encoding.UTF8, "text/event-stream"),
            };
        });
        using var provider = new GeminiAiProvider(handler);

        var chunks4 = new List<AiStreamChunk>();
        await foreach (AiStreamChunk c in provider.StreamAsync(new AiExecutionRequest(
            "gemini",
            "gemini-4-neon",
            "sys",
            [new AiConversationTurn("user", "hi")],
            WebSearch: false,
            ApiKey: "fake-key",
            ThinkingLevel: "medium")))
        {
            chunks4.Add(c);
        }

        await foreach (AiStreamChunk _ in provider.StreamAsync(new AiExecutionRequest(
            "gemini",
            "gemini-2.5-pro",
            "sys",
            [new AiConversationTurn("user", "hi")],
            WebSearch: false,
            ApiKey: "fake-key",
            ThinkingLevel: "medium")))
        {
        }

        Assert.Equal("Jawaban bersih", string.Concat(chunks4.Select(c => c.DeltaText)));
        Assert.Equal(2, capturedBodies.Count);
        Assert.Contains("\"thinkingLevel\":\"medium\"", capturedBodies[0], StringComparison.Ordinal);
        Assert.DoesNotContain("thinkingBudget", capturedBodies[0], StringComparison.Ordinal);
        Assert.Contains("\"thinkingBudget\":4096", capturedBodies[1], StringComparison.Ordinal);
        Assert.DoesNotContain("thinkingLevel", capturedBodies[1], StringComparison.Ordinal);
    }

    [Fact]
    public void TierResolver_MapsGemini4HydrogenNeonCarbonModels()
    {
        IReadOnlyList<AiTierAvailability> g4 = AiTierResolver.ResolveTiers(
            HostSettingsSnapshot.Default with { AiActiveCloudProvider = "gemini" },
            networkOnline: true,
            geminiHasKey: true,
            geminiLiveOk: true,
            liveGeminiModels: ["gemini-4-hydrogen", "gemini-4-neon", "gemini-4-carbon"],
            openAiHasKey: false,
            openAiLiveOk: false,
            liveOpenAiModels: [],
            ollamaRunning: false,
            ollamaModels: []);

        Assert.Equal("gemini-4-hydrogen", g4.Single(t => t.TierId == "everyday").ModelId);
        Assert.Equal("gemini-4-neon", g4.Single(t => t.TierId == "deep").ModelId);
        Assert.Equal("gemini-4-carbon", g4.Single(t => t.TierId == "complex").ModelId);
    }

    [Fact]
    public async Task Router_Gemini404And429_AutomaticallyFallsBackToWorkingChatModel()
    {
        bool ollamaCalled = false;
        using var geminiHandler = new StubHttpHandler((req, _) =>
        {
            string url = req.RequestUri?.AbsoluteUri ?? string.Empty;
            if (url.Contains("gemini-2.5-flash", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
                {
                    Content = new StringContent("{\"error\":{\"code\":404,\"message\":\"Model deprecated\"}}", System.Text.Encoding.UTF8, "application/json"),
                });
            }

            if (url.Contains("gemini-3.6-flash", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    Content = new StringContent("{\"error\":{\"code\":429,\"message\":\"Quota limit 0\"}}", System.Text.Encoding.UTF8, "application/json"),
                });
            }

            if (url.Contains("gemini-3.5-flash", StringComparison.Ordinal))
            {
                string sse = "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Aljabar adalah cabang matematika.\"}]}}]}\n\n";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(sse, System.Text.Encoding.UTF8, "text/event-stream"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });
        using var ollamaHandler = new StubHttpHandler((_, _) =>
        {
            ollamaCalled = true;
            return Task.FromException<HttpResponseMessage>(new HttpRequestException("Offline"));
        });

        using var gemini = new GeminiAiProvider(geminiHandler);
        using var openAi = new OpenAiCompatibleProvider(new StubHttpHandler((_, _) => throw new InvalidOperationException("Unused")), skipDnsCheckForMock: true);
        using var ollama = new OllamaLocalProvider(ollamaHandler);
        using var router = new AiProviderRouter(gemini, openAi, ollama, isNetworkAvailable: () => true);

        var chunks = new List<AiRoutedChunk>();
        await foreach (AiRoutedChunk c in router.RouteStreamAsync(
            HostSettingsSnapshot.Default with { AiRoutingMode = "auto", AiActiveCloudProvider = "gemini", AiGeminiModel = "gemini-2.5-flash" },
            geminiKey: "AQ-test-key",
            openAiKey: null,
            systemPrompt: "sys",
            turns: [new AiConversationTurn("user", "jelaskan aljabar")],
            webSearchRequested: false,
            resolvedCloudModelOverride: "gemini-2.5-flash"))
        {
            chunks.Add(c);
        }

        Assert.False(ollamaCalled);
        Assert.Equal("Aljabar adalah cabang matematika.", string.Concat(chunks.Select(c => c.DeltaText)));
        Assert.Contains(chunks, c => c.UsedModel == "gemini-3.5-flash");
    }

    [Fact]
    public async Task GeminiProvider_ListLiveModels_ExcludesTtsImageAndSpecializedModels()
    {
        string modelsJson = """
            {
              "models": [
                { "name": "models/gemini-2.5-flash-preview-tts", "supportedGenerationMethods": ["generateContent"] },
                { "name": "models/gemini-2.5-flash-image", "supportedGenerationMethods": ["generateContent"] },
                { "name": "models/lyria-3.5", "supportedGenerationMethods": ["generateContent"] },
                { "name": "models/gemini-3.5-transcribe", "supportedGenerationMethods": ["generateContent"] },
                { "name": "models/gemini-robotics-er-2-preview", "supportedGenerationMethods": ["generateContent"] },
                { "name": "models/deep-research-preview-04-2026", "supportedGenerationMethods": ["generateContent"] },
                { "name": "models/gemini-3.6-flash", "supportedGenerationMethods": ["generateContent"] },
                { "name": "models/gemini-3.5-flash-lite", "supportedGenerationMethods": ["generateContent"] },
                { "name": "models/gemini-4-hydrogen", "supportedGenerationMethods": ["generateContent"] }
              ]
            }
            """;

        using var handler = new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(modelsJson, System.Text.Encoding.UTF8, "application/json"),
        }));
        using var provider = new GeminiAiProvider(handler);

        (bool liveOk, IReadOnlyList<string> liveModels) = await provider.ListLiveModelsAsync("AQ-test-key");

        Assert.True(liveOk);
        Assert.Equal(["gemini-3.6-flash", "gemini-3.5-flash-lite", "gemini-4-hydrogen"], liveModels);
    }

    private sealed class StubHttpHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }
}
