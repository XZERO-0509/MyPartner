using System.Runtime.InteropServices;
using MyPartner.Host.Interop;

namespace MyPartner.Host.Services;

/// <summary>
/// Pure DSP beat &amp; bass envelope extractor operating on interleaved PCM/IEEE-float audio blocks.
/// </summary>
internal sealed class BeatEnergyProcessor
{
    private double _lowPassState;
    private double _avgBass;
    private double _peakFloor = 0.04;
    private double _pulse;

    public void Reset()
    {
        _lowPassState = 0;
        _avgBass = 0;
        _peakFloor = 0.04;
        _pulse = 0;
    }

    public MediaBeatPayload ProcessSilence(double elapsedSec)
    {
        double decay = elapsedSec > 0 ? Math.Exp(-elapsedSec / 0.14) : 0.85;
        _pulse *= decay;
        _avgBass *= decay;
        if (_pulse < 0.015)
        {
            _pulse = 0;
        }

        return new MediaBeatPayload(0, 0, Math.Round(_pulse, 3));
    }

    public MediaBeatPayload ProcessInterleavedFloat(ReadOnlySpan<float> samples, int channels, int sampleRate)
    {
        if (samples.IsEmpty || channels <= 0 || sampleRate <= 0)
        {
            return new MediaBeatPayload(0, 0, 0);
        }

        int frames = samples.Length / channels;
        if (frames <= 0)
        {
            return new MediaBeatPayload(0, 0, 0);
        }

        double alpha = ComputeLowPassAlpha(sampleRate, cutoffHz: 165.0);
        double lp = _lowPassState;
        double sumSq = 0;
        double bassSq = 0;

        for (int f = 0; f < frames; f++)
        {
            int baseIdx = f * channels;
            double mono = 0;
            for (int c = 0; c < channels; c++)
            {
                float s = samples[baseIdx + c];
                if (float.IsFinite(s))
                {
                    mono += s;
                }
            }

            mono /= channels;
            lp += alpha * (mono - lp);
            sumSq += mono * mono;
            bassSq += lp * lp;
        }

        _lowPassState = lp;
        return FinalizeBlock(sumSq, bassSq, frames, sampleRate);
    }

    public MediaBeatPayload ProcessInterleavedPcm16(ReadOnlySpan<short> samples, int channels, int sampleRate)
    {
        if (samples.IsEmpty || channels <= 0 || sampleRate <= 0)
        {
            return new MediaBeatPayload(0, 0, 0);
        }

        int frames = samples.Length / channels;
        if (frames <= 0)
        {
            return new MediaBeatPayload(0, 0, 0);
        }

        double alpha = ComputeLowPassAlpha(sampleRate, cutoffHz: 165.0);
        double lp = _lowPassState;
        double sumSq = 0;
        double bassSq = 0;
        const double invScale = 1.0 / 32768.0;

        for (int f = 0; f < frames; f++)
        {
            int baseIdx = f * channels;
            double mono = 0;
            for (int c = 0; c < channels; c++)
            {
                mono += samples[baseIdx + c] * invScale;
            }

            mono /= channels;
            lp += alpha * (mono - lp);
            sumSq += mono * mono;
            bassSq += lp * lp;
        }

        _lowPassState = lp;
        return FinalizeBlock(sumSq, bassSq, frames, sampleRate);
    }

