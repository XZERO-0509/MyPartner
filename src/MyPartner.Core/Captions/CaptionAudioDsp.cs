using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace MyPartner.Core.Captions;

public readonly record struct CaptionAudioChunk(
    float[] Samples,
    double AverageRms,
    bool IsInterim,
    bool IsFinalizeOnly = false);

/// <summary>
/// Pure PCM/IEEE-float conversion, 16 kHz mono resampling, soft-clip stream mixing, WAV encoding,
/// and energy-VAD utterance chunking with 300ms pre-roll ring buffer.
/// </summary>
public static class CaptionAudioDsp
{
    public const int TargetSampleRate = 16000;

    public static float[] ConvertToMono16kFloat(
        ReadOnlySpan<byte> rawBytes,
        int channels,
        int sampleRate,
        bool isIeeeFloat,
        int blockAlign)
    {
        if (rawBytes.IsEmpty || channels <= 0 || sampleRate <= 0 || blockAlign <= 0)
        {
            return [];
        }

        int frameCount = rawBytes.Length / blockAlign;
        if (frameCount <= 0)
        {
            return [];
        }

        float[] monoSource = frameCount <= 4096 ? new float[frameCount] : new float[frameCount];
        if (isIeeeFloat)
        {
            ReadOnlySpan<float> floatSamples = MemoryMarshal.Cast<byte, float>(rawBytes[..(frameCount * blockAlign)]);
            for (int f = 0; f < frameCount; f++)
            {
                int baseIdx = f * channels;
                double sum = 0;
                for (int c = 0; c < channels && (baseIdx + c) < floatSamples.Length; c++)
                {
                    float s = floatSamples[baseIdx + c];
                    if (float.IsFinite(s))
                    {
                        sum += s;
                    }
                }

                monoSource[f] = Math.Clamp((float)(sum / channels), -1f, 1f);
            }
        }
        else
        {
            ReadOnlySpan<short> pcm16Samples = MemoryMarshal.Cast<byte, short>(rawBytes[..(frameCount * blockAlign)]);
            const float invScale = 1f / 32768f;
            for (int f = 0; f < frameCount; f++)
            {
                int baseIdx = f * channels;
                double sum = 0;
                for (int c = 0; c < channels && (baseIdx + c) < pcm16Samples.Length; c++)
                {
                    sum += pcm16Samples[baseIdx + c] * invScale;
                }

                monoSource[f] = Math.Clamp((float)(sum / channels), -1f, 1f);
            }
        }

        if (sampleRate == TargetSampleRate)
        {
            return monoSource;
        }

        int targetFrames = Math.Max(1, (int)Math.Round(frameCount * ((double)TargetSampleRate / sampleRate)));
        float[] resampled = new float[targetFrames];

        if (sampleRate > TargetSampleRate)
        {
            // Boxcar average across each output bin prevents aliasing when downsampling 44.1/48/96 kHz -> 16 kHz.
            double ratio = (double)sampleRate / TargetSampleRate;
            for (int i = 0; i < targetFrames; i++)
            {
                double startPos = i * ratio;
                double endPos = (i + 1) * ratio;
                int startIdx = Math.Clamp((int)Math.Floor(startPos), 0, frameCount - 1);
                int endIdx = Math.Clamp((int)Math.Ceiling(endPos), startIdx + 1, frameCount);

                double sum = 0;
                int count = 0;
                for (int k = startIdx; k < endIdx; k++)
                {
                    sum += monoSource[k];
                    count++;
                }

                resampled[i] = count > 0 ? (float)(sum / count) : monoSource[startIdx];
            }
        }
        else
        {
            double step = (double)(frameCount - 1) / Math.Max(1, targetFrames - 1);
            for (int i = 0; i < targetFrames; i++)
            {
                double pos = i * step;
                int idx0 = Math.Clamp((int)pos, 0, frameCount - 1);
                int idx1 = Math.Min(idx0 + 1, frameCount - 1);
                float frac = (float)(pos - idx0);
                resampled[i] = monoSource[idx0] + ((monoSource[idx1] - monoSource[idx0]) * frac);
            }
        }

        return resampled;
    }

