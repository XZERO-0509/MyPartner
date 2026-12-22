using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using MyPartner.Core.Captions;
using MyPartner.Host.Interop;

namespace MyPartner.Host.Services.Captions;

/// <summary>
/// Captures live 16 kHz mono audio from Microphone, System Audio (WASAPI Loopback), or Both mixed
/// without ever blocking when one endpoint produces no audio packets.
/// </summary>
internal sealed class WasapiCaptionCaptureService : IDisposable
{
    private const long HnsPerSecond = 10_000_000;
    private const int MaxQueueChunks = 24;

    private readonly object _sync = new();
    private CancellationTokenSource? _cts;
    private readonly List<Thread> _threads = [];
    private bool _disposed;

    public event Action<float[], double>? AudioSamplesAvailable;
    public event Action<string>? CaptureError;

    public bool IsRunning
    {
        get
        {
            lock (_sync)
            {
                return _cts is not null && !_disposed;
            }
        }
    }

    public void Start(string audioSource, string? inputDeviceId)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            StopLocked();

            string normalized = audioSource?.Trim().ToLowerInvariant() switch
            {
                "system" => "system",
                "both" => "both",
                _ => "mic",
            };

            var cts = new CancellationTokenSource();
            _cts = cts;
            CancellationToken token = cts.Token;