    private MediaBeatPayload FinalizeBlock(double sumSq, double bassSq, int frames, int sampleRate)
    {
        double rms = Math.Sqrt(sumSq / frames);
        double bassRms = Math.Sqrt(bassSq / frames);
        double blockSec = (double)frames / sampleRate;

        if (rms < 0.0005)
        {
            return ProcessSilence(blockSec);
        }

        _peakFloor = Math.Max(0.035, Math.Max(_peakFloor * Math.Exp(-blockSec / 2.2), rms * 1.15));
        double normEnergy = Math.Clamp(rms / _peakFloor, 0.0, 1.0);
        double normBass = Math.Clamp((bassRms * 1.45) / _peakFloor, 0.0, 1.0);

        if (_avgBass <= 0)
        {
            _avgBass = normBass;
        }
        else
        {
            double rate = normBass > _avgBass ? 0.22 : 0.08;
            _avgBass = (_avgBass * (1.0 - rate)) + (normBass * rate);
        }

        double decay = Math.Exp(-Math.Max(blockSec, 0.01) / 0.14);
        _pulse *= decay;

        if (normBass > _avgBass * 1.14 && normBass > 0.06)
        {
            double attack = Math.Clamp((normBass - (_avgBass * 0.85)) * 2.1, 0.0, 1.0);
            _pulse = Math.Max(_pulse, attack);
        }
        else
        {
            _pulse = Math.Max(_pulse, normBass * 0.55);
        }

        return new MediaBeatPayload(
            Energy: Math.Round(normEnergy, 3),
            Bass: Math.Round(normBass, 3),
            Pulse: Math.Round(Math.Clamp(_pulse, 0.0, 1.0), 3));
    }

    private static double ComputeLowPassAlpha(int sampleRate, double cutoffHz)
    {
        double dt = 1.0 / sampleRate;
        double rc = 1.0 / (2.0 * Math.PI * cutoffHz);
        return dt / (rc + dt);
    }
}

/// <summary>
/// Passive WASAPI shared-mode loopback audio analyzer active strictly while media is playing and Beat Aura is enabled.
/// Zero microphone permission required; runs at ~30Hz and immediately drops to 0% CPU when paused or disabled.
/// </summary>
internal sealed class AudioBeatAnalyzerService : IDisposable
{
    private const long HnsPerSecond = 10_000_000L;
    private const int EmitIntervalMs = 33;

    private readonly object _lifecycleLock = new();
    private CancellationTokenSource? _workerCts;
    private Thread? _workerThread;
    private bool _playbackActive;
    private bool _featureEnabled = true;
    private bool _disposed;
    private long _lastEmitTickMs;
    private bool _sentZeroAfterStop = true;

    public event Action<MediaBeatPayload>? BeatSampled;

    public void SetPlaybackActive(bool isPlaying)
    {
        lock (_lifecycleLock)
        {
            if (_disposed || _playbackActive == isPlaying)
            {
                return;
            }

            _playbackActive = isPlaying;
            ReconcileWorkerLocked();
        }
    }

