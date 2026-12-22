using System.IO;
using System.Text.Json;
using System.Threading.Channels;
using MyPartner.Core.Bridge;
using MyPartner.Core.Captions;
using MyPartner.Core.Repositories;
using MyPartner.Core.Storage;
using MyPartner.Host.Interop;

namespace MyPartner.Host.Services.Captions;

/// <summary>
/// Coordinates Live Auto-Transcript, Bilingual Auto-Translate, Hybrid STT (Local Vulkan/CPU Whisper
/// + Groq/Deepgram Cloud), Audio Capture, and the transparent OBS / TikTok LIVE Studio Overlay server.
/// </summary>
internal sealed class LiveCaptionCoordinatorService : ILiveCaptionService, IDisposable
{
    private const string ConfigSettingKey = "liveCaptionConfig";
    private const string GroqSecretSettingKey = "liveCaptionSecret_groq";
    private const string DeepgramSecretSettingKey = "liveCaptionSecret_deepgram";
    private const int MaxStoredLines = 80;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly SettingsRepository _settingsRepository;
    private readonly SemaphoreSlim _dbGate;
    private readonly KeylessTranslatorService _translator;
    private readonly WhisperLocalTranscriber _whisperLocal;
    private readonly CloudSpeechTranscriber _cloudSpeech;
    private readonly WasapiCaptionCaptureService _capture;
    private readonly SubtitleOverlayHttpServer _overlayServer;
    private readonly SpeechUtteranceChunker _chunker = new();

    private readonly object _stateLock = new();
    private readonly List<CaptionLineEntry> _recentLines = [];
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

    private CaptionConfig _config = CaptionConfig.Default;
    private bool _configLoaded;
    private bool _isRunning;
    private string _state = "idle";
    private string? _statusMessage;
    private string _activeBackend = "Whisper Local";
    private double _audioLevel;
    private string _detectedLanguage = "auto";
    private double? _modelDownloadProgress;
    private string? _modelDownloadingId;
    private string _groqApiKey = string.Empty;
    private string _deepgramApiKey = string.Empty;

    private CancellationTokenSource? _sessionCts;
    private Channel<CaptionAudioChunk>? _chunkChannel;
    private Task? _chunkWorkerTask;
    private CloudSpeechTranscriber.DeepgramStreamingSession? _deepgramSession;
    private string? _activeUtteranceLineId;
    private long _activeUtteranceTimestampMs;
    private long _lastMeterPublishTickMs;
    private double _lastSentAudioLevel = -1;
    private int _isTranscribing;
    private long _lastInterimTranslateTickMs;
    private string? _lastRequestedTranslationKey;
    private IReadOnlyList<CaptionAudioInputDevice> _cachedInputDevices = [];
    private IReadOnlyList<CaptionWhisperModelInfo> _cachedModels = [];
    private int _testSampleIndex;
    private bool _disposed;

    public LiveCaptionCoordinatorService(
        SettingsRepository settingsRepository,
        SemaphoreSlim dbGate,
        KeylessTranslatorService translatorService,
        AppStoragePaths storagePaths)
    {
        _settingsRepository = settingsRepository ?? throw new ArgumentNullException(nameof(settingsRepository));
        _dbGate = dbGate ?? throw new ArgumentNullException(nameof(dbGate));
        _translator = translatorService ?? throw new ArgumentNullException(nameof(translatorService));
        ArgumentNullException.ThrowIfNull(storagePaths);

        string modelsDir = Path.Combine(storagePaths.BaseDir, "whisper-models");
        _whisperLocal = new WhisperLocalTranscriber(modelsDir);
        _cloudSpeech = new CloudSpeechTranscriber();
        _capture = new WasapiCaptionCaptureService();
        _overlayServer = new SubtitleOverlayHttpServer();

        _capture.AudioSamplesAvailable += OnAudioSamplesAvailable;
        _capture.CaptureError += OnCaptureError;
        _overlayServer.ClientCountChanged += _ => PublishStateSnapshot();
    }

