using System.IO;
using System.Text;
using MyPartner.Core.Captions;
using Whisper.net;
using Whisper.net.Ggml;
using Whisper.net.LibraryLoader;

namespace MyPartner.Host.Services.Captions;

internal readonly record struct TranscribeSegmentResult(
    string Text,
    string DetectedLanguage,
    double Confidence);

/// <summary>
/// Manages local GGML Whisper models (download with progress, install status, deletion)
/// and executes Vulkan GPU (with Flash Attention disabled for shader stability + CPU fallback)
/// speech-to-text with dual-tier Beam Search (final) / Greedy (interim) decoding.
/// </summary>
internal sealed class WhisperLocalTranscriber : IDisposable
{
    private readonly string _modelsDir;
    private readonly int? _gpuDeviceOverride;
    private readonly bool _forceCpu;
    private readonly SemaphoreSlim _factoryGate = new(1, 1);

    private WhisperFactory? _factory;
    private WhisperProcessor? _cachedFinalProcessor;
    private WhisperProcessor? _cachedInterimProcessor;
    private string? _cachedProcessorKey;
    private string? _loadedModelId;
    private string? _lastConfidentLanguage;
    private string _activeBackend = "Auto (Vulkan / CPU)";
    private int? _selectedGpuDevice;
    private bool _disposed;

