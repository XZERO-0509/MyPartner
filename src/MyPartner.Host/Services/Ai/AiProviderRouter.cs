using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.CompilerServices;
using System.Text;
using MyPartner.Core.Ai;

namespace MyPartner.Host.Services.Ai;

internal sealed record AiRoutedChunk(
    string? DeltaText,
    IReadOnlyList<AiCitation>? Citations,
    bool Done,
    string UsedProvider,
    string UsedModel,
    bool IsOfflineFallback,
    bool WebSearchDegraded);

/// <summary>
/// Routes AI completions between Cloud (<c>gemini</c> / <c>openaiCompat</c>) and 100% offline <c>ollama</c>,
/// monitoring network availability and performing automatic pre-token failover in <c>auto</c> mode.
/// </summary>
internal sealed class AiProviderRouter : IDisposable
{
    private readonly GeminiAiProvider _gemini;
    private readonly OpenAiCompatibleProvider _openAi;
    private readonly OllamaLocalProvider _ollama;
    private readonly Func<bool> _isNetworkAvailable;
    private readonly Func<byte[], CancellationToken, Task<string>> _ocrFallback;
    private bool _subscribedNetworkEvent;

    public AiProviderRouter(
        GeminiAiProvider gemini,
        OpenAiCompatibleProvider openAi,
        OllamaLocalProvider ollama,
        Func<bool>? isNetworkAvailable = null,
        Func<byte[], CancellationToken, Task<string>>? ocrFallback = null,
        bool subscribeNetworkEvents = true)
    {
        _gemini = gemini ?? throw new ArgumentNullException(nameof(gemini));
        _openAi = openAi ?? throw new ArgumentNullException(nameof(openAi));
        _ollama = ollama ?? throw new ArgumentNullException(nameof(ollama));
        _isNetworkAvailable = isNetworkAvailable ?? (() => NetworkInterface.GetIsNetworkAvailable());
        _ocrFallback = ocrFallback ?? OfflineOcrHelper.ExtractTextFromPngAsync;

        if (subscribeNetworkEvents)
        {
            NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
            _subscribedNetworkEvent = true;
        }
    }

    public event EventHandler? ConnectivityChanged;

    public bool IsNetworkOnline()
    {
        try
        {
            return _isNetworkAvailable();
        }
        catch
        {
            return false;
        }
    }

