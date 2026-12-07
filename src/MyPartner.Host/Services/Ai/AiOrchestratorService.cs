using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using MyPartner.Core.Ai;
using MyPartner.Core.Bridge;
using MyPartner.Core.Repositories;
using MyPartner.Core.Security;

namespace MyPartner.Host.Services.Ai;

/// <summary>
/// Central Phase 2A AI coordinator handling prompt streaming, batched UI deltas,
/// DPAPI persistence/promotion, provider secret security, Screen-Snip consumption,
/// and Document Studio exports.
/// </summary>
internal sealed class AiOrchestratorService : IAiHostService, IDisposable
{
    private readonly AiRepository _aiRepository;
    private readonly AiProviderRouter _router;
    private readonly OllamaLocalProvider _ollama;
    private readonly ScreenSnipService _snipService;
    private readonly DocumentExportService _exportService;
    private readonly Func<HostSettingsSnapshot> _getSettings;
    private readonly Func<string?, string?, string?, Task> _openAiStudio;
    private readonly Action<string, string, object> _pushToWindow;
    private readonly Action<string, object> _broadcastAll;
    private readonly KeylessTranslatorService? _translator;
    private readonly SemaphoreSlim? _dbGate;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _activeStreams = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (DateTimeOffset FetchedAt, bool LiveOk, IReadOnlyList<string> Models)> _cloudModelsCache = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _disposeCts = new();

    private volatile IReadOnlyList<string> _cachedOllamaModels = [];
    private volatile bool _cachedOllamaRunning;

    public AiOrchestratorService(
        AiRepository aiRepository,
        AiProviderRouter router,
        OllamaLocalProvider ollama,
        ScreenSnipService snipService,
        DocumentExportService exportService,
        Func<HostSettingsSnapshot> getSettings,
        Func<string?, string?, string?, Task> openAiStudio,
        Action<string, string, object> pushToWindow,
        Action<string, object> broadcastAll,
        SemaphoreSlim? dbGate = null,
        KeylessTranslatorService? translator = null)
    {
        _aiRepository = aiRepository ?? throw new ArgumentNullException(nameof(aiRepository));
        _router = router ?? throw new ArgumentNullException(nameof(router));
        _ollama = ollama ?? throw new ArgumentNullException(nameof(ollama));
        _snipService = snipService ?? throw new ArgumentNullException(nameof(snipService));
        _exportService = exportService ?? throw new ArgumentNullException(nameof(exportService));
        _getSettings = getSettings ?? throw new ArgumentNullException(nameof(getSettings));
        _openAiStudio = openAiStudio ?? throw new ArgumentNullException(nameof(openAiStudio));
        _pushToWindow = pushToWindow ?? throw new ArgumentNullException(nameof(pushToWindow));
        _broadcastAll = broadcastAll ?? throw new ArgumentNullException(nameof(broadcastAll));
        _dbGate = dbGate;
        _translator = translator;

        _router.ConnectivityChanged += OnRouterConnectivityChanged;
    }

    public async Task<object> StartPromptAsync(
        AiPromptDispatchRequest request,
        CommandSource source,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        HostSettingsSnapshot settings = _getSettings();

        string targetWindow =
            string.Equals(request.CallerWindow, "aiStudio", StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrWhiteSpace(request.SessionId)
                ? "aiStudio"
                : "island";

        string? effectiveSessionId = request.SessionId;
        if (targetWindow == "aiStudio" &&
            request.Mode == "chat" &&
            string.IsNullOrWhiteSpace(effectiveSessionId))
        {
            string providerId = settings.AiRoutingMode == "offlineOnly" ? "ollama" : settings.AiActiveCloudProvider;
            string modelName = ResolveConfiguredModel(providerId, settings);
            string title = BuildSessionTitle(request.Prompt, request.Mode);
            AiSessionSummary created = await RunWithDbAsync(
                () => _aiRepository.CreateSessionAsync(title, "chat", providerId, modelName, cancellationToken: cancellationToken),
                cancellationToken).ConfigureAwait(false);
            effectiveSessionId = created.Id;
        }

        AiPromptDispatchRequest effectiveRequest = request with { SessionId = effectiveSessionId };

        // Cancel any duplicate requestId and track the new stream.
        if (_activeStreams.TryRemove(effectiveRequest.RequestId, out CancellationTokenSource? existingCts))
        {
            existingCts.Cancel();
            existingCts.Dispose();
        }

        var streamCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token);
        _activeStreams[effectiveRequest.RequestId] = streamCts;

        byte[]? snipPng = !string.IsNullOrWhiteSpace(effectiveRequest.SnipId)
            ? _snipService.ConsumeSnip(effectiveRequest.SnipId)
            : null;

        _ = Task.Run(() => RunStreamAsync(effectiveRequest, snipPng, targetWindow, settings, streamCts), CancellationToken.None);

        return new
        {
            requestId = effectiveRequest.RequestId,
            sessionId = effectiveSessionId,
            started = true,
        };
    }

