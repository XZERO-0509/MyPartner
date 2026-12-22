using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace MyPartner.Core.Captions;

public readonly record struct CaptionAudioChunk(
    float[] Samples,
    double AverageRms,
    bool IsInterim,
    bool IsFinalizeOnly = false,
    bool IsQuickFlush = false);

/// <summary>
/// Stateful streaming audio resampler converting interleaved Float32/PCM16/PCM24/PCM32 streams
/// to continuous 16 kHz mono float with a 2nd-order Butterworth anti-aliasing low-pass filter
/// (7.2 kHz cutoff) and fractional phase continuity across arbitrary WASAPI packet boundaries.
/// </summary>
public sealed class StreamingResampler16k
{
    private readonly int _sourceSampleRate;
    private readonly double _ratio;
    private readonly bool _useAntiAliasFilter;
    private readonly double _b0;
    private readonly double _b1;
    private readonly double _b2;
    private readonly double _a1;
    private readonly double _a2;

    private double _z1;
    private double _z2;
    private double _phase;
    private float _prevSample;
    private bool _hasPrevSample;

    public StreamingResampler16k(int sourceSampleRate)
    {
        _sourceSampleRate = Math.Max(8000, sourceSampleRate);
        _ratio = (double)_sourceSampleRate / CaptionAudioDsp.TargetSampleRate;
        _useAntiAliasFilter = _sourceSampleRate > CaptionAudioDsp.TargetSampleRate;

        if (_useAntiAliasFilter)
        {
            const double cutoffHz = 7200.0;
            const double q = 0.7071067811865476;
            double omega = 2.0 * Math.PI * cutoffHz / _sourceSampleRate;
            double sinW = Math.Sin(omega);
            double cosW = Math.Cos(omega);
            double alpha = sinW / (2.0 * q);
            double a0 = 1.0 + alpha;
            _b0 = ((1.0 - cosW) * 0.5) / a0;
            _b1 = (1.0 - cosW) / a0;
            _b2 = _b0;
            _a1 = (-2.0 * cosW) / a0;
            _a2 = (1.0 - alpha) / a0;
        }
    }

    public void Reset()
    {
        _z1 = 0;
        _z2 = 0;
        _phase = 0;
        _prevSample = 0;
        _hasPrevSample = false;
    }

    public float[] ProcessRawBytes(
        ReadOnlySpan<byte> rawBytes,
        int channels,
        int bitsPerSample,
        bool isIeeeFloat,
        int blockAlign)
    {
        if (rawBytes.IsEmpty || channels <= 0 || blockAlign <= 0)
        {
            return [];
        }

        int frameCount = rawBytes.Length / blockAlign;
        if (frameCount <= 0)
        {
            return [];
        }

        int bytesPerSample = bitsPerSample / 8;
        if (bytesPerSample <= 0)
        {
            return [];
        }

        int estimatedOut = Math.Max(1, (int)Math.Ceiling(frameCount / _ratio) + 2);
        var output = _sourceSampleRate == CaptionAudioDsp.TargetSampleRate
            ? new List<float>(frameCount)
            : new List<float>(estimatedOut);

        for (int f = 0; f < frameCount; f++)
        {
            int frameOffset = f * blockAlign;
            double sum = 0;

            if (isIeeeFloat && bytesPerSample == 4)
            {
                for (int c = 0; c < channels; c++)
                {
                    int off = frameOffset + (c * 4);
                    if (off + 4 <= rawBytes.Length)
                    {
                        float s = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(rawBytes.Slice(off, 4)));
                        if (float.IsFinite(s))
                        {
                            sum += s;
                        }
                    }
                }
            }
            else if (bytesPerSample == 2)
            {
                const double inv16 = 1.0 / 32768.0;
                for (int c = 0; c < channels; c++)
                {
                    int off = frameOffset + (c * 2);
                    if (off + 2 <= rawBytes.Length)
                    {
                        sum += BinaryPrimitives.ReadInt16LittleEndian(rawBytes.Slice(off, 2)) * inv16;
                    }
                }
            }
            else if (bytesPerSample == 3)
            {
                const double inv24 = 1.0 / 8388608.0;
                for (int c = 0; c < channels; c++)
                {
                    int off = frameOffset + (c * 3);
                    if (off + 3 <= rawBytes.Length)
                    {
                        int raw24 = rawBytes[off] | (rawBytes[off + 1] << 8) | ((sbyte)rawBytes[off + 2] << 16);
                        sum += raw24 * inv24;
                    }
                }
            }
            else if (bytesPerSample == 4)
            {
                const double inv32 = 1.0 / 2147483648.0;
                for (int c = 0; c < channels; c++)
                {
                    int off = frameOffset + (c * 4);
                    if (off + 4 <= rawBytes.Length)
                    {
                        sum += BinaryPrimitives.ReadInt32LittleEndian(rawBytes.Slice(off, 4)) * inv32;
                    }
                }
            }
            else
            {
                return [];
            }

            float mono = Math.Clamp((float)(sum / channels), -1f, 1f);
            PushMonoSample(mono, output);
        }