    public async IAsyncEnumerable<AiRoutedChunk> RouteStreamAsync(
        HostSettingsSnapshot settings,
        string? geminiKey,
        string? openAiKey,
        string systemPrompt,
        IReadOnlyList<AiConversationTurn> turns,
        bool webSearchRequested,
        [EnumeratorCancellation] CancellationToken cancellationToken = default,
        string? resolvedCloudModelOverride = null,
        string? resolvedOllamaModelOverride = null)
    {
        bool online = IsNetworkOnline();
        string routingMode = settings.AiRoutingMode;

        IAiProvider cloudProvider = settings.AiActiveCloudProvider == "openaiCompat" ? _openAi : _gemini;
        AiExecutionRequest cloudRequest = BuildExecutionRequest(cloudProvider.ProviderId, settings, geminiKey, openAiKey, systemPrompt, turns, webSearchRequested, resolvedCloudModelOverride);
        AiExecutionRequest ollamaRequest = BuildExecutionRequest("ollama", settings, geminiKey, openAiKey, systemPrompt, turns, webSearch: false, resolvedOllamaModelOverride);

        if (routingMode == "offlineOnly")
        {
            await foreach (AiRoutedChunk chunk in ExecuteWithVisionOcrFallbackAsync(_ollama, ollamaRequest, isOfflineFallback: false, webSearchRequested, cancellationToken).ConfigureAwait(false))
            {
                yield return chunk;
            }

            yield break;
        }

        if (routingMode == "auto" && !online)
        {
            await foreach (AiRoutedChunk chunk in ExecuteWithVisionOcrFallbackAsync(_ollama, ollamaRequest, isOfflineFallback: true, webSearchRequested, cancellationToken).ConfigureAwait(false))
            {
                yield return chunk;
            }

            yield break;
        }

        // Try active cloud provider first; for Gemini pre-token 404/429 errors, try working chat fallback models
        // before considering automatic Ollama failover.
        bool emittedAnyDelta = false;
        bool shouldFailoverToOllama = false;
        Exception? cloudFailure = null;

        IReadOnlyList<string> candidateModels = cloudProvider.ProviderId == "gemini"
            ? GeminiAiProvider.BuildCandidateModels(cloudRequest.Model)
            : [cloudRequest.Model];

        for (int attemptIdx = 0; attemptIdx < candidateModels.Count; attemptIdx++)
        {
            AiExecutionRequest attemptRequest = cloudProvider.ProviderId == "gemini"
                ? cloudRequest with { Model = candidateModels[attemptIdx] }
                : cloudRequest;
            bool hasMoreGeminiFallbacks = cloudProvider.ProviderId == "gemini" && attemptIdx < candidateModels.Count - 1;

            IAsyncEnumerator<AiRoutedChunk>? enumerator = null;
            bool retryNextGeminiModel = false;
            try
            {
                enumerator = ExecuteWithVisionOcrFallbackAsync(
                    cloudProvider,
                    attemptRequest,
                    isOfflineFallback: false,
                    webSearchRequested,
                    cancellationToken).GetAsyncEnumerator(cancellationToken);

                while (true)
                {
                    AiRoutedChunk current;
                    try
                    {
                        if (!await enumerator.MoveNextAsync().ConfigureAwait(false))
                        {
                            break;
                        }

                        current = enumerator.Current;
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (HttpRequestException httpEx) when (
                        hasMoreGeminiFallbacks &&
                        !emittedAnyDelta &&
                        httpEx.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.TooManyRequests)
                    {
                        cloudFailure = httpEx;
                        retryNextGeminiModel = true;
                        break;
                    }
                    catch (Exception ex) when (IsTransientOrNetworkFailure(ex, settings, cloudProvider.ProviderId, geminiKey))
                    {
                        cloudFailure = ex;
                        if (routingMode == "auto" && !emittedAnyDelta)
                        {
                            shouldFailoverToOllama = true;
                            break;
                        }

                        throw;
                    }

                    if (!string.IsNullOrEmpty(current.DeltaText))
                    {
                        emittedAnyDelta = true;
                    }

                    cloudFailure = null;
                    yield return current;
                }
            }
            finally
            {
                if (enumerator is not null)
                {
                    await enumerator.DisposeAsync().ConfigureAwait(false);
                }
            }

            if (retryNextGeminiModel)
            {
                continue;
            }

            if (!shouldFailoverToOllama)
            {
                cloudFailure = null;
            }

            break;
        }

        if (shouldFailoverToOllama)
        {
            IAsyncEnumerator<AiRoutedChunk>? ollamaEnumerator = null;
            try
            {
                ollamaEnumerator = ExecuteWithVisionOcrFallbackAsync(
                    _ollama,
                    ollamaRequest,
                    isOfflineFallback: true,
                    webSearchRequested,
                    cancellationToken).GetAsyncEnumerator(cancellationToken);

                while (true)
                {
                    AiRoutedChunk chunk;
                    try
                    {
                        if (!await ollamaEnumerator.MoveNextAsync().ConfigureAwait(false))
                        {
                            break;
                        }

                        chunk = ollamaEnumerator.Current;
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ollamaEx)
                    {
                        if (cloudProvider.ProviderId == "gemini" && string.IsNullOrWhiteSpace(geminiKey))
                        {
                            throw new InvalidOperationException(
                                $"Gemini API key belum diatur dan Ollama lokal (port {ollamaRequest.OllamaPort}) tidak berjalan. " +
                                "Buka Settings → AI Engine untuk memasukkan Gemini API key, atau jalankan Ollama.",
                                ollamaEx);
                        }

                        if (cloudFailure is not null)
                        {
                            throw new InvalidOperationException(
                                $"AI Cloud ({cloudProvider.ProviderId}) gagal ({cloudFailure.Message}) dan Ollama lokal (port {ollamaRequest.OllamaPort}) tidak berjalan. " +
                                "Periksa koneksi internet atau API key di Settings.",
                                ollamaEx);
                        }

                        throw;
                    }

                    yield return chunk;
                }
            }
            finally
            {
                if (ollamaEnumerator is not null)
                {
                    await ollamaEnumerator.DisposeAsync().ConfigureAwait(false);
                }
            }

            yield break;
        }

        if (cloudFailure is not null)
        {
            throw cloudFailure;
        }
    }

    public async Task<IReadOnlyList<string>> ListProviderModelsAsync(
        string providerId,
        HostSettingsSnapshot settings,
        string? geminiKey,
        string? openAiKey,
        CancellationToken cancellationToken = default) =>
        providerId switch
        {
            "gemini" => await _gemini.ListModelsAsync(geminiKey, cancellationToken).ConfigureAwait(false),
            "openaiCompat" => await _openAi.ListModelsAsync(settings.AiOpenAiBaseUrl, openAiKey, cancellationToken).ConfigureAwait(false),
            "ollama" => await _ollama.ListModelsAsync(settings.AiOllamaPort, cancellationToken).ConfigureAwait(false),
            _ => throw new ArgumentException($"Unsupported provider '{providerId}'.", nameof(providerId)),
        };

    public async Task<(bool LiveOk, IReadOnlyList<string> Models)> ProbeLiveCloudModelsAsync(
        string providerId,
        HostSettingsSnapshot settings,
        string? geminiKey,
        string? openAiKey,
        CancellationToken cancellationToken = default) =>
        providerId switch
        {
            "gemini" => await _gemini.ListLiveModelsAsync(geminiKey, cancellationToken).ConfigureAwait(false),
            "openaiCompat" => await _openAi.ListLiveModelsAsync(settings.AiOpenAiBaseUrl, openAiKey, cancellationToken).ConfigureAwait(false),
            _ => (false, []),
        };

    public async Task<(bool Ok, string Message)> TestProviderAsync(
        string providerId,
        HostSettingsSnapshot settings,
        string? geminiKey,
        string? openAiKey,
        CancellationToken cancellationToken = default)
    {
        IAiProvider provider = providerId switch
        {
            "gemini" => _gemini,
            "openaiCompat" => _openAi,
            "ollama" => _ollama,
            _ => throw new ArgumentException($"Unsupported provider '{providerId}'.", nameof(providerId)),
        };

        AiExecutionRequest req = BuildExecutionRequest(
            providerId,
            settings,
            geminiKey,
            openAiKey,
            systemPrompt: string.Empty,
            turns: [],
            webSearch: false);
        return await provider.TestConnectionAsync(req, cancellationToken).ConfigureAwait(false);
    }

    private async IAsyncEnumerable<AiRoutedChunk> ExecuteWithVisionOcrFallbackAsync(
        IAiProvider provider,
        AiExecutionRequest request,
        bool isOfflineFallback,
        bool webSearchRequested,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        bool webSearchDegraded = webSearchRequested && !provider.SupportsWebSearch;
        AiExecutionRequest effectiveRequest = request;

        // If any turn has an image but the target provider/model cannot do native Vision, run local Windows OCR automatically.
        if (!provider.SupportsVision(request) && request.Turns.Any(static t => t.ImagePngBytes is { Length: > 0 }))
        {
            List<AiConversationTurn> converted = new(request.Turns.Count);
            foreach (AiConversationTurn turn in request.Turns)
            {
                if (turn.ImagePngBytes is { Length: > 0 })
                {
                    string ocrText = await _ocrFallback(turn.ImagePngBytes, cancellationToken).ConfigureAwait(false);
                    string augmented = string.IsNullOrWhiteSpace(ocrText)
                        ? $"{turn.Content}\n\n[Note: Image snip was captured, but no text could be recognized via offline Windows OCR.]"
                        : $"{turn.Content}\n\n[Extracted Screen-Snip Text via Offline Windows OCR]:\n{ocrText}";
                    converted.Add(new AiConversationTurn(turn.Role, augmented, null));
                }
                else
                {
                    converted.Add(turn);
                }
            }

            effectiveRequest = request with { Turns = converted };
        }

        await foreach (AiStreamChunk chunk in provider.StreamAsync(effectiveRequest, cancellationToken).ConfigureAwait(false))
        {
            yield return new AiRoutedChunk(
                chunk.DeltaText,
                chunk.Citations,
                chunk.Done,
                provider.ProviderId,
                effectiveRequest.Model,
                isOfflineFallback,
                webSearchDegraded);
        }
    }

    private static bool IsTransientOrNetworkFailure(
        Exception ex,
        HostSettingsSnapshot settings,
        string providerId,
        string? geminiKey)
    {
        if (ex is HttpRequestException || ex is TaskCanceledException)
        {
            return true;
        }

        // If Gemini is active without a key and user is in Auto mode with Ollama installed, allow graceful fallback.
        if (ex is InvalidOperationException &&
            providerId == "gemini" &&
            string.IsNullOrWhiteSpace(geminiKey) &&
            settings.AiRoutingMode == "auto")
        {
            return true;
        }

        return false;
    }

    private static AiExecutionRequest BuildExecutionRequest(
        string providerId,
        HostSettingsSnapshot settings,
        string? geminiKey,
        string? openAiKey,
        string systemPrompt,
        IReadOnlyList<AiConversationTurn> turns,
        bool webSearch,
        string? modelOverride = null)
    {
        double temp = Math.Clamp(settings.AiTemperaturePercent / 100.0, 0.0, 1.5);
        int maxTokens = Math.Clamp(settings.AiMaxOutputTokens, 512, 8192);
        string thinking = settings.AiThinkingLevel;
        string? overrideModel = string.IsNullOrWhiteSpace(modelOverride) ? null : modelOverride.Trim();

        return providerId switch
        {
            "gemini" => new AiExecutionRequest(
                "gemini",
                overrideModel ?? settings.AiGeminiModel,
                systemPrompt,
                turns,
                WebSearch: webSearch,
                ApiKey: geminiKey,
                Temperature: temp,
                MaxOutputTokens: maxTokens,
                ThinkingLevel: thinking),
            "openaiCompat" => new AiExecutionRequest(
                "openaiCompat",
                overrideModel ?? settings.AiOpenAiModel,
                systemPrompt,
                turns,
                WebSearch: false,
                ApiKey: openAiKey,
                BaseUrl: settings.AiOpenAiBaseUrl,
                OpenAiSupportsVision: settings.AiOpenAiSupportsVision,
                Temperature: temp,
                MaxOutputTokens: maxTokens,
                ThinkingLevel: thinking),
            _ => new AiExecutionRequest(
                "ollama",
                overrideModel ?? settings.AiOllamaModel,
                systemPrompt,
                turns,
                WebSearch: false,
                OllamaPort: settings.AiOllamaPort,
                Temperature: temp,
                MaxOutputTokens: maxTokens,
                ThinkingLevel: thinking),
        };
    }

    private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e) =>
        ConnectivityChanged?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        if (_subscribedNetworkEvent)
        {
            NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
            _subscribedNetworkEvent = false;
        }
    }
}