    public static (double Rms, double Dbfs, double MeterLevel) ComputeRmsAndDbfs(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty)
        {
            return (0, -90.0, 0);
        }

        double sumSq = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            float s = samples[i];
            sumSq += s * s;
        }

        double rms = Math.Sqrt(sumSq / samples.Length);
        double dbfs = rms > 1e-6 ? 20.0 * Math.Log10(rms) : -90.0;
        double meter = Math.Clamp((dbfs + 60.0) / 54.0, 0.0, 1.0);
        return (rms, dbfs, meter);
    }

    public static void MixStreamsSoftClip(
        ReadOnlySpan<float> primary,
        ReadOnlySpan<float> secondary,
        Span<float> destination)
    {
        int len = destination.Length;
        for (int i = 0; i < len; i++)
        {
            float a = i < primary.Length ? primary[i] : 0f;
            float b = i < secondary.Length ? secondary[i] : 0f;
            float sum = a + b;
            destination[i] = MathF.Abs(sum) > 0.92f ? MathF.Tanh(sum) : sum;
        }
    }

    public static byte[] EncodeWav16kPcm16(ReadOnlySpan<float> samples)
    {
        int dataSize = samples.Length * 2;
        byte[] wav = new byte[44 + dataSize];
        Span<byte> header = wav.AsSpan(0, 44);

        header[0] = (byte)'R';
        header[1] = (byte)'I';
        header[2] = (byte)'F';
        header[3] = (byte)'F';
        BinaryPrimitives.WriteInt32LittleEndian(header[4..8], 36 + dataSize);
        header[8] = (byte)'W';
        header[9] = (byte)'A';
        header[10] = (byte)'V';
        header[11] = (byte)'E';
        header[12] = (byte)'f';
        header[13] = (byte)'m';
        header[14] = (byte)'t';
        header[15] = (byte)' ';
        BinaryPrimitives.WriteInt32LittleEndian(header[16..20], 16);
        BinaryPrimitives.WriteInt16LittleEndian(header[20..22], 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(header[22..24], 1); // Mono
        BinaryPrimitives.WriteInt32LittleEndian(header[24..28], TargetSampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(header[28..32], TargetSampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(header[32..34], 2);
        BinaryPrimitives.WriteInt16LittleEndian(header[34..36], 16);
        header[36] = (byte)'d';
        header[37] = (byte)'a';
        header[38] = (byte)'t';
        header[39] = (byte)'a';
        BinaryPrimitives.WriteInt32LittleEndian(header[40..44], dataSize);

        Span<byte> pcm = wav.AsSpan(44);
        for (int i = 0; i < samples.Length; i++)
        {
            short q = (short)Math.Clamp(MathF.Round(samples[i] * 32767f), -32768f, 32767f);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.Slice(i * 2, 2), q);
        }

        return wav;
    }

    public static byte[] EncodeRawPcm16(ReadOnlySpan<float> samples)
    {
        byte[] pcm = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++)
        {
            short q = (short)Math.Clamp(MathF.Round(samples[i] * 32767f), -32768f, 32767f);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2, 2), q);
        }

        return pcm;
    }

    /// <summary>
    /// Normalizes quiet speech recordings toward optimal Whisper encoder levels (-16 dBFS target RMS)
    /// without boosting pure silence or clipping louder peaks, improving both transcription &amp; language-ID accuracy.
    /// </summary>
    public static float[] NormalizeForSpeech(ReadOnlySpan<float> samples16k)
    {
        if (samples16k.IsEmpty)
        {
            return [];
        }

        double sumSq = 0;
        float peak = 0;
        for (int i = 0; i < samples16k.Length; i++)
        {
            float s = samples16k[i];
            sumSq += s * s;
            float abs = MathF.Abs(s);
            if (abs > peak)
            {
                peak = abs;
            }
        }

        double rms = Math.Sqrt(sumSq / samples16k.Length);
        float[] output = samples16k.ToArray();
        if (rms < 0.0025 || rms >= 0.14)
        {
            return output;
        }

        float targetGain = Math.Clamp((float)(0.15 / rms), 1.0f, 8.0f);
        float safePeakGain = peak > 0.001f ? Math.Min(targetGain, 0.90f / peak) : targetGain;
        float gain = Math.Max(1.0f, safePeakGain);
        if (gain <= 1.05f)
        {
            return output;
        }

        for (int i = 0; i < output.Length; i++)
        {
            float scaled = output[i] * gain;
            output[i] = MathF.Abs(scaled) > 0.90f ? MathF.Tanh(scaled) : scaled;
        }

        return output;
    }
}