    public async Task<string?> PromoteToStudioAsync(AiPromoteRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        HostSettingsSnapshot settings = _getSettings();
        string providerId = string.IsNullOrWhiteSpace(request.ProviderId)
            ? (settings.AiRoutingMode == "offlineOnly" ? "ollama" : settings.AiActiveCloudProvider)
            : request.ProviderId!;
        string modelName = string.IsNullOrWhiteSpace(request.ModelName)
            ? ResolveConfiguredModel(providerId, settings)
            : request.ModelName!;

        string title = string.IsNullOrWhiteSpace(request.Title)
            ? BuildSessionTitle(request.Prompt, request.Mode)
            : request.Title!.Trim();

        AiSessionSummary created = await RunWithDbAsync(async () =>
        {
            AiSessionSummary session = await _aiRepository
                .CreateSessionAsync(title, request.Mode, providerId, modelName, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(request.Prompt))
            {
                await _aiRepository
                    .AppendMessageAsync(session.Id, "user", request.Prompt, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!string.IsNullOrWhiteSpace(request.Response))
            {
                await _aiRepository
                    .AppendMessageAsync(
                        session.Id,
                        "assistant",
                        request.Response,
                        request.Citations,
                        request.ProposedActions,
                        new AiMessageMetadata(providerId, modelName, request.Citations is { Count: > 0 }, false, providerId == "ollama", false),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            return session;
        }, cancellationToken).ConfigureAwait(false);

        string initialView = request.Mode == "translate" ? "translate" : request.Mode == "document" ? "document" : "chat";
        await _openAiStudio(initialView, created.Id, null).ConfigureAwait(false);
        return created.Id;
    }

    public Task CancelRequestAsync(string requestId, CancellationToken cancellationToken = default)
    {
        if (_activeStreams.TryRemove(requestId, out CancellationTokenSource? cts))
        {
            cts.Cancel();
            cts.Dispose();
        }

        return Task.CompletedTask;
    }

    public Task<AiSnipCaptureResult> CaptureSnipAsync(string callerWindow, CancellationToken cancellationToken = default) =>
        _snipService.CaptureInteractiveAsync(cancellationToken);

    public Task<IReadOnlyList<AiSessionSummary>> ListSessionsAsync(CancellationToken cancellationToken = default) =>
        RunWithDbAsync(() => _aiRepository.ListSessionsAsync(100, cancellationToken), cancellationToken);

    public Task<AiSessionDetail?> GetSessionAsync(string sessionId, CancellationToken cancellationToken = default) =>
        RunWithDbAsync(() => _aiRepository.GetSessionAsync(sessionId, cancellationToken), cancellationToken);

    public Task<bool> DeleteSessionAsync(string sessionId, CancellationToken cancellationToken = default) =>
        RunWithDbAsync(() => _aiRepository.DeleteSessionAsync(sessionId, cancellationToken), cancellationToken);

    public Task<AiSessionSummary?> RenameSessionAsync(
        string sessionId,
        string? title,
        bool? pinned,
        CancellationToken cancellationToken = default) =>
        RunWithDbAsync(() => _aiRepository.UpdateSessionAsync(sessionId, title, pinned, cancellationToken), cancellationToken);

    public Task<AiExportResult> ExportDocumentAsync(AiExportDocumentRequest request, CancellationToken cancellationToken = default) =>
        _exportService.ExportWithSaveDialogAsync(request, cancellationToken);

    public async Task<AiProviderStatusSnapshot> GetProviderStatusAsync(CancellationToken cancellationToken = default)
    {
        HostSettingsSnapshot settings = _getSettings();
        bool online = _router.IsNetworkOnline();

        IReadOnlyList<string> ollamaModels = await _ollama.ListModelsAsync(settings.AiOllamaPort, cancellationToken).ConfigureAwait(false);
        _cachedOllamaModels = ollamaModels;
        _cachedOllamaRunning = ollamaModels.Count > 0;

        (AiProviderSecretInfo geminiSecret, AiProviderSecretInfo openAiSecret, string? geminiKey, string? openAiKey) =
            await RunWithDbAsync(async () =>
            {
                AiProviderSecretInfo gInfo = await _aiRepository.GetProviderSecretInfoAsync("gemini", cancellationToken).ConfigureAwait(false);
                AiProviderSecretInfo oInfo = await _aiRepository.GetProviderSecretInfoAsync("openaiCompat", cancellationToken).ConfigureAwait(false);
                string? gKey = gInfo.HasKey ? await _aiRepository.GetDecryptedProviderSecretAsync("gemini", cancellationToken).ConfigureAwait(false) : null;
                string? oKey = oInfo.HasKey ? await _aiRepository.GetDecryptedProviderSecretAsync("openaiCompat", cancellationToken).ConfigureAwait(false) : null;
                return (gInfo, oInfo, gKey, oKey);
            }, cancellationToken).ConfigureAwait(false);

        (bool geminiLiveOk, IReadOnlyList<string> liveGeminiModels) = (false, []);
        (bool openAiLiveOk, IReadOnlyList<string> liveOpenAiModels) = (false, []);

        if (online && settings.AiRoutingMode != "offlineOnly")
        {
            if (geminiSecret.HasKey && !string.IsNullOrWhiteSpace(geminiKey))
            {
                (geminiLiveOk, liveGeminiModels) = await GetOrProbeCloudModelsAsync(
                    "gemini",
                    geminiSecret.KeyHint,
                    baseUrl: string.Empty,
                    settings,
                    geminiKey,
                    openAiKey,
                    forceRefresh: false,
                    cancellationToken).ConfigureAwait(false);
            }

            if ((openAiSecret.HasKey && !string.IsNullOrWhiteSpace(openAiKey)) ||
                AiTierResolver.IsLoopbackUrl(settings.AiOpenAiBaseUrl))
            {
                (openAiLiveOk, liveOpenAiModels) = await GetOrProbeCloudModelsAsync(
                    "openaiCompat",
                    openAiSecret.KeyHint,
                    settings.AiOpenAiBaseUrl,
                    settings,
                    geminiKey,
                    openAiKey,
                    forceRefresh: false,
                    cancellationToken).ConfigureAwait(false);
            }
        }

        IReadOnlyList<AiTierAvailability> tiers = AiTierResolver.ResolveTiers(
            settings,
            online,
            geminiSecret.HasKey,
            geminiLiveOk,
            liveGeminiModels,
            openAiSecret.HasKey,
            openAiLiveOk,
            liveOpenAiModels,
            _cachedOllamaRunning,
            ollamaModels);

        IReadOnlyList<string> detectedCloudModels = settings.AiActiveCloudProvider == "openaiCompat"
            ? liveOpenAiModels
            : liveGeminiModels;

        return BuildStatusSnapshot(settings, online, _cachedOllamaRunning, ollamaModels, geminiSecret, openAiSecret, detectedCloudModels, tiers);
    }

    public async Task<IReadOnlyList<string>> ListOllamaModelsAsync(CancellationToken cancellationToken = default)
    {
        HostSettingsSnapshot settings = _getSettings();
        IReadOnlyList<string> models = await _ollama.ListModelsAsync(settings.AiOllamaPort, cancellationToken).ConfigureAwait(false);
        _cachedOllamaModels = models;
        _cachedOllamaRunning = models.Count > 0;
        await BroadcastStatusAsync(cancellationToken).ConfigureAwait(false);
        return models;
    }

    public async Task<IReadOnlyList<string>> ListProviderModelsAsync(
        string providerId,
        CancellationToken cancellationToken = default)
    {
        HostSettingsSnapshot settings = _getSettings();
        (string? geminiKey, string? openAiKey, AiProviderSecretInfo geminiInfo, AiProviderSecretInfo openAiInfo) = await RunWithDbAsync(async () =>
        {
            AiProviderSecretInfo gInfo = await _aiRepository.GetProviderSecretInfoAsync("gemini", cancellationToken).ConfigureAwait(false);
            AiProviderSecretInfo oInfo = await _aiRepository.GetProviderSecretInfoAsync("openaiCompat", cancellationToken).ConfigureAwait(false);
            string? g = gInfo.HasKey ? await _aiRepository.GetDecryptedProviderSecretAsync("gemini", cancellationToken).ConfigureAwait(false) : null;
            string? o = oInfo.HasKey ? await _aiRepository.GetDecryptedProviderSecretAsync("openaiCompat", cancellationToken).ConfigureAwait(false) : null;
            return (g, o, gInfo, oInfo);
        }, cancellationToken).ConfigureAwait(false);

        if (providerId is "gemini" or "openaiCompat")
        {
            string keyHint = providerId == "gemini" ? geminiInfo.KeyHint : openAiInfo.KeyHint;
            string baseUrl = providerId == "openaiCompat" ? settings.AiOpenAiBaseUrl : string.Empty;
            _ = await GetOrProbeCloudModelsAsync(
                providerId,
                keyHint,
                baseUrl,
                settings,
                geminiKey,
                openAiKey,
                forceRefresh: true,
                cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<string> result = await _router.ListProviderModelsAsync(providerId, settings, geminiKey, openAiKey, cancellationToken).ConfigureAwait(false);
        await BroadcastStatusAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    public async Task<AiProviderSecretInfo> SaveProviderSecretAsync(
        string providerId,
        string apiKey,
        CancellationToken cancellationToken = default)
    {
        AiProviderSecretInfo saved = await RunWithDbAsync(
            () => _aiRepository.SaveProviderSecretAsync(providerId, apiKey, cancellationToken),
            cancellationToken).ConfigureAwait(false);
        ClearProviderCache(providerId);
        await BroadcastStatusAsync(cancellationToken).ConfigureAwait(false);
        return saved;
    }

    public async Task<bool> DeleteProviderSecretAsync(string providerId, CancellationToken cancellationToken = default)
    {
        bool deleted = await RunWithDbAsync(
            () => _aiRepository.DeleteProviderSecretAsync(providerId, cancellationToken),
            cancellationToken).ConfigureAwait(false);
        ClearProviderCache(providerId);
        await BroadcastStatusAsync(cancellationToken).ConfigureAwait(false);
        return deleted;
    }

    public async Task<object> TestProviderConnectionAsync(string providerId, CancellationToken cancellationToken = default)
    {
        HostSettingsSnapshot settings = _getSettings();
        (string? geminiKey, string? openAiKey) = await RunWithDbAsync(async () =>
        {
            string? g = await _aiRepository.GetDecryptedProviderSecretAsync("gemini", cancellationToken).ConfigureAwait(false);
            string? o = await _aiRepository.GetDecryptedProviderSecretAsync("openaiCompat", cancellationToken).ConfigureAwait(false);
            return (g, o);
        }, cancellationToken).ConfigureAwait(false);

        (bool ok, string message) = await _router.TestProviderAsync(providerId, settings, geminiKey, openAiKey, cancellationToken).ConfigureAwait(false);
        if (providerId == "ollama")
        {
            await BroadcastStatusAsync(cancellationToken).ConfigureAwait(false);
        }

        return new { providerId, ok, message };
    }

    public async Task BroadcastStatusAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            AiProviderStatusSnapshot snapshot = await GetProviderStatusAsync(cancellationToken).ConfigureAwait(false);
            _broadcastAll("ai:status", snapshot);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"AI status broadcast failed: {ex.Message}");
        }
    }

    private async Task RunStreamAsync(
        AiPromptDispatchRequest request,
        byte[]? snipPng,
        string targetWindow,
        HostSettingsSnapshot settings,
        CancellationTokenSource cts)
    {
        CancellationToken ct = cts.Token;
        string usedProvider = settings.AiActiveCloudProvider;
        string usedModel = ResolveConfiguredModel(usedProvider, settings);
        bool isOfflineFallback = false;
        bool webSearchDegraded = false;
        List<AiCitation> finalCitations = [];

        try
        {
            if (request.Mode == "translate" && _translator is not null)
            {
                string sourceText = (request.Prompt ?? string.Empty).Trim();
                string? extractedOcr = null;
                if (snipPng is { Length: > 0 })
                {
                    extractedOcr = await OfflineOcrHelper
                        .ExtractTextFromPngAsync(snipPng, request.SourceLanguage, ct)
                        .ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(extractedOcr))
                    {
                        bool isPlaceholder =
                            sourceText.StartsWith("Transcribe all text", StringComparison.OrdinalIgnoreCase) ||
                            sourceText.StartsWith("Translate all visible text", StringComparison.OrdinalIgnoreCase) ||
                            sourceText.StartsWith("Transkripsikan semua teks", StringComparison.OrdinalIgnoreCase);
                        sourceText = isPlaceholder || string.IsNullOrWhiteSpace(sourceText)
                            ? extractedOcr
                            : $"{sourceText}\n\n{extractedOcr}";
                    }
                    else if (string.IsNullOrWhiteSpace(sourceText))
                    {
                        throw new InvalidOperationException("Tidak ada teks yang terbaca dari gambar Snip.");
                    }
                }

                string translated = await _translator.TranslateAsync(
                    sourceText,
                    request.SourceLanguage,
                    request.TargetLanguage ?? settings.AiDefaultTargetLanguage,
                    request.IncludeNuance,
                    ct).ConfigureAwait(false);

                if (string.IsNullOrWhiteSpace(translated))
                {
                    throw new InvalidOperationException("Terjemahan kosong. Coba lagi.");
                }

                if (!string.IsNullOrWhiteSpace(extractedOcr))
                {
                    string previewOcr = extractedOcr.Length > 280
                        ? $"{extractedOcr[..280]}..."
                        : extractedOcr;
                    translated = $"{translated}\n\n> **OCR:** {previewOcr.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\n', ' ')}";
                }

                usedProvider = "keylessTranslate";
                usedModel = "Instant Translate";
                PushStreamEvent(
                    targetWindow,
                    new AiStreamDeltaEvent(
                        request.RequestId,
                        request.SessionId,
                        DeltaText: translated,
                        Done: true,
                        Citations: [],
                        ProposedActions: [],
                        UsedProvider: usedProvider,
                        UsedModel: usedModel,
                        IsOfflineFallback: false,
                        WebSearchDegraded: false));
                return;
            }

            (string? geminiKey, string? openAiKey, List<AiConversationTurn> turns) = await RunWithDbAsync(async () =>
            {
                string? g = await _aiRepository.GetDecryptedProviderSecretAsync("gemini", ct).ConfigureAwait(false);
                string? o = await _aiRepository.GetDecryptedProviderSecretAsync("openaiCompat", ct).ConfigureAwait(false);

                List<AiConversationTurn> history = [];
                if (!string.IsNullOrWhiteSpace(request.SessionId))
                {
                    AiSessionDetail? detail = await _aiRepository.GetSessionAsync(request.SessionId, ct).ConfigureAwait(false);
                    if (detail is not null)
                    {
                        foreach (AiMessageRecord m in detail.Messages.TakeLast(12))
                        {
                            history.Add(new AiConversationTurn(m.Role, m.Content));
                        }
                    }

                    string storedPrompt = snipPng is { Length: > 0 } && string.IsNullOrWhiteSpace(request.Prompt)
                        ? "[Screen-Snip Image]"
                        : (snipPng is { Length: > 0 } ? $"[Screen-Snip] {request.Prompt}" : request.Prompt);
                    await _aiRepository.AppendMessageAsync(
                        request.SessionId,
                        "user",
                        storedPrompt,
                        metadata: new AiMessageMetadata("user", string.Empty, request.WebSearch, false, false, snipPng is { Length: > 0 }),
                        cancellationToken: ct).ConfigureAwait(false);
                }

                string effectiveUserText = !string.IsNullOrWhiteSpace(request.Prompt)
                    ? request.Prompt
                    : "Inspect this captured screenshot thoroughly, transcribe any visible text accurately (preserving original script like Japanese Kanji/Kana), and explain or solve its key points clearly.";
                history.Add(new AiConversationTurn("user", effectiveUserText, snipPng));

                return (g, o, history);
            }, ct).ConfigureAwait(false);

            string systemPrompt = BuildSystemPrompt(request, settings);

            IReadOnlyList<AiTierAvailability> cloudTiers = ResolveTiersFromCache(settings, isOfflineFallback: false, geminiKey, openAiKey);
            IReadOnlyList<AiTierAvailability> ollamaTiers = AiTierResolver.ResolveTiersForProvider(
                "ollama",
                settings,
                geminiHasKey: !string.IsNullOrWhiteSpace(geminiKey),
                geminiLiveOk: false,
                liveGeminiModels: [],
                openAiHasKey: !string.IsNullOrWhiteSpace(openAiKey),
                openAiLiveOk: false,
                liveOpenAiModels: [],
                _cachedOllamaRunning,
                _cachedOllamaModels);

            string effectiveCloudModel = AiTierResolver.ResolveModelForPrompt(
                settings,
                settings.AiActiveCloudProvider,
                cloudTiers,
                request.Mode,
                request.Prompt,
                request.WebSearch,
                snipPng is { Length: > 0 });
            string effectiveOllamaModel = AiTierResolver.ResolveModelForPrompt(
                settings,
                "ollama",
                ollamaTiers,
                request.Mode,
                request.Prompt,
                request.WebSearch,
                snipPng is { Length: > 0 });

            var fullText = new StringBuilder();
            var deltaBatch = new StringBuilder();
            var lastFlushSw = Stopwatch.StartNew();

            await foreach (AiRoutedChunk chunk in _router
                .RouteStreamAsync(
                    settings,
                    geminiKey,
                    openAiKey,
                    systemPrompt,
                    turns,
                    request.WebSearch,
                    ct,
                    effectiveCloudModel,
                    effectiveOllamaModel)
                .ConfigureAwait(false))
            {
                usedProvider = chunk.UsedProvider;
                usedModel = chunk.UsedModel;
                isOfflineFallback = chunk.IsOfflineFallback;
                webSearchDegraded = chunk.WebSearchDegraded;

                if (chunk.Citations is { Count: > 0 })
                {
                    finalCitations = chunk.Citations.ToList();
                }

                if (!string.IsNullOrEmpty(chunk.DeltaText))
                {
                    fullText.Append(chunk.DeltaText);
                    deltaBatch.Append(chunk.DeltaText);

                    if (lastFlushSw.ElapsedMilliseconds >= 40)
                    {
                        FlushDelta(request.RequestId, request.SessionId, deltaBatch.ToString(), usedProvider, usedModel, isOfflineFallback, webSearchDegraded, targetWindow);
                        deltaBatch.Clear();
                        lastFlushSw.Restart();
                    }
                }
            }

            if (deltaBatch.Length > 0)
            {
                FlushDelta(request.RequestId, request.SessionId, deltaBatch.ToString(), usedProvider, usedModel, isOfflineFallback, webSearchDegraded, targetWindow);
                deltaBatch.Clear();
            }

            (string cleanContent, IReadOnlyList<AiProposedAction> proposedActions) = AiActionBlockParser.ExtractActions(fullText.ToString());

            if (string.IsNullOrWhiteSpace(cleanContent) && proposedActions.Count == 0)
            {
                PushStreamEvent(
                    targetWindow,
                    new AiStreamDeltaEvent(
                        request.RequestId,
                        request.SessionId,
                        DeltaText: string.Empty,
                        Done: true,
                        Citations: finalCitations,
                        ProposedActions: [],
                        UsedProvider: usedProvider,
                        UsedModel: usedModel,
                        IsOfflineFallback: isOfflineFallback,
                        WebSearchDegraded: webSearchDegraded,
                        ErrorCode: "empty_response",
                        ErrorMessage: "AI selesai memproses tetapi tidak mengembalikan teks jawaban. Periksa API key/kuota atau coba lagi."));
                return;
            }

            // Fallback cleanly when offline without Ollama AND image snip had OCR text or failed:
            if (!string.IsNullOrWhiteSpace(request.SessionId))
            {
                await RunWithDbAsync(async () =>
                {
                    await _aiRepository.AppendMessageAsync(
                        request.SessionId!,
                        "assistant",
                        cleanContent,
                        finalCitations,
                        proposedActions,
                        new AiMessageMetadata(
                            usedProvider,
                            usedModel,
                            request.WebSearch && !webSearchDegraded,
                            webSearchDegraded,
                            isOfflineFallback,
                            snipPng is { Length: > 0 }),
                        CancellationToken.None).ConfigureAwait(false);
                }, CancellationToken.None).ConfigureAwait(false);
            }

            PushStreamEvent(
                targetWindow,
                new AiStreamDeltaEvent(
                    request.RequestId,
                    request.SessionId,
                    DeltaText: string.Empty,
                    Done: true,
                    Citations: finalCitations,
                    ProposedActions: proposedActions,
                    UsedProvider: usedProvider,
                    UsedModel: usedModel,
                    IsOfflineFallback: isOfflineFallback,
                    WebSearchDegraded: webSearchDegraded));
        }
        catch (OperationCanceledException)
        {
            PushStreamEvent(
                targetWindow,
                new AiStreamDeltaEvent(
                    request.RequestId,
                    request.SessionId,
                    string.Empty,
                    Done: true,
                    finalCitations,
                    [],
                    usedProvider,
                    usedModel,
                    isOfflineFallback,
                    webSearchDegraded,
                    ErrorCode: "cancelled",
                    ErrorMessage: "Generation cancelled."));
        }
        catch (Exception ex)
        {
            // When BOTH cloud and Ollama fail on a Screen-Snip, still provide clean Windows OCR text!
            if (snipPng is { Length: > 0 })
            {
                try
                {
                    string ocrText = await OfflineOcrHelper.ExtractTextFromPngAsync(snipPng, CancellationToken.None).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(ocrText))
                    {
                        string ocrNote = $"*(Offline AI unavailable — extracted text via local Windows OCR)*\n\n{ocrText}";
                        PushStreamEvent(
                            targetWindow,
                            new AiStreamDeltaEvent(
                                request.RequestId,
                                request.SessionId,
                                DeltaText: ocrNote,
                                Done: true,
                                Citations: [],
                                ProposedActions: [],
                                UsedProvider: "windowsOcr",
                                UsedModel: "Windows OcrEngine",
                                IsOfflineFallback: true,
                                WebSearchDegraded: request.WebSearch));
                        return;
                    }
                }
                catch
                {
                    // Ignore OCR fallback error and surface original provider error.
                }
            }

            PushStreamEvent(
                targetWindow,
                new AiStreamDeltaEvent(
                    request.RequestId,
                    request.SessionId,
                    string.Empty,
                    Done: true,
                    finalCitations,
                    [],
                    usedProvider,
                    usedModel,
                    isOfflineFallback,
                    webSearchDegraded,
                    ErrorCode: "ai_error",
                    ErrorMessage: ex.Message));
        }
        finally
        {
            if (_activeStreams.TryRemove(request.RequestId, out CancellationTokenSource? tracked))
            {
                tracked.Dispose();
            }
        }
    }

    private void FlushDelta(
        string requestId,
        string? sessionId,
        string delta,
        string usedProvider,
        string usedModel,
        bool isOfflineFallback,
        bool webSearchDegraded,
        string targetWindow)
    {
        PushStreamEvent(
            targetWindow,
            new AiStreamDeltaEvent(
                requestId,
                sessionId,
                delta,
                Done: false,
                Citations: null,
                ProposedActions: null,
                UsedProvider: usedProvider,
                UsedModel: usedModel,
                IsOfflineFallback: isOfflineFallback,
                WebSearchDegraded: webSearchDegraded));
    }

    private void PushStreamEvent(string targetWindow, AiStreamDeltaEvent payload)
    {
        _pushToWindow(targetWindow, "ai:streamDelta", payload);
    }

    internal static string BuildSystemPrompt(AiPromptDispatchRequest request, HostSettingsSnapshot settings)
    {
        if (request.Mode == "translate")
        {
            string source = string.IsNullOrWhiteSpace(request.SourceLanguage) ? "Auto-Detect" : request.SourceLanguage.Trim();
            string target = string.IsNullOrWhiteSpace(request.TargetLanguage) ? settings.AiDefaultTargetLanguage : request.TargetLanguage.Trim();
            string tone = string.IsNullOrWhiteSpace(request.Tone) ? settings.AiDefaultTone : request.Tone.Trim();
            string nuanceGuide = request.IncludeNuance
                ? "After the main translation, add a concise '### Nuance & Vocabulary Breakdown' section (highlighting key terms, Japanese kanji readings/politeness if relevant, or tricky idioms) formatted in clean Markdown."
                : "Return clean, natural translated output without unnecessary filler.";

            return $"""
                You are MyPartner Universal Translator — accurate, context-aware, and fluent across every world language and register.
                Source Language: {source}
                Target Language / Register: {target}
                Requested Tone: {tone}
                Preserve formatting (lists, code, math formulas) cleanly.
                {nuanceGuide}
                """;
        }

        if (request.Mode == "document")
        {
            string presetInstruction = request.FormatPreset switch
            {
                "executive" => "Format as a crisp Executive Summary with Title, Key Takeaways, Action Items table, and Next Steps.",
                "studyGuide" => "Format as an Exam Study Guide with Core Concepts, Key Definitions / Vocabulary table, Examples, and 3-5 Practice Questions with concise answers.",
                "excelTable" => "Structure the key facts strictly as clean Markdown pipe table(s) ready for multi-column Excel export (no messy prose inside table cells).",
                _ => "Structure the content clearly with Markdown headings, concise bullet points, and tables where helpful.",
            };

            return $"""
                You are MyPartner Document Studio assistant helping students and knowledge workers craft clean, export-ready documents (PDF, Word, Excel).
                {presetInstruction}
                Preserve Japanese Kanji/Kana, numbers, and technical terms faithfully.
                """;
        }

        string personaInstruction = settings.AiSystemPersona switch
        {
            "concise" => "Respond ultra-concisely using tight bullet points and minimal prose.",
            "tutor" => "Act as an encouraging Study Tutor: break down concepts step-by-step with clear analogies and quick check-yourself questions.",
            "coder" => "Act as a Senior Software Engineer: prioritize clean, production-grade code, edge cases, and precise technical trade-offs.",
            "academic" => "Write in rigorous Academic Research style with clear structure, evidence-based reasoning, and formal clarity.",
            "japanese" => "Act as a Japanese Sensei: explain grammar nuances, Kanji readings with furigana parentheses, and natural/keigo usage cleanly.",
            _ => "Write clear, well-structured Markdown answers tailored to students and knowledge workers.",
        };

        string thinkingNote = settings.AiThinkingLevel == "high"
            ? "Reason carefully through complex problems before answering."
            : string.Empty;

        string customDirective = string.IsNullOrWhiteSpace(settings.AiCustomSystemPrompt)
            ? string.Empty
            : $"\nUser Custom Instructions:\n{settings.AiCustomSystemPrompt.Trim()}";

        return $$$"""
            You are MyPartner AI Partner — a practical, high-precision desktop study and work companion.
            {{{personaInstruction}}} {{{thinkingNote}}}{{{customDirective}}}
            If and only if the user explicitly asks you to save a note, schedule/agenda item, checklist task, or start a Pomodoro focus timer, append ONE optional fenced JSON block at the very end using ```mypartner-actions followed by a JSON array of objects with schema {"kind":"saveNote"|"addAgenda"|"addChecklist"|"startPomodoro","label":"...","params":{...}} (params keys: title/content for saveNote, title/startAt/endAt for addAgenda, text for addChecklist, label for startPomodoro). Never emit that block unless helpful.
            """;
    }

    private static string ResolveConfiguredModel(string providerId, HostSettingsSnapshot settings) =>
        providerId switch
        {
            "openaiCompat" => settings.AiOpenAiModel,
            "ollama" => settings.AiOllamaModel,
            _ => settings.AiGeminiModel,
        };

    private static string BuildSessionTitle(string prompt, string mode)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            return mode switch
            {
                "translate" => "Translation Session",
                "document" => "Document Draft",
                _ => "Screen-Snip Analysis",
            };
        }