            if (normalized == "both")
            {
                var micQueue = new ConcurrentQueue<float[]>();
                var sysQueue = new ConcurrentQueue<float[]>();

                StartCaptureThread("MyPartner.CaptionMic", token, samples => EnqueueBounded(micQueue, samples), EDataFlow.Capture, inputDeviceId);
                StartCaptureThread("MyPartner.CaptionLoopback", token, samples => EnqueueBounded(sysQueue, samples), EDataFlow.Render, null);

                var mixerThread = new Thread(() => RunDualMixerLoop(micQueue, sysQueue, token))
                {
                    IsBackground = true,
                    Name = "MyPartner.CaptionMixer",
                    Priority = ThreadPriority.AboveNormal,
                };
                _threads.Add(mixerThread);
                mixerThread.Start();
            }
            else if (normalized == "system")
            {
                StartCaptureThread("MyPartner.CaptionLoopback", token, EmitSingleSource, EDataFlow.Render, null);
            }
            else
            {
                StartCaptureThread("MyPartner.CaptionMic", token, EmitSingleSource, EDataFlow.Capture, inputDeviceId);
            }
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            StopLocked();
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            StopLocked();
        }
    }

    private void StartCaptureThread(
        string name,
        CancellationToken token,
        Action<float[]> onSamples,
        EDataFlow flow,
        string? explicitDeviceId)
    {
        var thread = new Thread(() => RunCaptureLoop(flow, explicitDeviceId, onSamples, token))
        {
            IsBackground = true,
            Name = name,
            Priority = ThreadPriority.AboveNormal,
        };
        thread.SetApartmentState(ApartmentState.MTA);
        _threads.Add(thread);
        thread.Start();
    }

    private void StopLocked()
    {
        CancellationTokenSource? cts = _cts;
        _cts = null;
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

        _threads.Clear();
    }

    private void EmitSingleSource(float[] samples16k)
    {
        if (samples16k.Length == 0)
        {
            return;
        }

        (_, _, double meter) = CaptionAudioDsp.ComputeRmsAndDbfs(samples16k);
        AudioSamplesAvailable?.Invoke(samples16k, meter);
    }

    private void RunDualMixerLoop(
        ConcurrentQueue<float[]> micQueue,
        ConcurrentQueue<float[]> sysQueue,
        CancellationToken token)
    {
        var micScratch = new List<float>(4096);
        var sysScratch = new List<float>(4096);

        while (!token.IsCancellationRequested)
        {
            try
            {
                Thread.Sleep(15);
            }
            catch (ThreadInterruptedException)
            {
                break;
            }

            if (token.IsCancellationRequested)
            {
                break;
            }

            DrainQueue(micQueue, micScratch);
            DrainQueue(sysQueue, sysScratch);

            int maxLen = Math.Max(micScratch.Count, sysScratch.Count);
            if (maxLen > 0)
            {
                float[] mixed = new float[maxLen];
                CaptionAudioDsp.MixStreamsSoftClip(
                    CollectionsMarshal.AsSpan(micScratch),
                    CollectionsMarshal.AsSpan(sysScratch),
                    mixed);
                (_, _, double meter) = CaptionAudioDsp.ComputeRmsAndDbfs(mixed);
                AudioSamplesAvailable?.Invoke(mixed, meter);
                micScratch.Clear();
                sysScratch.Clear();
            }
        }
    }

    private static void DrainQueue(ConcurrentQueue<float[]> queue, List<float> destination)
    {
        while (queue.TryDequeue(out float[]? chunk))
        {
            if (chunk is { Length: > 0 })
            {
                destination.AddRange(chunk);
            }
        }
    }

    private static void EnqueueBounded(ConcurrentQueue<float[]> queue, float[] samples)
    {
        if (samples.Length == 0)
        {
            return;
        }

        while (queue.Count >= MaxQueueChunks && queue.TryDequeue(out _))
        {
        }

        queue.Enqueue(samples);
    }

    private void RunCaptureLoop(
        EDataFlow flow,
        string? explicitDeviceId,
        Action<float[]> onSamples,
        CancellationToken token)
    {
        byte[] scratch = [];
        int consecutiveFailures = 0;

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
                Type? enumType = Type.GetTypeFromCLSID(CoreAudioEndpointClient.ClsidMmDeviceEnumeratorShared);
                if (enumType is null)
                {
                    CaptureError?.Invoke("Audio enumerator unavailable.");
                    break;
                }

                enumerator = Activator.CreateInstance(enumType) as CoreAudioEndpointClient.IMMDeviceEnumerator;
                if (enumerator is null)
                {
                    WaitRetry(token);
                    continue;
                }

                bool gotDevice = false;
                if (flow == EDataFlow.Capture && !string.IsNullOrWhiteSpace(explicitDeviceId))
                {
                    gotDevice = enumerator.GetDevice(explicitDeviceId, out device) >= 0 && device is not null;
                }

                if (!gotDevice)
                {
                    int role = flow == EDataFlow.Capture ? (int)ERole.Communications : (int)ERole.Multimedia;
                    gotDevice = enumerator.GetDefaultAudioEndpoint((int)flow, role, out device) >= 0 && device is not null;
                }

                if (!gotDevice || device is null)
                {
                    consecutiveFailures++;
                    if (consecutiveFailures == 3)
                    {
                        CaptureError?.Invoke(flow == EDataFlow.Capture
                            ? "No active microphone detected."
                            : "No active audio output device detected for loopback.");
                    }

                    WaitRetry(token);
                    continue;
                }

                Guid iidClient = CoreAudioEndpointClient.IidIAudioClient;
                if (device.Activate(ref iidClient, CoreAudioEndpointClient.WasapiClsCtxAll, nint.Zero, out object clientObj) < 0 ||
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
                    CaptureError?.Invoke("Unsupported WASAPI mix format.");
                    WaitRetry(token);
                    continue;
                }

                uint streamFlags = flow == EDataFlow.Render ? CoreAudioEndpointClient.AudioClientStreamFlagsLoopback : 0u;
                int hrInit = audioClient.Initialize(
                    CoreAudioEndpointClient.AudioClientShareModeShared,
                    streamFlags,
                    hnsBufferDuration: HnsPerSecond / 10,
                    hnsPeriodicity: 0,
                    pFormat: pMixFormat,
                    audioSessionGuid: nint.Zero);
                if (hrInit < 0)
                {
                    WaitRetry(token);
                    continue;
                }

                Guid iidCapture = CoreAudioEndpointClient.IidIAudioCaptureClient;
                if (audioClient.GetService(ref iidCapture, out object capObj) < 0 ||
                    capObj is not CoreAudioEndpointClient.IAudioCaptureClient capClient)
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
                consecutiveFailures = 0;
                var resampler = new StreamingResampler16k(sampleRate);
                (int bitsPerSample, bool isIeeeFloat) = encoding switch
                {
                    CoreAudioEndpointClient.WasapiSampleEncoding.Float32 => (32, true),
                    CoreAudioEndpointClient.WasapiSampleEncoding.Pcm24 => (24, false),
                    CoreAudioEndpointClient.WasapiSampleEncoding.Pcm32 => (32, false),
                    _ => (16, false),
                };
                long lastAudioTickMs = Environment.TickCount64;

                while (!token.IsCancellationRequested)
                {
                    if (captureClient.GetNextPacketSize(out uint packetFrames) < 0)
                    {
                        break;
                    }

                    if (packetFrames == 0)
                    {
                        if (flow == EDataFlow.Render)
                        {
                            long nowTick = Environment.TickCount64;
                            if (nowTick - lastAudioTickMs >= 40)
                            {
                                // Loopback stops emitting packets during silence; feed 40ms silence frames so VAD pauses flush promptly.
                                lastAudioTickMs = nowTick;
                                onSamples(new float[640]);
                            }
                        }

                        Thread.Sleep(10);
                        continue;
                    }

                    lastAudioTickMs = Environment.TickCount64;

                    while (packetFrames > 0 && !token.IsCancellationRequested)
                    {
                        int hrBuf = captureClient.GetBuffer(out nint pData, out uint numFrames, out uint flags, out _, out _);
                        if (hrBuf < 0)
                        {
                            packetFrames = 0;
                            break;
                        }

                        try
                        {
                            if (numFrames > 0)
                            {
                                bool isSilent = (flags & CoreAudioEndpointClient.AudioClientBufferFlagsSilent) != 0;
                                if (isSilent || pData == 0)
                                {
                                    float[] silentOut = resampler.PushSilenceFrames((int)numFrames);
                                    if (silentOut.Length > 0)
                                    {
                                        onSamples(silentOut);
                                    }
                                }
                                else
                                {
                                    int byteCount = checked((int)numFrames * blockAlign);
                                    if (scratch.Length < byteCount)
                                    {
                                        scratch = new byte[byteCount];
                                    }

                                    Marshal.Copy(pData, scratch, 0, byteCount);
                                    float[] resampled = resampler.ProcessRawBytes(
                                        scratch.AsSpan(0, byteCount),
                                        channels,
                                        bitsPerSample,
                                        isIeeeFloat,
                                        blockAlign);
                                    if (resampled.Length > 0)
                                    {
                                        onSamples(resampled);
                                    }
                                }
                            }
                        }
                        finally
                        {
                            _ = captureClient.ReleaseBuffer(numFrames);
                        }

                        if (captureClient.GetNextPacketSize(out packetFrames) < 0)
                        {
                            break;
                        }
                    }
                }
            }
            catch (COMException)
            {
                WaitRetry(token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                CaptureError?.Invoke($"Audio capture interrupted: {ex.Message}");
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
                        // Ignore during teardown.
                    }
                }

                if (pMixFormat != 0)
                {
                    Marshal.FreeCoTaskMem(pMixFormat);
                }

                ReleaseCom(captureClient);
                ReleaseCom(audioClient);
                ReleaseCom(device);
                ReleaseCom(enumerator);
            }
        }
    }

    private static void WaitRetry(CancellationToken token)
    {
        try
        {
            token.WaitHandle.WaitOne(500);
        }
        catch (ObjectDisposedException)
        {
            // Token disposed concurrently.
        }
    }

    private static void ReleaseCom(object? obj)
    {
        if (obj is not null && Marshal.IsComObject(obj))
        {
            try
            {
                _ = Marshal.ReleaseComObject(obj);
            }
            catch (COMException)
            {
                // Ignore transient COM error during release.
            }
        }
    }
}