        return [.. output];
    }

    public float[] PushSilenceFrames(int sourceFrames)
    {
        if (sourceFrames <= 0)
        {
            return [];
        }

        if (_sourceSampleRate == CaptionAudioDsp.TargetSampleRate)
        {
            return new float[sourceFrames];
        }

        int estimatedOut = Math.Max(0, (int)Math.Ceiling(sourceFrames / _ratio) + 2);
        var output = new List<float>(estimatedOut);
        for (int f = 0; f < sourceFrames; f++)
        {
            PushMonoSample(0f, output);
        }

        return output.Count > 0 ? [.. output] : [];
    }

    private void PushMonoSample(float rawMono, List<float> output)
    {
        float filtered = rawMono;
        if (_useAntiAliasFilter)
        {
            double y = (_b0 * rawMono) + _z1;
            _z1 = (_b1 * rawMono) - (_a1 * y) + _z2;
            _z2 = (_b2 * rawMono) - (_a2 * y);
            filtered = Math.Clamp((float)y, -1f, 1f);
        }

        if (_sourceSampleRate == CaptionAudioDsp.TargetSampleRate)
        {
            output.Add(filtered);
            return;
        }

        while (_phase < 1.0)
        {
            float interp = _hasPrevSample
                ? _prevSample + ((float)_phase * (filtered - _prevSample))
                : filtered;
            output.Add(interp);
            _phase += _ratio;
        }

        _phase -= 1.0;
        _prevSample = filtered;
        _hasPrevSample = true;
    }
}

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

        var resampler = new StreamingResampler16k(sampleRate);
        int bitsPerSample = isIeeeFloat ? 32 : 16;
        return resampler.ProcessRawBytes(rawBytes, channels, bitsPerSample, isIeeeFloat, blockAlign);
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

        // Remove DC offset and sub-80 Hz microphone rumble/pops before measuring RMS or boosting speech.
        const float hpAlpha = 0.969f;
        float[] output = new float[samples16k.Length];
        float prevX = 0f;
        float prevY = 0f;
        double sumSq = 0;
        float peak = 0;

        for (int i = 0; i < samples16k.Length; i++)
        {
            float x = float.IsFinite(samples16k[i]) ? samples16k[i] : 0f;
            float y = hpAlpha * (prevY + x - prevX);
            prevX = x;
            prevY = y;
            output[i] = y;
            sumSq += y * y;
            float abs = MathF.Abs(y);
            if (abs > peak)
            {
                peak = abs;
            }
        }

        double rms = Math.Sqrt(sumSq / output.Length);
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
    private const int FirstInterimMinSamples = 19200; // 1.2 s so first interim has solid phonetic/language context
    private const int QuickFlushSilenceSamples = 4480; // 280 ms pause quick-flush
    private const int MaxInterimSilenceSamples = 1600; // Do not emit periodic interims during >100 ms silence
    private const int MaxInterimWindowSamples = 96000; // Cap periodic interim Whisper window to 6 s for low CPU
    private const int MaxHardSegmentSamples = 20 * CaptionAudioDsp.TargetSampleRate;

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
        _maxSegmentSeconds = Math.Clamp(maxSegmentSeconds, 3.0, 20.0);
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
                // Always emit the complete trimmed utterance so the final pass runs high-accuracy
                // Beam Search even if an earlier interim/quick-flush was greedy or dropped.
                int trimSilence = Math.Max(0, _silenceSamples - 2400);
                emitted.Add(BuildFinalChunkAndReset(trimSilence));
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
            emitted.Add(new CaptionAudioChunk(quickSamples, quickRms, IsInterim: true, IsFinalizeOnly: false, IsQuickFlush: true));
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