/// <summary>
/// Stateful energy-VAD speech chunker with 300ms pre-roll ring buffer, adaptive noise floor,
/// pause segmentation, and max-duration slicing for low-latency accurate STT.
/// </summary>
public sealed class SpeechUtteranceChunker
{
    private const int PreRollCapacity = 4800; // 300 ms @ 16 kHz
    private const int MinSpeechSamples = 4000; // 250 ms
    private const int FirstInterimMinSamples = 12000; // 750 ms fast first-word interim
    private const int QuickFlushSilenceSamples = 4480; // 280 ms pause quick-flush
    private const int MaxInterimSilenceSamples = 1600; // Do not emit periodic interims during >100 ms silence
    private const int MaxInterimWindowSamples = 96000; // Cap periodic interim Whisper window to 6 s for low CPU
    private const int MaxHardSegmentSamples = 14 * CaptionAudioDsp.TargetSampleRate; // Matches audio_ctx=768 (~15.36s)

    private readonly float[] _preRoll = new float[PreRollCapacity];
    private int _preRollWriteIdx;
    private int _preRollCount;

    private readonly List<float> _utterance = new(CaptionAudioDsp.TargetSampleRate * 6);
    private double _utteranceEnergySum;
    private bool _inSpeech;
    private int _silenceSamples;
    private int _samplesSinceLastInterim;
    private bool _hasEmittedInterim;
    private bool _hasNewSpeechSinceLastEmit;
    private bool _pauseFlushEmitted;
    private bool _interimCoveredFullUtterance;
    private double _noiseFloorRms = 0.004;

    private double _silenceThresholdDb = -42.0;
    private int _chunkPauseMs = 650;
    private double _maxSegmentSeconds = 8.0;
    private int _interimEmitIntervalSamples = 17600;

    public SpeechUtteranceChunker(
        double silenceThresholdDb = -42.0,
        int chunkPauseMs = 650,
        double maxSegmentSeconds = 8.0,
        bool fastInterimMode = false)
    {
        Configure(silenceThresholdDb, chunkPauseMs, maxSegmentSeconds, fastInterimMode);
    }

    public void Configure(
        double silenceThresholdDb,
        int chunkPauseMs,
        double maxSegmentSeconds,
        bool fastInterimMode = false)
    {
        _silenceThresholdDb = Math.Clamp(silenceThresholdDb, -65.0, -15.0);
        _chunkPauseMs = Math.Clamp(chunkPauseMs, 300, 5000);
        _maxSegmentSeconds = Math.Clamp(maxSegmentSeconds, 3.0, 14.0);
        _interimEmitIntervalSamples = fastInterimMode ? 13600 : 17600;
    }

    public void Reset()
    {
        _preRollWriteIdx = 0;
        _preRollCount = 0;
        _utterance.Clear();
        _utteranceEnergySum = 0;
        _inSpeech = false;
        _silenceSamples = 0;
        _samplesSinceLastInterim = 0;
        _hasEmittedInterim = false;
        _hasNewSpeechSinceLastEmit = false;
        _pauseFlushEmitted = false;
        _interimCoveredFullUtterance = false;
    }