        string singleLine = prompt.ReplaceLineEndings(" ").Trim();
        return singleLine.Length > 48 ? singleLine[..48] + "…" : singleLine;
    }

    private static AiProviderStatusSnapshot BuildStatusSnapshot(
        HostSettingsSnapshot settings,
        bool online,
        bool ollamaRunning,
        IReadOnlyList<string> ollamaModels,
        AiProviderSecretInfo geminiSecret,
        AiProviderSecretInfo openAiSecret,
        IReadOnlyList<string> detectedCloudModels,
        IReadOnlyList<AiTierAvailability> tiers)
    {
        string activeProvider;
        string activeModel;
        string badge;

        if (settings.AiRoutingMode == "offlineOnly")
        {
            activeProvider = "ollama";
            activeModel = settings.AiOllamaModel;
            badge = ollamaRunning ? "offlineLocal" : "offlineUnavailable";
        }
        else if (!online && settings.AiRoutingMode == "auto")
        {
            activeProvider = "ollama";
            activeModel = settings.AiOllamaModel;
            badge = ollamaRunning ? "offlineFallback" : "offlineUnavailable";
        }
        else
        {
            activeProvider = settings.AiActiveCloudProvider;
            activeModel = activeProvider == "openaiCompat" ? settings.AiOpenAiModel : settings.AiGeminiModel;
            badge = online ? "online" : "offlineUnavailable";
        }

        if (settings.AiModelTier is "auto" or "everyday" or "deep" or "complex")
        {
            string lookupTier = settings.AiModelTier == "auto" ? "deep" : settings.AiModelTier;
            AiTierAvailability? matched =
                tiers.FirstOrDefault(t => t.TierId == lookupTier && t.Unlocked && !string.IsNullOrWhiteSpace(t.ModelId)) ??
                tiers.FirstOrDefault(t => t.TierId != "auto" && t.Unlocked && !string.IsNullOrWhiteSpace(t.ModelId));
            if (matched is not null && !string.IsNullOrWhiteSpace(matched.ModelId))
            {
                activeModel = matched.ModelId;
            }
        }

        return new AiProviderStatusSnapshot(
            online,
            activeProvider,
            activeModel,
            settings.AiRoutingMode,
            ollamaRunning,
            ollamaModels,
            geminiSecret,
            openAiSecret,
            badge,
            settings.AiModelTier,
            detectedCloudModels,
            tiers);
    }

    private async Task<(bool LiveOk, IReadOnlyList<string> Models)> GetOrProbeCloudModelsAsync(
        string providerId,
        string keyHint,
        string baseUrl,
        HostSettingsSnapshot settings,
        string? geminiKey,
        string? openAiKey,
        bool forceRefresh,
        CancellationToken cancellationToken)
    {
        string cacheKey = $"{providerId}|{keyHint}|{baseUrl}";
        if (!forceRefresh &&
            _cloudModelsCache.TryGetValue(cacheKey, out var cached) &&
            (DateTimeOffset.UtcNow - cached.FetchedAt) < TimeSpan.FromMinutes(5))
        {
            return (cached.LiveOk, cached.Models);
        }

        (bool liveOk, IReadOnlyList<string> models) = await _router
            .ProbeLiveCloudModelsAsync(providerId, settings, geminiKey, openAiKey, cancellationToken)
            .ConfigureAwait(false);

        if (liveOk)
        {
            _cloudModelsCache[cacheKey] = (DateTimeOffset.UtcNow, true, models);
        }

        return (liveOk, models);
    }

    private void ClearProviderCache(string providerId)
    {
        string prefix = $"{providerId}|";
        foreach (string key in _cloudModelsCache.Keys.ToArray())
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal))
            {
                _ = _cloudModelsCache.TryRemove(key, out _);
            }
        }
    }

    private IReadOnlyList<AiTierAvailability> ResolveTiersFromCache(
        HostSettingsSnapshot settings,
        bool isOfflineFallback,
        string? geminiKey,
        string? openAiKey)
    {
        string cloudId = isOfflineFallback ? "ollama" : settings.AiActiveCloudProvider;
        (bool gemOk, IReadOnlyList<string> gemModels) = FindLatestCachedModels("gemini");
        (bool oaOk, IReadOnlyList<string> oaModels) = FindLatestCachedModels("openaiCompat");

        return AiTierResolver.ResolveTiersForProvider(
            cloudId,
            settings,
            geminiHasKey: !string.IsNullOrWhiteSpace(geminiKey),
            geminiLiveOk: gemOk,
            liveGeminiModels: gemModels,
            openAiHasKey: !string.IsNullOrWhiteSpace(openAiKey),
            openAiLiveOk: oaOk,
            liveOpenAiModels: oaModels,
            _cachedOllamaRunning,
            _cachedOllamaModels);
    }

    private (bool LiveOk, IReadOnlyList<string> Models) FindLatestCachedModels(string providerId)
    {
        string prefix = $"{providerId}|";
        foreach (KeyValuePair<string, (DateTimeOffset FetchedAt, bool LiveOk, IReadOnlyList<string> Models)> pair in _cloudModelsCache)
        {
            if (pair.Key.StartsWith(prefix, StringComparison.Ordinal) && pair.Value.LiveOk)
            {
                return (true, pair.Value.Models);
            }
        }

        return (false, []);
    }

    private void OnRouterConnectivityChanged(object? sender, EventArgs e) =>
        _ = BroadcastStatusAsync(_disposeCts.Token);

    private async Task<T> RunWithDbAsync<T>(Func<Task<T>> operation, CancellationToken ct)
    {
        if (_dbGate is null)
        {
            return await operation().ConfigureAwait(false);
        }

        await _dbGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await operation().ConfigureAwait(false);
        }
        finally
        {
            _dbGate.Release();
        }
    }

    private async Task RunWithDbAsync(Func<Task> operation, CancellationToken ct)
    {
        if (_dbGate is null)
        {
            await operation().ConfigureAwait(false);
            return;
        }

        await _dbGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await operation().ConfigureAwait(false);
        }
        finally
        {
            _dbGate.Release();
        }
    }

    public void Dispose()
    {
        _router.ConnectivityChanged -= OnRouterConnectivityChanged;
        _disposeCts.Cancel();
        foreach (KeyValuePair<string, CancellationTokenSource> pair in _activeStreams)
        {
            pair.Value.Cancel();
            pair.Value.Dispose();
        }

        _activeStreams.Clear();
        _disposeCts.Dispose();
    }
}
