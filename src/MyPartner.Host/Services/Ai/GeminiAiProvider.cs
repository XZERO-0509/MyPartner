using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using MyPartner.Core.Ai;
using MyPartner.Core.Security;

namespace MyPartner.Host.Services.Ai;

/// <summary>
/// Google Gemini REST provider with <c>x-goog-api-key</c> header auth, SSE streaming,
/// Vision (<c>inlineData</c>), and native <c>google_search</c> web grounding.
/// </summary>
internal sealed class GeminiAiProvider : IAiProvider, IDisposable
{
    private const string ApiBase = "https://generativelanguage.googleapis.com/v1beta/models";
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public GeminiAiProvider(HttpMessageHandler? handler = null)
    {
        _ownsHttp = handler is null;
        HttpMessageHandler effective = handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(10),
        };
        _http = new HttpClient(effective, disposeHandler: handler is null)
        {
            Timeout = TimeSpan.FromMinutes(3),
        };
    }

    public string ProviderId => "gemini";
    public bool SupportsWebSearch => true;
    public bool RequiresNetwork => true;
    public bool SupportsVision(AiExecutionRequest request) => true;

    public async IAsyncEnumerable<AiStreamChunk> StreamAsync(
        AiExecutionRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ApiKey))
        {
            throw new InvalidOperationException("Gemini API key is not configured. Add it in Settings → AI Provider & Offline.");
        }

        string safeModel = Uri.EscapeDataString(string.IsNullOrWhiteSpace(request.Model) ? "gemini-3.5-flash" : request.Model.Trim());
        string endpoint = $"{ApiBase}/{safeModel}:streamGenerateContent?alt=sse";

        object payload = BuildRequestPayload(request);
        string jsonBody = JsonSerializer.Serialize(payload);

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(jsonBody, Encoding.UTF8, "application/json"),
        };
        httpRequest.Headers.TryAddWithoutValidation("x-goog-api-key", request.ApiKey.Trim());

        using HttpResponseMessage response = await _http
            .SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            string errBody = await SafeReadBodySnippetAsync(response, cancellationToken).ConfigureAwait(false);
            string safeErr = AiEndpointValidator.RedactSecrets(errBody, request.ApiKey);
            throw new HttpRequestException(
                $"Gemini API returned HTTP {(int)response.StatusCode}: {safeErr}",
                inner: null,
                statusCode: response.StatusCode);
        }

        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        List<AiCitation> seenCitations = [];
        HashSet<string> seenUrls = new(StringComparer.OrdinalIgnoreCase);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                break;
            }

            if (!line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            string dataJson = line[5..].Trim();
            if (string.IsNullOrEmpty(dataJson) || dataJson == "[DONE]")
            {
                continue;
            }

            string? delta = null;
            List<AiCitation>? newCites = null;

            using JsonDocument doc = JsonDocument.Parse(dataJson);
            if (doc.RootElement.TryGetProperty("candidates", out JsonElement candidates) &&
                candidates.ValueKind == JsonValueKind.Array &&
                candidates.GetArrayLength() > 0)
            {
                JsonElement cand = candidates[0];
                if (cand.TryGetProperty("content", out JsonElement content) &&
                    content.TryGetProperty("parts", out JsonElement parts) &&
                    parts.ValueKind == JsonValueKind.Array)
                {
                    var sb = new StringBuilder();
                    foreach (JsonElement part in parts.EnumerateArray())
                    {
                        if (part.TryGetProperty("thought", out JsonElement thoughtEl) &&
                            thoughtEl.ValueKind == JsonValueKind.True)
                        {
                            continue;
                        }

                        if (part.TryGetProperty("text", out JsonElement textEl) &&
                            textEl.ValueKind == JsonValueKind.String)
                        {
                            sb.Append(textEl.GetString());
                        }
                    }

                    if (sb.Length > 0)
                    {
                        delta = sb.ToString();
                    }
                }

                if (cand.TryGetProperty("groundingMetadata", out JsonElement grounding) &&
                    grounding.TryGetProperty("groundingChunks", out JsonElement chunks) &&
                    chunks.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement chunk in chunks.EnumerateArray())
                    {
                        if (chunk.TryGetProperty("web", out JsonElement web) &&
                            web.ValueKind == JsonValueKind.Object)
                        {
                            string? uri = web.TryGetProperty("uri", out JsonElement uEl) && uEl.ValueKind == JsonValueKind.String
                                ? uEl.GetString()
                                : null;
                            string? title = web.TryGetProperty("title", out JsonElement tEl) && tEl.ValueKind == JsonValueKind.String
                                ? tEl.GetString()
                                : null;

                            if (!string.IsNullOrWhiteSpace(uri) &&
                                BridgeSecurityGuard.IsAllowedExternalLink(uri) &&
                                seenUrls.Add(uri))
                            {
                                var cite = new AiCitation(string.IsNullOrWhiteSpace(title) ? uri : title.Trim(), uri);
                                seenCitations.Add(cite);
                                newCites ??= [];
                                newCites.Add(cite);
                            }
                        }
                    }
                }
            }

            if (delta is not null || newCites is not null)
            {
                yield return new AiStreamChunk(
                    DeltaText: delta,
                    Citations: seenCitations.Count > 0 ? seenCitations.ToArray() : null,
                    Done: false);
            }
        }

        yield return new AiStreamChunk(
            DeltaText: null,
            Citations: seenCitations.Count > 0 ? seenCitations.ToArray() : null,
            Done: true);
    }

    public static readonly string[] DefaultPresetModels =
    [
        "gemini-3.5-flash",
        "gemini-3.6-flash",
        "gemini-3.5-flash-lite",
        "gemini-4-hydrogen",
        "gemini-3.8-flash",
        "gemini-4-neon",
        "gemini-4-carbon",
        "gemini-3.1-pro-preview",
        "gemini-2.5-pro",
    ];

    public static readonly string[] FallbackChatModels =
    [
        "gemini-3.6-flash",
        "gemini-3.5-flash",
        "gemini-3.5-flash-lite",
        "gemini-4-hydrogen",
        "gemini-3.1-flash-lite",
    ];

    private static readonly string[] NonChatModelTokens =
    [
        "embedding",
        "aqa",
        "-tts",
        "image",
        "imagen",
        "veo",
        "lyria",
        "transcribe",
        "robotics",
        "computer-use",
        "deep-research",
        "nano-banana",
        "antigravity",
        "omni",
        "learnlm",
        "audio",
    ];

    internal static IReadOnlyList<string> BuildCandidateModels(string? primaryModel)
    {
        List<string> candidates = [];
        if (!string.IsNullOrWhiteSpace(primaryModel))
        {
            candidates.Add(primaryModel.Trim());
        }

        foreach (string fb in FallbackChatModels)
        {
            if (!candidates.Contains(fb, StringComparer.OrdinalIgnoreCase))
            {
                candidates.Add(fb);
            }
        }

        if (candidates.Count == 0)
        {
            candidates.Add("gemini-3.5-flash");
        }

        return candidates;
    }

    internal static bool IsChatCapableGeminiModel(string? modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            return false;
        }

        foreach (string token in NonChatModelTokens)
        {
            if (modelId.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(string? apiKey, CancellationToken cancellationToken = default)
    {
        (bool liveOk, IReadOnlyList<string> live) = await ListLiveModelsAsync(apiKey, cancellationToken).ConfigureAwait(false);
        if (!liveOk)
        {
            return DefaultPresetModels;
        }

        HashSet<string> discovered = new(StringComparer.OrdinalIgnoreCase);
        List<string> ordered = [];
        foreach (string preset in DefaultPresetModels)
        {
            if (discovered.Add(preset))
            {
                ordered.Add(preset);
            }
        }

        foreach (string clean in live)
        {
            if (discovered.Add(clean))
            {
                ordered.Add(clean);
            }
        }

        return ordered;
    }

    public async Task<(bool LiveOk, IReadOnlyList<string> Models)> ListLiveModelsAsync(
        string? apiKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return (false, []);
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, ApiBase);
        req.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey.Trim());
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(8000));

        try
        {
            using HttpResponseMessage res = await _http.SendAsync(req, timeoutCts.Token).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode)
            {
                return (false, []);
            }

            string json = await res.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("models", out JsonElement modelsEl) ||
                modelsEl.ValueKind != JsonValueKind.Array)
            {
                return (false, []);
            }

            HashSet<string> discovered = new(StringComparer.OrdinalIgnoreCase);
            List<string> results = [];
            foreach (JsonElement modelEl in modelsEl.EnumerateArray())
            {
                string? name = modelEl.TryGetProperty("name", out JsonElement nEl) && nEl.ValueKind == JsonValueKind.String
                    ? nEl.GetString()
                    : null;
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                bool supportsGen = false;
                if (modelEl.TryGetProperty("supportedGenerationMethods", out JsonElement methodsEl) &&
                    methodsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement m in methodsEl.EnumerateArray())
                    {
                        if (m.ValueKind == JsonValueKind.String &&
                            string.Equals(m.GetString(), "generateContent", StringComparison.Ordinal))
                        {
                            supportsGen = true;
                            break;
                        }
                    }
                }

                if (!supportsGen)
                {
                    continue;
                }

                string clean = name.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
                    ? name["models/".Length..]
                    : name;
                if (IsChatCapableGeminiModel(clean) &&
                    discovered.Add(clean))
                {
                    results.Add(clean);
                }
            }

            return (true, results);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return (false, []);
        }
    }

    public async Task<(bool Ok, string Message)> TestConnectionAsync(
        AiExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.ApiKey))
        {
            return (false, "Missing Gemini API key.");
        }

        IReadOnlyList<string> candidates = BuildCandidateModels(
            string.IsNullOrWhiteSpace(request.Model) ? "gemini-3.5-flash" : request.Model.Trim());

        const string pingJson = "{\"contents\":[{\"role\":\"user\",\"parts\":[{\"text\":\"hi\"}]}],\"generationConfig\":{\"maxOutputTokens\":8}}";
        string lastError = "Connection failed.";

        foreach (string candidate in candidates)
        {
            string safeModel = Uri.EscapeDataString(candidate);
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{ApiBase}/{safeModel}:generateContent")
            {
                Content = new StringContent(pingJson, Encoding.UTF8, "application/json"),
            };
            req.Headers.TryAddWithoutValidation("x-goog-api-key", request.ApiKey.Trim());

            try
            {
                using HttpResponseMessage res = await _http.SendAsync(req, cancellationToken).ConfigureAwait(false);
                if (res.IsSuccessStatusCode)
                {
                    return (true, $"Connected cleanly to Gemini ({candidate}).");
                }

                string body = await SafeReadBodySnippetAsync(res, cancellationToken).ConfigureAwait(false);
                lastError = $"HTTP {(int)res.StatusCode}: {AiEndpointValidator.RedactSecrets(body, request.ApiKey)}";

                if (res.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.TooManyRequests))
                {
                    return (false, lastError);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                return (false, AiEndpointValidator.RedactSecrets(ex.Message, request.ApiKey));
            }
        }

        return (false, lastError);
    }

    internal static object BuildRequestPayload(AiExecutionRequest request)
    {
        List<object> contents = [];
        foreach (AiConversationTurn turn in request.Turns)
        {
            string role = turn.Role == "assistant" ? "model" : "user";
            List<object> parts = [];
            if (!string.IsNullOrEmpty(turn.Content))
            {
                parts.Add(new { text = turn.Content });
            }

            if (turn.ImagePngBytes is { Length: > 0 })
            {
                parts.Add(new
                {
                    inlineData = new
                    {
                        mimeType = "image/png",
                        data = Convert.ToBase64String(turn.ImagePngBytes),
                    },
                });
            }

            if (parts.Count > 0)
            {
                contents.Add(new { role, parts });
            }
        }

        Dictionary<string, object> root = new()
        {
            ["contents"] = contents,
        };

        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            root["systemInstruction"] = new
            {
                parts = new[] { new { text = request.SystemPrompt } },
            };
        }

        if (request.WebSearch)
        {
            root["tools"] = new object[]
            {
                new Dictionary<string, object> { ["google_search"] = new { } },
            };
        }

        Dictionary<string, object> generationConfig = new()
        {
            ["temperature"] = Math.Clamp(request.Temperature, 0.0, 1.5),
            ["maxOutputTokens"] = Math.Clamp(request.MaxOutputTokens, 512, 8192),
        };

        string normalizedModel = (request.Model ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedModel.StartsWith("gemini-3", StringComparison.Ordinal) ||
            normalizedModel.StartsWith("gemini-4", StringComparison.Ordinal))
        {
            string? thinkingLevel = request.ThinkingLevel switch
            {
                "low" => "low",
                "medium" => "medium",
                "high" => "high",
                _ => null,
            };
            if (!string.IsNullOrEmpty(thinkingLevel))
            {
                generationConfig["thinkingConfig"] = new Dictionary<string, object>
                {
                    ["thinkingLevel"] = thinkingLevel,
                };
            }
        }
        else if (normalizedModel.StartsWith("gemini-2.5", StringComparison.Ordinal))
        {
            int? budget = request.ThinkingLevel switch
            {
                "off" => normalizedModel.Contains("pro", StringComparison.Ordinal) ? 128 : 0,
                "low" => 1024,
                "medium" => 4096,
                "high" => 16384,
                _ => null,
            };
            if (budget.HasValue)
            {
                generationConfig["thinkingConfig"] = new Dictionary<string, object>
                {
                    ["thinkingBudget"] = budget.Value,
                };
            }
        }

        root["generationConfig"] = generationConfig;

        return root;
    }

    private static async Task<string> SafeReadBodySnippetAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            string raw = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return raw.Length > 280 ? raw[..280] : raw;
        }
        catch
        {
            return response.ReasonPhrase ?? "Request error";
        }
    }

    public void Dispose()
    {
        if (_ownsHttp)
        {
            _http.Dispose();
        }
    }
}