    public IReadOnlyList<CaptionAudioChunk> AppendSamples(ReadOnlySpan<float> samples16k, bool emitInterims = true)
    {
        if (samples16k.IsEmpty)
        {
            return [];
        }

        List<CaptionAudioChunk> emitted = [];
        int windowSize = 320; // 20ms windows @ 16kHz
        for (int offset = 0; offset < samples16k.Length; offset += windowSize)
        {
            ReadOnlySpan<float> frame = samples16k.Slice(offset, Math.Min(windowSize, samples16k.Length - offset));
            ProcessFrame(frame, emitInterims, emitted);
        }

        return emitted;
    }

    public CaptionAudioChunk? FlushFinal()
    {
        if (!_inSpeech || _utterance.Count < MinSpeechSamples)
        {
            Reset();
            return null;
        }

        CaptionAudioChunk chunk = BuildFinalChunkAndReset();
        return chunk;
    }

    private void ProcessFrame(ReadOnlySpan<float> frame, bool emitInterims, List<CaptionAudioChunk> emitted)
    {
        (double rms, _, _) = CaptionAudioDsp.ComputeRmsAndDbfs(frame);
        double configuredThresholdRms = Math.Pow(10.0, _silenceThresholdDb / 20.0);
        double effectiveThreshold = Math.Max(configuredThresholdRms, _noiseFloorRms * 2.2);
        bool hasVoice = rms >= effectiveThreshold;

        if (!_inSpeech)
        {
            if (hasVoice)
            {
                _inSpeech = true;
                _silenceSamples = 0;
                _samplesSinceLastInterim = 0;
                _hasEmittedInterim = false;
                _hasNewSpeechSinceLastEmit = true;
                _pauseFlushEmitted = false;
                _interimCoveredFullUtterance = false;
                AppendPreRollToUtterance();
                AppendFrameToUtterance(frame, rms);
            }
            else
            {
                // Update noise floor slowly during silence.
                _noiseFloorRms = (_noiseFloorRms * 0.96) + (Math.Min(rms, configuredThresholdRms) * 0.04);
                PushToPreRoll(frame);
            }

            return;
        }

        AppendFrameToUtterance(frame, rms);

        if (hasVoice)
        {
            _silenceSamples = 0;
            _samplesSinceLastInterim += frame.Length;
            _hasNewSpeechSinceLastEmit = true;
            _pauseFlushEmitted = false;
        }
        else
        {
            _silenceSamples += frame.Length;
        }

        int pauseSampleTarget = (_chunkPauseMs * CaptionAudioDsp.TargetSampleRate) / 1000;
        int maxSampleTarget = Math.Min(
            MaxHardSegmentSamples,
            Math.Max(
                (int)(_maxSegmentSeconds * CaptionAudioDsp.TargetSampleRate),
                pauseSampleTarget + (int)(2.5 * CaptionAudioDsp.TargetSampleRate)));

        if (_silenceSamples >= pauseSampleTarget)
        {
            if (_utterance.Count - _silenceSamples >= MinSpeechSamples)
            {
                if (emitInterims &&
                    _hasEmittedInterim &&
                    _interimCoveredFullUtterance &&
                    !_hasNewSpeechSinceLastEmit)
                {
                    // Speech already flushed cleanly during the pause interim; finalize without re-running ASR.
                    Reset();
                    emitted.Add(new CaptionAudioChunk([], 0, IsInterim: false, IsFinalizeOnly: true));
                }
                else
                {
                    int trimSilence = Math.Max(0, _silenceSamples - 2400);
                    emitted.Add(BuildFinalChunkAndReset(trimSilence));
                }
            }
            else
            {
                Reset();
            }

            return;
        }

        if (_utterance.Count >= maxSampleTarget)
        {
            emitted.Add(BuildFinalChunkAndReset(0));
            return;
        }

        if (!emitInterims)
        {
            return;
        }

        if (_silenceSamples >= QuickFlushSilenceSamples &&
            !_pauseFlushEmitted &&
            _hasNewSpeechSinceLastEmit &&
            _utterance.Count - _silenceSamples >= MinSpeechSamples)
        {
            int trimSilence = Math.Max(0, _silenceSamples - 1600);
            int takeCount = Math.Max(MinSpeechSamples, _utterance.Count - trimSilence);
            takeCount = Math.Min(takeCount, _utterance.Count);
            float[] quickSamples = _utterance.GetRange(0, takeCount).ToArray();
            (double quickRms, _, _) = CaptionAudioDsp.ComputeRmsAndDbfs(quickSamples);
            _pauseFlushEmitted = true;
            _hasEmittedInterim = true;
            _hasNewSpeechSinceLastEmit = false;
            _interimCoveredFullUtterance = true;
            _samplesSinceLastInterim = 0;
            emitted.Add(new CaptionAudioChunk(quickSamples, quickRms, IsInterim: true));
            return;
        }

        bool firstInterimReady = !_hasEmittedInterim && _utterance.Count >= FirstInterimMinSamples;
        bool periodicInterimReady = _hasEmittedInterim && _samplesSinceLastInterim >= _interimEmitIntervalSamples;
        if (_silenceSamples <= MaxInterimSilenceSamples && (firstInterimReady || periodicInterimReady))
        {
            _samplesSinceLastInterim = 0;
            int offset = Math.Max(0, _utterance.Count - MaxInterimWindowSamples);
            int count = _utterance.Count - offset;
            float[] windowSamples = _utterance.GetRange(offset, count).ToArray();
            (double winRms, _, _) = CaptionAudioDsp.ComputeRmsAndDbfs(windowSamples);
            _hasEmittedInterim = true;
            _hasNewSpeechSinceLastEmit = false;
            _interimCoveredFullUtterance = offset == 0;
            emitted.Add(new CaptionAudioChunk(windowSamples, winRms, IsInterim: true));
        }
    }