    public event Action<CaptionStatusSnapshot>? StateChanged;
    public event Action<CaptionLineEntry>? LineEmitted;
    public event Action<double>? AudioLevelChanged;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
        RefreshMetadataCaches();
        TryEnsureOverlayServerStarted();
        PublishStateSnapshot();
    }

    public async Task<CaptionStatusSnapshot> GetStateAsync(CancellationToken cancellationToken = default)
    {
        await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
        RefreshMetadataCaches();
        TryEnsureOverlayServerStarted();
        return BuildSnapshot();
    }

    public async Task<CaptionStatusSnapshot> StartAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            RefreshMetadataCaches();
            TryEnsureOverlayServerStarted();

            if (_isRunning)
            {
                return BuildSnapshot();
            }

            CaptionConfig cfg;
            lock (_stateLock)
            {
                cfg = _config;
                _state = "starting";
                _statusMessage = null;
                _activeUtteranceLineId = null;
                bool fastInterim = string.Equals(cfg.Style?.DisplayMode, "words", StringComparison.OrdinalIgnoreCase);
                _chunker.Configure(cfg.SilenceThresholdDb, cfg.ChunkPauseMs, cfg.MaxSegmentSeconds, fastInterim);
                _chunker.Reset();
            }

            PublishStateSnapshot();

            if (cfg.Engine == "groqCloud" && string.IsNullOrWhiteSpace(_groqApiKey))
            {
                SetErrorState("Save your Groq API key before starting Groq Cloud STT.");
                throw new InvalidOperationException("Save your Groq API key before starting Groq Cloud STT.");
            }

            if (cfg.Engine == "deepgramCloud" && string.IsNullOrWhiteSpace(_deepgramApiKey))
            {
                SetErrorState("Save your Deepgram API key before starting Deepgram streaming.");
                throw new InvalidOperationException("Save your Deepgram API key before starting Deepgram streaming.");
            }

            if (cfg.Engine == "whisperLocal" && !_whisperLocal.IsModelInstalled(cfg.WhisperModel))
            {
                string? fallbackInstalled = _whisperLocal.FindFirstInstalledModelId();
                if (!string.IsNullOrWhiteSpace(fallbackInstalled))
                {
                    cfg = cfg with { WhisperModel = fallbackInstalled };
                    lock (_stateLock)
                    {
                        _config = cfg;
                    }

                    await SaveConfigAsync(cfg, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await DownloadModelCoreAsync(cfg.WhisperModel, cancellationToken).ConfigureAwait(false);
                }
            }

            var sessionCts = new CancellationTokenSource();
            _sessionCts = sessionCts;

            if (cfg.Engine == "deepgramCloud")
            {
                _deepgramSession = await _cloudSpeech.StartDeepgramSessionAsync(
                    _deepgramApiKey,
                    cfg.LanguageMode,
                    cfg.CustomVocabularyPrompt,
                    cfg.ChunkPauseMs,
                    OnDeepgramTranscriptReceived,
                    OnCaptureError,
                    sessionCts.Token).ConfigureAwait(false);
                lock (_stateLock)
                {
                    _activeBackend = "Deepgram Nova-3";
                }
            }
            else
            {
                if (cfg.Engine == "whisperLocal")
                {
                    // Pre-load Whisper model/processor before starting capture to eliminate cold-start delay.
                    await _whisperLocal.WarmUpAsync(
                        cfg.WhisperModel,
                        cfg.LanguageMode,
                        cfg.CustomVocabularyPrompt,
                        sessionCts.Token).ConfigureAwait(false);
                }

                var channel = Channel.CreateBounded<CaptionAudioChunk>(new BoundedChannelOptions(8)
                {
                    FullMode = BoundedChannelFullMode.DropOldest,
                    SingleReader = true,
                    SingleWriter = false,
                });
                _chunkChannel = channel;
                _chunkWorkerTask = Task.Run(() => ProcessChunkQueueAsync(channel.Reader, sessionCts.Token));
                lock (_stateLock)
                {
                    _activeBackend = cfg.Engine == "groqCloud" ? "Groq Whisper Turbo" : _whisperLocal.ActiveBackend;
                }
            }

            _capture.Start(cfg.AudioSource, cfg.InputDeviceId);

            lock (_stateLock)
            {
                _isRunning = true;
                _state = "listening";
                _statusMessage = null;
            }

            _overlayServer.UpdateRuntimeState(cfg.Style ?? CaptionOverlayStyle.Default, true, _detectedLanguage);
            PublishStateSnapshot();
            return BuildSnapshot();
        }
        catch (Exception ex)
        {
            await StopInternalAsync().ConfigureAwait(false);
            SetErrorState(ex.Message);
            throw;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task<CaptionStatusSnapshot> StopAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopInternalAsync().ConfigureAwait(false);
            return BuildSnapshot();
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task<CaptionStatusSnapshot> UpdateConfigAsync(CaptionConfig config, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);

        CaptionConfig normalized = config.Normalize();
        CaptionConfig previous;
        bool wasRunning;

        lock (_stateLock)
        {
            previous = _config;
            _config = normalized;
            wasRunning = _isRunning;
            bool fastInterim = string.Equals(normalized.Style?.DisplayMode, "words", StringComparison.OrdinalIgnoreCase);
            _chunker.Configure(normalized.SilenceThresholdDb, normalized.ChunkPauseMs, normalized.MaxSegmentSeconds, fastInterim);
        }

        await SaveConfigAsync(normalized, cancellationToken).ConfigureAwait(false);
        TryEnsureOverlayServerStarted(normalized.OverlayPort);
        _overlayServer.UpdateRuntimeState(normalized.Style ?? CaptionOverlayStyle.Default, wasRunning, _detectedLanguage);

        if (wasRunning &&
            (previous.Engine != normalized.Engine ||
             previous.AudioSource != normalized.AudioSource ||
             previous.InputDeviceId != normalized.InputDeviceId ||
             (normalized.Engine == "deepgramCloud" &&
              (previous.LanguageMode != normalized.LanguageMode ||
               previous.CustomVocabularyPrompt != normalized.CustomVocabularyPrompt ||
               previous.ChunkPauseMs != normalized.ChunkPauseMs))))
        {
            await StopAsync(cancellationToken).ConfigureAwait(false);
            return await StartAsync(cancellationToken).ConfigureAwait(false);
        }

        PublishStateSnapshot();
        return BuildSnapshot();
    }

    public async Task<CaptionStatusSnapshot> DownloadModelAsync(string modelId, CancellationToken cancellationToken = default)
    {
        await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
        await DownloadModelCoreAsync(modelId, cancellationToken).ConfigureAwait(false);
        RefreshMetadataCaches();
        PublishStateSnapshot();
        return BuildSnapshot();
    }

    public async Task<CaptionStatusSnapshot> DeleteModelAsync(string modelId, CancellationToken cancellationToken = default)
    {
        await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
        bool deleted = await _whisperLocal.DeleteModelAsync(modelId, cancellationToken).ConfigureAwait(false);
        if (deleted)
        {
            RefreshMetadataCaches();
            PublishStateSnapshot();
        }

        return BuildSnapshot();
    }

    public async Task<CaptionStatusSnapshot> SaveApiKeyAsync(string provider, string apiKey, CancellationToken cancellationToken = default)
    {
        await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
        string keyName = string.Equals(provider, "deepgram", StringComparison.OrdinalIgnoreCase)
            ? DeepgramSecretSettingKey
            : GroqSecretSettingKey;

        string trimmed = apiKey?.Trim() ?? string.Empty;
        await _dbGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (string.IsNullOrEmpty(trimmed))
            {
                _ = await _settingsRepository.DeleteAsync(keyName, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                byte[] protectedBytes = DpapiProtector.ProtectText(trimmed);
                string b64 = Convert.ToBase64String(protectedBytes);
                using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize(b64));
                await _settingsRepository.SetAsync(keyName, doc.RootElement.Clone(), cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _dbGate.Release();
        }

        lock (_stateLock)
        {
            if (string.Equals(provider, "deepgram", StringComparison.OrdinalIgnoreCase))
            {
                _deepgramApiKey = trimmed;
            }
            else
            {
                _groqApiKey = trimmed;
            }
        }

        PublishStateSnapshot();
        return BuildSnapshot();
    }

    public async Task<CaptionStatusSnapshot> ClearHistoryAsync(CancellationToken cancellationToken = default)
    {
        await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
        lock (_stateLock)
        {
            _recentLines.Clear();
            _activeUtteranceLineId = null;
        }

        _overlayServer.ClearLines();
        PublishStateSnapshot();
        return BuildSnapshot();
    }

    public async Task<CaptionLineEntry> SendTestCaptionAsync(CancellationToken cancellationToken = default)
    {
        await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
        TryEnsureOverlayServerStarted();

        int idx = Interlocked.Increment(ref _testSampleIndex) % 3;
        (string orig, string lang) = idx switch
        {
            1 => ("Guys, welcome back to the stream! Don't forget to drop a follow.", "en"),
            2 => ("みなさん、今日のライブ配信へようこそ！", "ja"),
            _ => ("Halo semuanya, selamat datang di live hari ini! Suaranya jelas?", "id"),
        };

        CaptionConfig cfg;
        lock (_stateLock)
        {
            cfg = _config;
        }

        string? translated = null;
        if (cfg.BilingualEnabled && !CaptionTextCleaner.AreSameBaseLanguage(lang, cfg.TargetLanguage))
        {
            try
            {
                string tr = await _translator.TranslateAsync(
                    text: orig,
                    sourceLanguage: lang,
                    targetLanguage: cfg.TargetLanguage,
                    includeNuance: false,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(tr))
                {
                    translated = tr.Trim();
                }
            }
            catch
            {
                translated = idx == 0 ? "Hello everyone, welcome to today's live stream! Is the audio clear?" : null;
            }
        }

        var entry = new CaptionLineEntry(
            Id: $"test-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
            TimestampMs: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            OriginalText: orig,
            TranslatedText: translated,
            DetectedLanguage: lang,
            DetectedLanguageLabel: CaptionTextCleaner.ToLanguageBadge(lang),
            IsFinal: true,
            DurationMs: 2600,
            Confidence: 0.99);

        lock (_stateLock)
        {
            _detectedLanguage = lang;
        }

        RecordAndBroadcastLine(entry);
        PublishStateSnapshot();
        return entry;
    }

    private async Task DownloadModelCoreAsync(string modelId, CancellationToken cancellationToken)
    {
        lock (_stateLock)
        {
            _state = "downloadingModel";
            _modelDownloadingId = modelId;
            _modelDownloadProgress = 0.01;
            _statusMessage = $"Downloading {modelId}...";
        }

        PublishStateSnapshot();

        try
        {
            await _whisperLocal.DownloadModelAsync(
                modelId,
                progress =>
                {
                    lock (_stateLock)
                    {
                        _modelDownloadProgress = progress;
                    }

                    PublishStateSnapshot();
                },
                cancellationToken).ConfigureAwait(false);

            lock (_stateLock)
            {
                _modelDownloadProgress = null;
                _modelDownloadingId = null;
                _state = _isRunning ? "listening" : "idle";
                _statusMessage = null;
            }

            PublishStateSnapshot();
        }
        catch (Exception ex)
        {
            lock (_stateLock)
            {
                _modelDownloadProgress = null;
                _modelDownloadingId = null;
                _state = "error";
                _statusMessage = $"Model download failed: {ex.Message}";
            }

            PublishStateSnapshot();
            throw;
        }
    }

    private void OnAudioSamplesAvailable(float[] samples16k, double meterLevel)
    {
        if (_disposed)
        {
            return;
        }

        CaptionConfig cfg;
        bool running;
        lock (_stateLock)
        {
            _audioLevel = meterLevel;
            cfg = _config;
            running = _isRunning;
        }

        long nowMs = Environment.TickCount64;
        if (nowMs - Volatile.Read(ref _lastMeterPublishTickMs) >= 220 &&
            Math.Abs(meterLevel - _lastSentAudioLevel) >= 0.03)
        {
            Volatile.Write(ref _lastMeterPublishTickMs, nowMs);
            _lastSentAudioLevel = meterLevel;
            try
            {
                AudioLevelChanged?.Invoke(Math.Round(meterLevel, 3));
            }
            catch
            {
                // Non-fatal UI dispatch guard.
            }
        }

        if (!running)
        {
            return;
        }

        if (cfg.Engine == "deepgramCloud")
        {
            _deepgramSession?.PushAudio16k(samples16k);
            return;
        }

        IReadOnlyList<CaptionAudioChunk> chunks = _chunker.AppendSamples(samples16k, emitInterims: true);
        Channel<CaptionAudioChunk>? channel = _chunkChannel;
        if (channel is not null && chunks.Count > 0)
        {
            bool workerBusy = Volatile.Read(ref _isTranscribing) == 1;
            foreach (CaptionAudioChunk chunk in chunks)
            {
                // Never drop quick-flush or final chunks — only skip redundant periodic interims while busy.
                if (chunk.IsInterim && !chunk.IsQuickFlush && workerBusy)
                {
                    continue;
                }

                _ = channel.Writer.TryWrite(chunk);
            }
        }
    }

    private async Task ProcessChunkQueueAsync(ChannelReader<CaptionAudioChunk> reader, CancellationToken ct)
    {
        try
        {
            await foreach (CaptionAudioChunk chunk in reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                CaptionConfig cfg;
                string prevLang;
                lock (_stateLock)
                {
                    cfg = _config;
                    prevLang = _detectedLanguage;
                }

                if (chunk.IsFinalizeOnly)
                {
                    CaptionLineEntry? promotedEntry = null;
                    lock (_stateLock)
                    {
                        if (!string.IsNullOrEmpty(_activeUtteranceLineId))
                        {
                            int idx = _recentLines.FindIndex(l => string.Equals(l.Id, _activeUtteranceLineId, StringComparison.Ordinal));
                            if (idx >= 0)
                            {
                                promotedEntry = _recentLines[idx] with { IsFinal = true };
                            }

                            _activeUtteranceLineId = null;
                        }
                    }

                    if (promotedEntry is not null)
                    {
                        RecordAndBroadcastLine(promotedEntry);
                        if (cfg.BilingualEnabled &&
                            string.IsNullOrWhiteSpace(promotedEntry.TranslatedText) &&
                            !CaptionTextCleaner.AreSameBaseLanguage(promotedEntry.DetectedLanguage, cfg.TargetLanguage))
                        {
                            string trKey = $"{promotedEntry.Id}|{promotedEntry.OriginalText}";
                            if (!string.Equals(Volatile.Read(ref _lastRequestedTranslationKey), trKey, StringComparison.Ordinal))
                            {
                                Volatile.Write(ref _lastRequestedTranslationKey, trKey);
                                _ = TranslateAndUpdateLineAsync(promotedEntry, cfg.TargetLanguage, ct);
                            }
                        }
                    }

                    continue;
                }

                Interlocked.Exchange(ref _isTranscribing, 1);

                try
                {
                    TranscribeSegmentResult raw = cfg.Engine == "groqCloud"
                        ? await _cloudSpeech.TranscribeGroqAsync(
                            _groqApiKey,
                            chunk.Samples,
                            cfg.LanguageMode,
                            cfg.CustomVocabularyPrompt,
                            ct).ConfigureAwait(false)
                        : await _whisperLocal.TranscribeAsync(
                            cfg.WhisperModel,
                            chunk.Samples,
                            cfg.LanguageMode,
                            cfg.CustomVocabularyPrompt,
                            ct,
                            isFinal: !chunk.IsInterim).ConfigureAwait(false);

                    string cleaned = CaptionTextCleaner.SanitizeTranscript(raw.Text, chunk.AverageRms);
                    if (string.IsNullOrWhiteSpace(cleaned))
                    {
                        if (!chunk.IsInterim)
                        {
                            lock (_stateLock)
                            {
                                _activeUtteranceLineId = null;
                            }
                        }

                        continue;
                    }

                    string detectedLang = cfg.LanguageMode == "auto"
                        ? CaptionTextCleaner.RefineDetectedLanguage(raw.DetectedLanguage, cleaned, prevLang == "auto" ? null : prevLang)
                        : CaptionTextCleaner.NormalizeLanguageCode(cfg.LanguageMode);
                    string badge = CaptionTextCleaner.ToLanguageBadge(detectedLang);
                    int durationMs = Math.Clamp((int)Math.Round(chunk.Samples.Length * 1000.0 / CaptionAudioDsp.TargetSampleRate), 700, 12000);

                    string lineId;
                    long tsMs;
                    bool shouldBroadcastState = false;
                    lock (_stateLock)
                    {
                        if (string.IsNullOrEmpty(_activeUtteranceLineId))
                        {
                            _activeUtteranceLineId = $"cap-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}-{Guid.NewGuid():N}"[..24];
                            _activeUtteranceTimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                        }

                        lineId = _activeUtteranceLineId;
                        tsMs = _activeUtteranceTimestampMs;

                        if (!chunk.IsInterim)
                        {
                            _activeUtteranceLineId = null;
                        }

                        if (!string.IsNullOrWhiteSpace(detectedLang) && detectedLang != "auto" && detectedLang != _detectedLanguage)
                        {
                            _detectedLanguage = detectedLang;
                            shouldBroadcastState = true;
                        }

                        if (cfg.Engine == "whisperLocal")
                        {
                            string backend = _whisperLocal.ActiveBackend;
                            if (!string.Equals(_activeBackend, backend, StringComparison.Ordinal))
                            {
                                _activeBackend = backend;
                                shouldBroadcastState = true;
                            }
                        }
                    }

                    var entry = new CaptionLineEntry(
                        Id: lineId,
                        TimestampMs: tsMs,
                        OriginalText: cleaned,
                        TranslatedText: null,
                        DetectedLanguage: detectedLang,
                        DetectedLanguageLabel: badge,
                        IsFinal: !chunk.IsInterim,
                        DurationMs: durationMs,
                        Confidence: raw.Confidence);

                    RecordAndBroadcastLine(entry);
                    if (shouldBroadcastState)
                    {
                        PublishStateSnapshot();
                    }

                    bool shouldTranslate = cfg.BilingualEnabled &&
                                           !CaptionTextCleaner.AreSameBaseLanguage(detectedLang, cfg.TargetLanguage);
                    if (shouldTranslate)
                    {
                        string trKey = $"{entry.Id}|{entry.OriginalText}";
                        bool sameTextAlreadyRequested = string.Equals(
                            Volatile.Read(ref _lastRequestedTranslationKey),
                            trKey,
                            StringComparison.Ordinal);
                        if (!sameTextAlreadyRequested)
                        {
                            long tickNow = Environment.TickCount64;
                            bool allowedInterim = chunk.IsInterim &&
                                                  (tickNow - Volatile.Read(ref _lastInterimTranslateTickMs) >= 900);
                            if (!chunk.IsInterim || allowedInterim)
                            {
                                if (chunk.IsInterim)
                                {
                                    Volatile.Write(ref _lastInterimTranslateTickMs, tickNow);
                                }

                                Volatile.Write(ref _lastRequestedTranslationKey, trKey);
                                _ = TranslateAndUpdateLineAsync(entry, cfg.TargetLanguage, ct);
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    lock (_stateLock)
                    {
                        _statusMessage = ex.Message;
                    }

                    PublishStateSnapshot();
                }
                finally
                {
                    Interlocked.Exchange(ref _isTranscribing, 0);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal stop.
        }
    }

    private void OnDeepgramTranscriptReceived(DeepgramTranscriptEvent ev)
    {
        if (_disposed || !_isRunning)
        {
            return;
        }

        string cleaned = CaptionTextCleaner.SanitizeTranscript(ev.Text, 0.08);
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return;
        }

        CaptionConfig cfg;
        string lineId;
        long tsMs;
        string detectedLang;

        lock (_stateLock)
        {
            cfg = _config;
            string rawLang = !string.IsNullOrWhiteSpace(ev.DetectedLanguage) ? ev.DetectedLanguage : cfg.LanguageMode;
            detectedLang = cfg.LanguageMode == "auto"
                ? CaptionTextCleaner.RefineDetectedLanguage(rawLang, cleaned, _detectedLanguage == "auto" ? null : _detectedLanguage)
                : CaptionTextCleaner.NormalizeLanguageCode(cfg.LanguageMode);
            if (!string.IsNullOrWhiteSpace(detectedLang) && detectedLang != "auto")
            {
                _detectedLanguage = detectedLang;
            }

            if (string.IsNullOrEmpty(_activeUtteranceLineId))
            {
                _activeUtteranceLineId = $"dg-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}-{Guid.NewGuid():N}"[..24];
                _activeUtteranceTimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            }

            lineId = _activeUtteranceLineId;
            tsMs = _activeUtteranceTimestampMs;

            if (ev.IsFinal)
            {
                _activeUtteranceLineId = null;
            }
        }

        var entry = new CaptionLineEntry(
            Id: lineId,
            TimestampMs: tsMs,
            OriginalText: cleaned,
            TranslatedText: null,
            DetectedLanguage: detectedLang,
            DetectedLanguageLabel: CaptionTextCleaner.ToLanguageBadge(detectedLang),
            IsFinal: ev.IsFinal,
            DurationMs: ev.DurationMs,
            Confidence: ev.Confidence);

        RecordAndBroadcastLine(entry);

        if (cfg.BilingualEnabled &&
            ev.IsFinal &&
            !CaptionTextCleaner.AreSameBaseLanguage(detectedLang, cfg.TargetLanguage))
        {
            CancellationToken token = _sessionCts?.Token ?? CancellationToken.None;
            _ = TranslateAndUpdateLineAsync(entry, cfg.TargetLanguage, token);
        }
    }

    private async Task TranslateAndUpdateLineAsync(CaptionLineEntry sourceEntry, string targetLanguage, CancellationToken ct)
    {
        try
        {
            string res = await _translator.TranslateAsync(
                text: sourceEntry.OriginalText,
                sourceLanguage: string.IsNullOrWhiteSpace(sourceEntry.DetectedLanguage) ? "auto" : sourceEntry.DetectedLanguage,
                targetLanguage: targetLanguage,
                includeNuance: false,
                cancellationToken: ct).ConfigureAwait(false);

            string translated = res?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(translated) ||
                string.Equals(translated, sourceEntry.OriginalText, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            CaptionLineEntry updated;
            lock (_stateLock)
            {
                int idx = _recentLines.FindIndex(l => string.Equals(l.Id, sourceEntry.Id, StringComparison.Ordinal));
                if (idx >= 0 && !string.Equals(_recentLines[idx].OriginalText, sourceEntry.OriginalText, StringComparison.Ordinal))
                {
                    // Newer interim/final text already replaced this utterance; drop stale translation.
                    return;
                }

                CaptionLineEntry targetBase = idx >= 0 ? _recentLines[idx] : sourceEntry;
                updated = targetBase with { TranslatedText = translated };
                if (idx >= 0)
                {
                    _recentLines[idx] = updated;
                }
            }

            _overlayServer.PushCaptionLine(updated);
            try
            {
                LineEmitted?.Invoke(updated);
            }
            catch
            {
                // Ignore subscriber errors.
            }
        }
        catch (OperationCanceledException)
        {
            // Ignore during shutdown/stop.
        }
        catch
        {
            // Keep untranslated line intact if offline.
        }
    }

    private void RecordAndBroadcastLine(CaptionLineEntry entry)
    {
        CaptionLineEntry effectiveEntry = entry;
        lock (_stateLock)
        {
            int existingIdx = _recentLines.FindIndex(l => string.Equals(l.Id, entry.Id, StringComparison.Ordinal));
            if (existingIdx >= 0)
            {
                CaptionLineEntry prev = _recentLines[existingIdx];
                if (string.IsNullOrWhiteSpace(effectiveEntry.TranslatedText) &&
                    !string.IsNullOrWhiteSpace(prev.TranslatedText))
                {
                    // Preserve prior translation on live updates so bilingual subtitles never flicker blank.
                    effectiveEntry = effectiveEntry with { TranslatedText = prev.TranslatedText };
                }

                _recentLines[existingIdx] = effectiveEntry;
            }
            else
            {
                _recentLines.Add(effectiveEntry);
                while (_recentLines.Count > MaxStoredLines)
                {
                    _recentLines.RemoveAt(0);
                }
            }
        }

        _overlayServer.PushCaptionLine(effectiveEntry);
        try
        {
            LineEmitted?.Invoke(effectiveEntry);
        }
        catch
        {
            // Subscribers dispatch safely.
        }
    }

    private void OnCaptureError(string message)
    {
        SetErrorState(message);
    }

    private void SetErrorState(string message)
    {
        lock (_stateLock)
        {
            _state = _isRunning ? "listening" : "error";
            _statusMessage = message;
        }

        PublishStateSnapshot();
    }

    private async Task StopInternalAsync()
    {
        _capture.Stop();
        _chunkChannel?.Writer.TryComplete();
        _chunkChannel = null;

        try { _sessionCts?.Cancel(); } catch { }

        if (_deepgramSession is not null)
        {
            try { await _deepgramSession.DisposeAsync().ConfigureAwait(false); } catch { }
            _deepgramSession = null;
        }

        if (_chunkWorkerTask is not null)
        {
            try { await _chunkWorkerTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { }
            _chunkWorkerTask = null;
        }

        _sessionCts?.Dispose();
        _sessionCts = null;

        await _whisperLocal.ReleaseLoadedModelAsync().ConfigureAwait(false);
        ProcessMemoryTrimmer.ScheduleTrim(delayMs: 400, compactManagedHeap: true);
        Interlocked.Exchange(ref _isTranscribing, 0);
        _lastSentAudioLevel = -1;

        CaptionOverlayStyle style;
        string detected;
        lock (_stateLock)
        {
            _isRunning = false;
            _state = "idle";
            _audioLevel = 0;
            _activeUtteranceLineId = null;
            _chunker.Reset();
            style = _config.Style ?? CaptionOverlayStyle.Default;
            detected = _detectedLanguage;
        }

        _overlayServer.UpdateRuntimeState(style, false, detected);
        PublishStateSnapshot();
    }

    private async Task EnsureLoadedAsync(CancellationToken ct)
    {
        if (_configLoaded)
        {
            return;
        }

        await _dbGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_configLoaded)
            {
                return;
            }

            JsonElement? cfgJson = await _settingsRepository.GetAsync(ConfigSettingKey, ct).ConfigureAwait(false);
            if (cfgJson is JsonElement elem && elem.ValueKind == JsonValueKind.Object)
            {
                CaptionConfig? parsed = JsonSerializer.Deserialize<CaptionConfig>(elem.GetRawText(), JsonOptions);
                if (parsed is not null)
                {
                    _config = parsed.Normalize();
                }
            }

            _groqApiKey = await ReadSecretAsync(GroqSecretSettingKey, ct).ConfigureAwait(false);
            _deepgramApiKey = await ReadSecretAsync(DeepgramSecretSettingKey, ct).ConfigureAwait(false);
            _configLoaded = true;
        }
        finally
        {
            _dbGate.Release();
        }
    }

    private async Task<string> ReadSecretAsync(string key, CancellationToken ct)
    {
        JsonElement? elem = await _settingsRepository.GetAsync(key, ct).ConfigureAwait(false);
        if (elem is JsonElement je && je.ValueKind == JsonValueKind.String)
        {
            string? b64 = je.GetString();
            if (!string.IsNullOrWhiteSpace(b64))
            {
                try
                {
                    byte[] cipher = Convert.FromBase64String(b64);
                    return DpapiProtector.UnprotectText(cipher);
                }
                catch
                {
                    return string.Empty;
                }
            }
        }

        return string.Empty;
    }

    private async Task SaveConfigAsync(CaptionConfig config, CancellationToken ct)
    {
        string rawJson = JsonSerializer.Serialize(config, JsonOptions);
        using JsonDocument doc = JsonDocument.Parse(rawJson);

        await _dbGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _settingsRepository.SetAsync(ConfigSettingKey, doc.RootElement.Clone(), ct).ConfigureAwait(false);
        }
        finally
        {
            _dbGate.Release();
        }
    }

    private void TryEnsureOverlayServerStarted(int? portOverride = null)
    {
        try
        {
            int port = portOverride ?? _config.OverlayPort;
            _ = _overlayServer.EnsureStarted(port);
            _overlayServer.UpdateRuntimeState(_config.Style ?? CaptionOverlayStyle.Default, _isRunning, _detectedLanguage);
        }
        catch (Exception ex)
        {
            lock (_stateLock)
            {
                _statusMessage = $"Overlay server warning: {ex.Message}";
            }
        }
    }

    private void RefreshMetadataCaches()
    {
        IReadOnlyList<CaptionAudioInputDevice> inputDevices = CoreAudioEndpointClient.EnumerateActiveCaptureEndpoints();
        IReadOnlyList<CaptionWhisperModelInfo> models = _whisperLocal.ListModels();
        lock (_stateLock)
        {
            _cachedInputDevices = inputDevices;
            _cachedModels = models;
        }
    }

    private CaptionStatusSnapshot BuildSnapshot()
    {
        lock (_stateLock)
        {
            IReadOnlyList<CaptionWhisperModelInfo> models = _cachedModels.Count > 0 ? _cachedModels : _whisperLocal.ListModels();
            IReadOnlyList<CaptionAudioInputDevice> inputDevices = _cachedInputDevices;

            return new CaptionStatusSnapshot(
                IsRunning: _isRunning,
                State: _state,
                StatusMessage: _statusMessage,
                Engine: _config.Engine,
                ActiveBackend: _activeBackend,
                AudioSource: _config.AudioSource,
                AudioLevel: Math.Round(_audioLevel, 3),
                DetectedLanguage: _detectedLanguage,
                OverlayUrl: _overlayServer.OverlayUrl,
                OverlayConnectedClients: _overlayServer.ConnectedClientCount,
                ModelDownloadProgress: _modelDownloadProgress,
                ModelDownloadingId: _modelDownloadingId,
                HasGroqApiKey: !string.IsNullOrWhiteSpace(_groqApiKey),
                HasDeepgramApiKey: !string.IsNullOrWhiteSpace(_deepgramApiKey),
                Config: _config,
                Models: models,
                InputDevices: inputDevices,
                RecentLines: [.. _recentLines]);
        }
    }

    private void PublishStateSnapshot()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            StateChanged?.Invoke(BuildSnapshot());
        }
        catch
        {
            // Subscribers handle own UI dispatching.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try { _capture.Dispose(); } catch { }
        try { _sessionCts?.Cancel(); } catch { }
        try { _deepgramSession?.DisposeAsync().AsTask().Wait(300); } catch { }
        _sessionCts?.Dispose();
        _whisperLocal.Dispose();
        _cloudSpeech.Dispose();
        _overlayServer.Dispose();
        _lifecycleGate.Dispose();
    }
}