    public WhisperLocalTranscriber(
        string modelsDirectory,
        int? gpuDeviceOverride = null,
        bool forceCpu = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelsDirectory);
        _modelsDir = Path.GetFullPath(modelsDirectory);
        _gpuDeviceOverride = gpuDeviceOverride;
        _forceCpu = forceCpu;
        Directory.CreateDirectory(_modelsDir);
    }

    public string ActiveBackend => _activeBackend;

    public string GetModelPath(string modelId)
    {
        string fileName = CaptionModelCatalog.TryGetById(modelId, out CaptionModelDescriptor? desc) && desc is not null
            ? desc.FileName
            : CaptionModelCatalog.All[3].FileName;
        return Path.Combine(_modelsDir, fileName);
    }

    public bool IsModelInstalled(string modelId)
    {
        string path = GetModelPath(modelId);
        return File.Exists(path) && new FileInfo(path).Length > 1024 * 1024;
    }

    public string? FindFirstInstalledModelId()
    {
        foreach (CaptionModelDescriptor desc in CaptionModelCatalog.All)
        {
            if (IsModelInstalled(desc.Id))
            {
                return desc.Id;
            }
        }

        return null;
    }

    public IReadOnlyList<CaptionWhisperModelInfo> ListModels()
    {
        var list = new List<CaptionWhisperModelInfo>(CaptionModelCatalog.All.Count);
        foreach (CaptionModelDescriptor desc in CaptionModelCatalog.All)
        {
            string path = Path.Combine(_modelsDir, desc.FileName);
            bool installed = File.Exists(path) && new FileInfo(path).Length > 1024 * 1024;
            long sizeBytes = installed ? new FileInfo(path).Length : 0L;
            list.Add(new CaptionWhisperModelInfo(
                desc.Id,
                desc.DisplayName,
                desc.ApproxSizeMb,
                desc.Recommended,
                installed,
                sizeBytes));
        }

        return list;
    }

    public async Task DownloadModelAsync(
        string modelId,
        Action<double> onProgress,
        CancellationToken cancellationToken)
    {
        if (!CaptionModelCatalog.TryGetById(modelId, out CaptionModelDescriptor? desc) || desc is null)
        {
            throw new ArgumentException($"Unknown Whisper model '{modelId}'.", nameof(modelId));
        }

        string targetPath = Path.Combine(_modelsDir, desc.FileName);
        if (IsModelInstalled(desc.Id))
        {
            onProgress(1.0);
            return;
        }

        (GgmlType ggmlType, QuantizationType quantType) = MapGgmlModel(desc.Id);
        string tempPath = targetPath + ".downloading";

        try
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }

            onProgress(0.01);
            using Stream modelStream = await WhisperGgmlDownloader.Default
                .GetGgmlModelAsync(ggmlType, quantType, cancellationToken)
                .ConfigureAwait(false);

            long expectedBytes = (long)desc.ApproxSizeMb * 1024L * 1024L;
            try
            {
                if (modelStream.CanSeek && modelStream.Length > 0)
                {
                    expectedBytes = modelStream.Length;
                }
            }
            catch (NotSupportedException)
            {
                // Fallback to catalog estimate when stream length is unknown.
            }

            await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                byte[] buffer = new byte[81920];
                long totalRead = 0;
                double lastReported = 0;

                while (true)
                {
                    int read = await modelStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (read <= 0)
                    {
                        break;
                    }

                    await fs.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    totalRead += read;

                    double ratio = Math.Clamp((double)totalRead / Math.Max(1L, expectedBytes), 0.01, 0.99);
                    if (ratio - lastReported >= 0.01)
                    {
                        lastReported = ratio;
                        onProgress(ratio);
                    }
                }
            }

            File.Move(tempPath, targetPath, overwrite: true);
            onProgress(1.0);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (IOException)
            {
                // Best-effort cleanup of partial download.
            }

            throw;
        }
    }

    public async Task<bool> DeleteModelAsync(string modelId, CancellationToken cancellationToken = default)
    {
        if (!CaptionModelCatalog.TryGetById(modelId, out CaptionModelDescriptor? desc) || desc is null)
        {
            return false;
        }

        await _factoryGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (string.Equals(_loadedModelId, desc.Id, StringComparison.OrdinalIgnoreCase))
            {
                _cachedFinalProcessor?.Dispose();
                _cachedFinalProcessor = null;
                _cachedInterimProcessor?.Dispose();
                _cachedInterimProcessor = null;
                _cachedProcessorKey = null;
                _factory?.Dispose();
                _factory = null;
                _loadedModelId = null;
            }

            string path = Path.Combine(_modelsDir, desc.FileName);
            if (!File.Exists(path))
            {
                return false;
            }

            File.Delete(path);
            return true;
        }
        finally
        {
            _factoryGate.Release();
        }
    }

    public async Task WarmUpAsync(
        string modelId,
        string languageMode,
        string customPrompt,
        CancellationToken cancellationToken)
    {
        if (_disposed || !IsModelInstalled(modelId))
        {
            return;
        }

        await _factoryGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            EnsureInitializedLocked(modelId, languageMode, customPrompt);
        }
        finally
        {
            _factoryGate.Release();
        }
    }

    public async Task<TranscribeSegmentResult> TranscribeAsync(
        string modelId,
        float[] samples16k,
        string languageMode,
        string customPrompt,
        CancellationToken cancellationToken,
        bool isFinal = true)
    {
        if (samples16k.Length == 0 || _disposed)
        {
            return new TranscribeSegmentResult(string.Empty, string.Empty, 0);
        }

        await _factoryGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            string resolvedModelId = IsModelInstalled(modelId)
                ? modelId
                : throw new FileNotFoundException($"Whisper model '{modelId}' is not downloaded yet.");

            (string normalizedLang, bool isAutoLang) = EnsureInitializedLocked(resolvedModelId, languageMode, customPrompt);
            WhisperProcessor? processor = isFinal ? _cachedFinalProcessor : _cachedInterimProcessor;
            if (processor is null)
            {
                return new TranscribeSegmentResult(string.Empty, string.Empty, 0);
            }

            float[] normalizedSamples = CaptionAudioDsp.NormalizeForSpeech(samples16k);
            if (normalizedSamples.Length < CaptionAudioDsp.TargetSampleRate)
            {
                // Pad short utterances with 250 ms trailing silence so the decoder finishes final syllables cleanly.
                float[] padded = new float[normalizedSamples.Length + 4000];
                Array.Copy(normalizedSamples, padded, normalizedSamples.Length);
                normalizedSamples = padded;
            }

            var sb = new StringBuilder();
            string rawSegmentLang = isAutoLang ? string.Empty : normalizedLang;
            double probSum = 0;
            int probCount = 0;

            await foreach (SegmentData segment in processor.ProcessAsync(normalizedSamples, cancellationToken).ConfigureAwait(false))
            {
                if (!string.IsNullOrWhiteSpace(segment.Text))
                {
                    if (sb.Length > 0)
                    {
                        sb.Append(' ');
                    }

                    sb.Append(segment.Text.Trim());
                }

                if (isAutoLang && !string.IsNullOrWhiteSpace(segment.Language))
                {
                    rawSegmentLang = CaptionTextCleaner.NormalizeLanguageCode(segment.Language);
                }

                if (segment.Probability > 0)
                {
                    probSum += segment.Probability;
                    probCount++;
                }
            }

            string decodedText = sb.ToString();
            if (isAutoLang &&
                !string.IsNullOrWhiteSpace(decodedText) &&
                (string.IsNullOrWhiteSpace(rawSegmentLang) || string.Equals(rawSegmentLang, "auto", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    (string? langFromProb, float langProb) = processor.DetectLanguageWithProbability(normalizedSamples);
                    if (!string.IsNullOrWhiteSpace(langFromProb) && langProb >= 0.35f)
                    {
                        rawSegmentLang = CaptionTextCleaner.NormalizeLanguageCode(langFromProb);
                    }
                }
                catch
                {
                    // Non-fatal; script/lexical refiner handles decodedText cleanly.
                }
            }

            string finalLang = isAutoLang
                ? CaptionTextCleaner.RefineDetectedLanguage(rawSegmentLang, decodedText, _lastConfidentLanguage)
                : normalizedLang;

            if (isAutoLang &&
                !string.IsNullOrWhiteSpace(decodedText) &&
                !string.Equals(finalLang, "auto", StringComparison.OrdinalIgnoreCase) &&
                (decodedText.Contains(' ') || decodedText.Length >= 4))
            {
                _lastConfidentLanguage = finalLang;
            }

            double confidence = probCount > 0 ? Math.Clamp(probSum / probCount, 0.0, 1.0) : 0.85;
            return new TranscribeSegmentResult(decodedText, finalLang, Math.Round(confidence, 2));
        }
        finally
        {
            _factoryGate.Release();
        }
    }

    public async Task ReleaseLoadedModelAsync()
    {
        await _factoryGate.WaitAsync().ConfigureAwait(false);
        try
        {
            _cachedFinalProcessor?.Dispose();
            _cachedFinalProcessor = null;
            _cachedInterimProcessor?.Dispose();
            _cachedInterimProcessor = null;
            _cachedProcessorKey = null;
            _factory?.Dispose();
            _factory = null;
            _loadedModelId = null;
            _lastConfidentLanguage = null;
        }
        finally
        {
            _factoryGate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cachedFinalProcessor?.Dispose();
        _cachedFinalProcessor = null;
        _cachedInterimProcessor?.Dispose();
        _cachedInterimProcessor = null;
        _cachedProcessorKey = null;
        _factory?.Dispose();
        _factory = null;
        _factoryGate.Dispose();
    }

    private (string NormalizedLang, bool IsAutoLang) EnsureInitializedLocked(
        string resolvedModelId,
        string languageMode,
        string customPrompt)
    {
        if (_factory is null || !string.Equals(_loadedModelId, resolvedModelId, StringComparison.OrdinalIgnoreCase))
        {
            _cachedFinalProcessor?.Dispose();
            _cachedFinalProcessor = null;
            _cachedInterimProcessor?.Dispose();
            _cachedInterimProcessor = null;
            _cachedProcessorKey = null;
            _factory?.Dispose();
            _factory = null;
            _loadedModelId = null;

            string modelPath = GetModelPath(resolvedModelId);
            if (_forceCpu)
            {
                _selectedGpuDevice = null;
                _factory = WhisperFactory.FromPath(modelPath, new WhisperFactoryOptions
                {
                    UseGpu = false,
                    UseFlashAttention = false,
                });
            }
            else
            {
                // Vulkan orders discrete GPUs first (index 0); avoid WMI index mismatch against integrated GPUs.
                int preferredGpu = _gpuDeviceOverride ?? 0;
                bool loadedGpu = false;
                try
                {
                    _factory = WhisperFactory.FromPath(modelPath, new WhisperFactoryOptions
                    {
                        UseGpu = true,
                        GpuDevice = preferredGpu,
                        UseFlashAttention = false,
                    });
                    _selectedGpuDevice = preferredGpu;
                    loadedGpu = true;
                }
                catch
                {
                    if (preferredGpu != 0)
                    {
                        try
                        {
                            _factory = WhisperFactory.FromPath(modelPath, new WhisperFactoryOptions
                            {
                                UseGpu = true,
                                GpuDevice = 0,
                                UseFlashAttention = false,
                            });
                            _selectedGpuDevice = 0;
                            loadedGpu = true;
                        }
                        catch
                        {
                            // Fall through to CPU below.
                        }
                    }
                }

                if (!loadedGpu)
                {
                    _selectedGpuDevice = null;
                    _factory = WhisperFactory.FromPath(modelPath, new WhisperFactoryOptions
                    {
                        UseGpu = false,
                        UseFlashAttention = false,
                    });
                }
            }

            _loadedModelId = resolvedModelId;
            _activeBackend = DetectLoadedBackendLabel(_selectedGpuDevice);
        }

        string normalizedLang = CaptionTextCleaner.NormalizeLanguageCode(languageMode);
        bool isAutoLang = string.IsNullOrWhiteSpace(normalizedLang) ||
                          string.Equals(normalizedLang, "auto", StringComparison.OrdinalIgnoreCase);
        string langKey = isAutoLang ? "auto" : normalizedLang.Split('-')[0];
        string promptKey = string.IsNullOrWhiteSpace(customPrompt) ? string.Empty : customPrompt.Trim();
        string processorKey = $"{resolvedModelId}|{langKey}|{promptKey}";

        if (_factory is not null &&
            (_cachedFinalProcessor is null ||
             _cachedInterimProcessor is null ||
             !string.Equals(_cachedProcessorKey, processorKey, StringComparison.Ordinal)))
        {
            _cachedFinalProcessor?.Dispose();
            _cachedFinalProcessor = null;
            _cachedInterimProcessor?.Dispose();
            _cachedInterimProcessor = null;
            _cachedProcessorKey = null;

            int threads = Math.Clamp(Environment.ProcessorCount / 2, 2, 6);
            _cachedFinalProcessor = BuildProcessor(_factory, threads, isAutoLang, langKey, promptKey, isFinal: true);
            _cachedInterimProcessor = BuildProcessor(_factory, threads, isAutoLang, langKey, promptKey, isFinal: false);
            _cachedProcessorKey = processorKey;
        }

        return (normalizedLang, isAutoLang);
    }

    private static WhisperProcessor BuildProcessor(
        WhisperFactory factory,
        int threads,
        bool isAutoLang,
        string langKey,
        string promptKey,
        bool isFinal)
    {
        WhisperProcessorBuilder builder = factory.CreateBuilder()
            .WithThreads(threads)
            .WithProbabilities()
            .WithNoContext()
            .WithTemperature(0.0f)
            .WithNoSpeechThreshold(0.6f);

        if (isFinal)
        {
            // Full native 30s audio_ctx + Beam Search gives markedly higher accuracy on large-v3-turbo.
            builder = builder
                .WithTemperatureInc(0.2f)
                .WithEntropyThreshold(2.4f)
                .WithLogProbThreshold(-1.0f)
                .WithBeamSearchSamplingStrategy(static b => b.WithBeamSize(2));
        }
        else
        {
            builder = builder.WithGreedySamplingStrategy(static g => g.WithBestOf(1));
        }

        builder = isAutoLang
            ? builder.WithLanguage("auto").WithLanguageDetection()
            : builder.WithLanguage(langKey);

        if (!string.IsNullOrEmpty(promptKey))
        {
            builder = builder.WithPrompt(promptKey);
        }

        return builder.Build();
    }

    private static (GgmlType Type, QuantizationType Quantization) MapGgmlModel(string modelId) =>
        modelId.Trim().ToLowerInvariant() switch
        {
            "base-q5_1" or "base" => (GgmlType.Base, QuantizationType.Q5_1),
            "small-q5_1" => (GgmlType.Small, QuantizationType.Q5_1),
            "small" => (GgmlType.Small, QuantizationType.NoQuantization),
            "medium" => (GgmlType.Medium, QuantizationType.NoQuantization),
            "large-v3-turbo" => (GgmlType.LargeV3Turbo, QuantizationType.NoQuantization),
            _ => (GgmlType.LargeV3Turbo, QuantizationType.Q5_0),
        };

    private static string DetectLoadedBackendLabel(int? gpuDevice) =>
        !gpuDevice.HasValue
            ? "CPU"
            : RuntimeOptions.LoadedLibrary switch
            {
                RuntimeLibrary.Vulkan => $"Vulkan GPU #{gpuDevice.Value}",
                RuntimeLibrary.Cuda or RuntimeLibrary.Cuda12 => "CUDA GPU",
                RuntimeLibrary.CoreML => "CoreML",
                RuntimeLibrary.OpenVino => "OpenVINO",
                RuntimeLibrary.Cpu or RuntimeLibrary.CpuNoAvx => "CPU",
                _ => "Whisper Local",
            };
}