    private void PushToPreRoll(ReadOnlySpan<float> frame)
    {
        for (int i = 0; i < frame.Length; i++)
        {
            _preRoll[_preRollWriteIdx] = frame[i];
            _preRollWriteIdx = (_preRollWriteIdx + 1) % PreRollCapacity;
            if (_preRollCount < PreRollCapacity)
            {
                _preRollCount++;
            }
        }
    }

    private void AppendPreRollToUtterance()
    {
        if (_preRollCount == 0)
        {
            return;
        }

        int start = (_preRollWriteIdx - _preRollCount + PreRollCapacity) % PreRollCapacity;
        for (int i = 0; i < _preRollCount; i++)
        {
            float s = _preRoll[(start + i) % PreRollCapacity];
            _utterance.Add(s);
            _utteranceEnergySum += s * s;
        }

        _preRollCount = 0;
        _preRollWriteIdx = 0;
    }

    private void AppendFrameToUtterance(ReadOnlySpan<float> frame, double frameRms)
    {
        for (int i = 0; i < frame.Length; i++)
        {
            _utterance.Add(frame[i]);
        }

        _utteranceEnergySum += frameRms * frameRms * frame.Length;
    }

    private CaptionAudioChunk BuildFinalChunkAndReset(int trimTrailingSilenceSamples = 0)
    {
        int takeCount = Math.Max(MinSpeechSamples, _utterance.Count - Math.Max(0, trimTrailingSilenceSamples));
        takeCount = Math.Min(takeCount, _utterance.Count);
        float[] samples = _utterance.GetRange(0, takeCount).ToArray();
        double avgRms = samples.Length > 0 ? Math.Sqrt(_utteranceEnergySum / Math.Max(1, _utterance.Count)) : 0;
        Reset();
        return new CaptionAudioChunk(samples, avgRms, IsInterim: false);
    }
}