    public void UpdateSettings(HostSettingsSnapshot settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_lifecycleLock)
        {
            if (_disposed)
            {
                return;
            }

            bool enabled = settings.ModuleMediaEnabled && settings.MusicBeatAuraEnabled;
            if (_featureEnabled == enabled)
            {
                return;
            }

            _featureEnabled = enabled;
            ReconcileWorkerLocked();
        }
    }

    private void ReconcileWorkerLocked()
    {
        bool shouldRun = !_disposed && _playbackActive && _featureEnabled;
        if (shouldRun)
        {
            if (_workerCts is not null)
            {
                return;
            }

            var cts = new CancellationTokenSource();
            _workerCts = cts;
            _sentZeroAfterStop = false;
            var thread = new Thread(() => RunCaptureWorker(cts.Token))
            {
                IsBackground = true,
                Name = "MyPartner.WasapiBeatAnalyzer",
                Priority = ThreadPriority.BelowNormal,
            };
            thread.SetApartmentState(ApartmentState.MTA);
            _workerThread = thread;
            thread.Start();
        }
        else
        {
            StopWorkerLocked();
        }
    }

    private void StopWorkerLocked()
    {
        CancellationTokenSource? cts = _workerCts;
        _workerCts = null;
        _workerThread = null;

        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Ignore concurrent disposal.
            }

            cts.Dispose();
        }

        if (!_sentZeroAfterStop && !_disposed)
        {
            _sentZeroAfterStop = true;
            EmitBeatSafe(new MediaBeatPayload(0, 0, 0), force: true);
        }
    }

    private void RunCaptureWorker(CancellationToken token)
    {
        var processor = new BeatEnergyProcessor();
        byte[] managedScratch = [];

        while (!token.IsCancellationRequested)
        {
            CoreAudioEndpointClient.IMMDeviceEnumerator? enumerator = null;
            CoreAudioEndpointClient.IMMDevice? device = null;
            CoreAudioEndpointClient.IAudioClient? audioClient = null;
            CoreAudioEndpointClient.IAudioCaptureClient? captureClient = null;
            nint pMixFormat = 0;
            bool started = false;

            try
            {
                Type? enumeratorType = Type.GetTypeFromCLSID(CoreAudioEndpointClient.ClsidMmDeviceEnumeratorShared);
                if (enumeratorType is null)
                {
                    break;
                }

                enumerator = Activator.CreateInstance(enumeratorType) as CoreAudioEndpointClient.IMMDeviceEnumerator;
                if (enumerator is null ||
                    enumerator.GetDefaultAudioEndpoint((int)EDataFlow.Render, (int)ERole.Multimedia, out device) < 0 ||
                    device is null)
                {
                    WaitRetry(token);
                    continue;
                }

                Guid iidAudioClient = CoreAudioEndpointClient.IidIAudioClient;
                if (device.Activate(ref iidAudioClient, CoreAudioEndpointClient.WasapiClsCtxAll, nint.Zero, out object clientObj) < 0 ||
                    clientObj is not CoreAudioEndpointClient.IAudioClient client)
                {
                    WaitRetry(token);
                    continue;
                }

                audioClient = client;
                if (audioClient.GetMixFormat(out pMixFormat) < 0 || pMixFormat == 0)
                {
                    WaitRetry(token);
                    continue;
                }

                CoreAudioEndpointClient.WasapiSampleEncoding encoding = CoreAudioEndpointClient.DetectWasapiEncoding(
                    pMixFormat,
                    out int channels,
                    out int sampleRate,
                    out int blockAlign);
                if (encoding == CoreAudioEndpointClient.WasapiSampleEncoding.Unsupported)
                {
                    WaitRetry(token);
                    continue;
                }

                int initHr = audioClient.Initialize(
                    CoreAudioEndpointClient.AudioClientShareModeShared,
                    CoreAudioEndpointClient.AudioClientStreamFlagsLoopback,
                    hnsBufferDuration: HnsPerSecond / 10,
                    hnsPeriodicity: 0,
                    pFormat: pMixFormat,
                    audioSessionGuid: nint.Zero);
                if (initHr < 0)
                {
                    WaitRetry(token);
                    continue;
                }

                Guid iidCapture = CoreAudioEndpointClient.IidIAudioCaptureClient;
                if (audioClient.GetService(ref iidCapture, out object captureObj) < 0 ||
                    captureObj is not CoreAudioEndpointClient.IAudioCaptureClient capClient)
                {
                    WaitRetry(token);
                    continue;
                }

                captureClient = capClient;
                if (audioClient.Start() < 0)
                {
                    WaitRetry(token);
                    continue;
                }

                started = true;
                processor.Reset();
                int consecutiveSilentTicks = 0;

                while (!token.IsCancellationRequested)
                {
                    bool processedAny = false;
                    while (!token.IsCancellationRequested)
                    {
                        int nextHr = captureClient.GetNextPacketSize(out uint packetFrames);
                        if (nextHr < 0)
                        {
                            throw new COMException("WASAPI GetNextPacketSize failed.", nextHr);
                        }

                        if (packetFrames == 0)
                        {
                            break;
                        }

                        int getHr = captureClient.GetBuffer(
                            out nint pData,
                            out uint numFrames,
                            out uint flags,
                            out _,
                            out _);
                        if (getHr < 0)
                        {
                            throw new COMException("WASAPI GetBuffer failed.", getHr);
                        }

                        try
                        {
                            if (numFrames > 0)
                            {
                                processedAny = true;
                                bool isSilent = (flags & CoreAudioEndpointClient.AudioClientBufferFlagsSilent) != 0 || pData == 0;
                                MediaBeatPayload frame;
                                if (isSilent)
                                {
                                    frame = processor.ProcessSilence((double)numFrames / sampleRate);
                                }
                                else
                                {
                                    int totalBytes = checked((int)numFrames * blockAlign);
                                    if (managedScratch.Length < totalBytes)
                                    {
                                        managedScratch = new byte[totalBytes];
                                    }

                                    Marshal.Copy(pData, managedScratch, 0, totalBytes);
                                    frame = encoding == CoreAudioEndpointClient.WasapiSampleEncoding.Float32
                                        ? processor.ProcessInterleavedFloat(
                                            MemoryMarshal.Cast<byte, float>(managedScratch.AsSpan(0, totalBytes)),
                                            channels,
                                            sampleRate)
                                        : processor.ProcessInterleavedPcm16(
                                            MemoryMarshal.Cast<byte, short>(managedScratch.AsSpan(0, totalBytes)),
                                            channels,
                                            sampleRate);
                                }

                                bool isZeroFrame = frame.Energy <= 0 && frame.Pulse <= 0;
                                if (!isZeroFrame)
                                {
                                    consecutiveSilentTicks = 0;
                                    EmitBeatSafe(frame, force: false);
                                }
                                else if (consecutiveSilentTicks < 2)
                                {
                                    consecutiveSilentTicks++;
                                    EmitBeatSafe(frame, force: false);
                                }
                            }
                        }
                        finally
                        {
                            _ = captureClient.ReleaseBuffer(numFrames);
                        }
                    }

                    if (!processedAny)
                    {
                        MediaBeatPayload decayed = processor.ProcessSilence(0.02);
                        if (decayed.Pulse > 0)
                        {
                            consecutiveSilentTicks = 0;
                            EmitBeatSafe(decayed, force: false);
                        }
                        else if (consecutiveSilentTicks == 0)
                        {
                            consecutiveSilentTicks = 1;
                            EmitBeatSafe(new MediaBeatPayload(0, 0, 0), force: false);
                        }
                    }

                    _ = token.WaitHandle.WaitOne(20);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException or OverflowException)
            {
                System.Diagnostics.Debug.WriteLine($"WASAPI loopback cycle interrupted: {ex.Message}");
                WaitRetry(token);
            }
            finally
            {
                if (started && audioClient is not null)
                {
                    try
                    {
                        _ = audioClient.Stop();
                    }
                    catch (COMException)
                    {
                        // Endpoint may already be disconnected.
                    }
                }

                if (pMixFormat != 0)
                {
                    Marshal.FreeCoTaskMem(pMixFormat);
                }

                ReleaseComSafe(captureClient);
                ReleaseComSafe(audioClient);
                ReleaseComSafe(device);
                ReleaseComSafe(enumerator);
            }
        }
    }

    private void EmitBeatSafe(MediaBeatPayload payload, bool force)
    {
        long now = Environment.TickCount64;
        if (!force && now - Volatile.Read(ref _lastEmitTickMs) < EmitIntervalMs)
        {
            return;
        }

        Volatile.Write(ref _lastEmitTickMs, now);
        try
        {
            BeatSampled?.Invoke(payload);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"AudioBeatAnalyzerService callback failed: {ex.Message}");
        }
    }

    private static void WaitRetry(CancellationToken token)
    {
        if (!token.IsCancellationRequested)
        {
            _ = token.WaitHandle.WaitOne(1500);
        }
    }

    private static void ReleaseComSafe(object? obj)
    {
        if (obj is not null && Marshal.IsComObject(obj))
        {
            try
            {
                _ = Marshal.ReleaseComObject(obj);
            }
            catch (COMException)
            {
                // Ignore COM teardown error.
            }
        }
    }

    public void Dispose()
    {
        lock (_lifecycleLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _playbackActive = false;
            StopWorkerLocked();
        }
    }
}
