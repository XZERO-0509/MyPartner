using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using MyPartner.Core.Captions;

namespace MyPartner.Host.Services.Captions;

internal readonly record struct DeepgramTranscriptEvent(
    string Text,
    string DetectedLanguage,
    bool IsFinal,
    int DurationMs,
    double Confidence);

/// <summary>
/// Cloud Speech-to-Text integrations for ultra-low CPU load during live streaming/gaming:
/// 1) Groq Whisper REST API (<c>whisper-large-v3-turbo</c>)
/// 2) Deepgram Nova-3 live streaming WebSocket (<c>detect_language=true</c>, interim + final).
/// </summary>
internal sealed class CloudSpeechTranscriber : IDisposable
{
    private readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromSeconds(15),
    };

    public async Task<TranscribeSegmentResult> TranscribeGroqAsync(
        string apiKey,
        float[] samples16k,
        string languageMode,
        string customPrompt,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("Groq API key is missing.");
        }

        if (samples16k.Length == 0)
        {
            return new TranscribeSegmentResult(string.Empty, string.Empty, 0);
        }

        byte[] wavBytes = CaptionAudioDsp.EncodeWav16kPcm16(samples16k);
        using var form = new MultipartFormDataContent();
        using var fileContent = new ByteArrayContent(wavBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(fileContent, "file", "speech.wav");
        form.Add(new StringContent("whisper-large-v3-turbo"), "model");
        form.Add(new StringContent("verbose_json"), "response_format");
        form.Add(new StringContent("0"), "temperature");

        string normalizedLang = CaptionTextCleaner.NormalizeLanguageCode(languageMode);
        if (!string.IsNullOrWhiteSpace(normalizedLang) &&
            !string.Equals(normalizedLang, "auto", StringComparison.OrdinalIgnoreCase))
        {
            form.Add(new StringContent(normalizedLang.Split('-')[0]), "language");
        }

        if (!string.IsNullOrWhiteSpace(customPrompt))
        {
            form.Add(new StringContent(customPrompt.Trim()), "prompt");
        }

        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.groq.com/openai/v1/audio/transcriptions")
        {
            Content = form,
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());

        using HttpResponseMessage resp = await _http.SendAsync(req, cancellationToken).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            string shortBody = body.Length > 220 ? body[..220] : body;
            throw new HttpRequestException($"Groq Whisper HTTP {(int)resp.StatusCode}: {shortBody}");
        }

        using JsonDocument doc = JsonDocument.Parse(body);
        JsonElement root = doc.RootElement;
        string text = root.TryGetProperty("text", out JsonElement textElem) && textElem.ValueKind == JsonValueKind.String
            ? textElem.GetString() ?? string.Empty
            : string.Empty;

        string detectedLang = root.TryGetProperty("language", out JsonElement langElem) && langElem.ValueKind == JsonValueKind.String
            ? CaptionTextCleaner.NormalizeLanguageCode(langElem.GetString())
            : normalizedLang;

        double confidence = 0.92;
        if (root.TryGetProperty("segments", out JsonElement segs) &&
            segs.ValueKind == JsonValueKind.Array &&
            segs.GetArrayLength() > 0)
        {
            double noSpeechSum = 0;
            int count = 0;
            foreach (JsonElement seg in segs.EnumerateArray())
            {
                if (seg.TryGetProperty("no_speech_prob", out JsonElement nsp) && nsp.ValueKind == JsonValueKind.Number)
                {
                    noSpeechSum += nsp.GetDouble();
                    count++;
                }
            }

            if (count > 0)
            {
                double avgNoSpeech = noSpeechSum / count;
                if (avgNoSpeech >= 0.72)
                {
                    return new TranscribeSegmentResult(string.Empty, detectedLang, 0);
                }

                confidence = Math.Clamp(1.0 - avgNoSpeech, 0.0, 1.0);
            }
        }

        return new TranscribeSegmentResult(text.Trim(), detectedLang, Math.Round(confidence, 2));
    }

    public async Task<DeepgramStreamingSession> StartDeepgramSessionAsync(
        string apiKey,
        string languageMode,
        string customPrompt,
        int endpointingMs,
        Action<DeepgramTranscriptEvent> onTranscript,
        Action<string> onError,
        CancellationToken cancellationToken)
    {
        var session = new DeepgramStreamingSession(apiKey, languageMode, customPrompt, endpointingMs, onTranscript, onError);
        await session.ConnectAsync(cancellationToken).ConfigureAwait(false);
        return session;
    }

    public void Dispose()
    {
        _http.Dispose();
    }

    internal sealed class DeepgramStreamingSession : IAsyncDisposable
    {
        private readonly string _apiKey;
        private readonly string _languageMode;
        private readonly string _customPrompt;
        private readonly int _endpointingMs;
        private readonly Action<DeepgramTranscriptEvent> _onTranscript;
        private readonly Action<string> _onError;
        private readonly ClientWebSocket _ws = new();
        private readonly Channel<byte[]> _audioChannel = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });
        private readonly CancellationTokenSource _sessionCts = new();
        private Task? _sendTask;
        private Task? _receiveTask;
        private int _disposed;

        public DeepgramStreamingSession(
            string apiKey,
            string languageMode,
            string customPrompt,
            int endpointingMs,
            Action<DeepgramTranscriptEvent> onTranscript,
            Action<string> onError)
        {
            _apiKey = apiKey.Trim();
            _languageMode = languageMode;
            _customPrompt = customPrompt;
            _endpointingMs = Math.Clamp(endpointingMs, 300, 5000);
            _onTranscript = onTranscript;
            _onError = onError;
        }

        public async Task ConnectAsync(CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(_apiKey))
            {
                throw new InvalidOperationException("Deepgram API key is missing.");
            }

            var sb = new StringBuilder(
                $"wss://api.deepgram.com/v1/listen?model=nova-3&smart_format=true&punctuate=true&interim_results=true&endpointing={_endpointingMs}&encoding=linear16&sample_rate=16000&channels=1");

            string normalizedLang = CaptionTextCleaner.NormalizeLanguageCode(_languageMode);
            if (string.IsNullOrWhiteSpace(normalizedLang) ||
                string.Equals(normalizedLang, "auto", StringComparison.OrdinalIgnoreCase))
            {
                sb.Append("&detect_language=true");
            }
            else
            {
                sb.Append("&language=");
                sb.Append(Uri.EscapeDataString(normalizedLang));
            }

            if (!string.IsNullOrWhiteSpace(_customPrompt))
            {
                string[] terms = _customPrompt.Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                foreach (string term in terms.Take(20))
                {
                    if (!string.IsNullOrWhiteSpace(term))
                    {
                        sb.Append("&keyterm=");
                        sb.Append(Uri.EscapeDataString(term));
                    }
                }
            }

            _ws.Options.SetRequestHeader("Authorization", $"Token {_apiKey}");
            await _ws.ConnectAsync(new Uri(sb.ToString()), cancellationToken).ConfigureAwait(false);

            _sendTask = Task.Run(() => RunSendLoopAsync(_sessionCts.Token));
            _receiveTask = Task.Run(() => RunReceiveLoopAsync(_sessionCts.Token));
        }

        public void PushAudio16k(ReadOnlySpan<float> samples16k)
        {
            if (Volatile.Read(ref _disposed) == 1 || samples16k.IsEmpty)
            {
                return;
            }

            byte[] pcm = CaptionAudioDsp.EncodeRawPcm16(samples16k);
            _ = _audioChannel.Writer.TryWrite(pcm);
        }

        private async Task RunSendLoopAsync(CancellationToken ct)
        {
            byte[] keepAlive = Encoding.UTF8.GetBytes("{\"type\":\"KeepAlive\"}");
            try
            {
                while (!ct.IsCancellationRequested && _ws.State == WebSocketState.Open)
                {
                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));

                    try
                    {
                        if (await _audioChannel.Reader.WaitToReadAsync(timeoutCts.Token).ConfigureAwait(false))
                        {
                            while (_audioChannel.Reader.TryRead(out byte[]? pcm))
                            {
                                await _ws.SendAsync(pcm, WebSocketMessageType.Binary, endOfMessage: true, ct).ConfigureAwait(false);
                            }
                        }
                        else
                        {
                            break;
                        }
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        if (_ws.State == WebSocketState.Open)
                        {
                            await _ws.SendAsync(keepAlive, WebSocketMessageType.Text, endOfMessage: true, ct).ConfigureAwait(false);
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Expected on shutdown.
            }
            catch (Exception ex)
            {
                _onError($"Deepgram send error: {ex.Message}");
            }
        }

        private async Task RunReceiveLoopAsync(CancellationToken ct)
        {
            byte[] buffer = new byte[16384];
            var ms = new MemoryStream();
            try
            {
                while (!ct.IsCancellationRequested && _ws.State == WebSocketState.Open)
                {
                    ms.SetLength(0);
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await _ws.ReceiveAsync(buffer, ct).ConfigureAwait(false);
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            return;
                        }

                        if (result.Count > 0)
                        {
                            ms.Write(buffer, 0, result.Count);
                        }
                    }
                    while (!result.EndOfMessage);

                    if (result.MessageType != WebSocketMessageType.Text || ms.Length == 0)
                    {
                        continue;
                    }

                    string json = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                    ParseDeepgramMessage(json);
                }
            }
            catch (OperationCanceledException)
            {
                // Expected on stop.
            }
            catch (Exception ex)
            {
                _onError($"Deepgram stream closed: {ex.Message}");
            }
            finally
            {
                ms.Dispose();
            }
        }

        private void ParseDeepgramMessage(string json)
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(json);
                JsonElement root = doc.RootElement;
                if (!root.TryGetProperty("type", out JsonElement typeElem) ||
                    !string.Equals(typeElem.GetString(), "Results", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                if (!root.TryGetProperty("channel", out JsonElement channel) ||
                    !channel.TryGetProperty("alternatives", out JsonElement alts) ||
                    alts.ValueKind != JsonValueKind.Array ||
                    alts.GetArrayLength() == 0)
                {
                    return;
                }

                JsonElement firstAlt = alts[0];
                string transcript = firstAlt.TryGetProperty("transcript", out JsonElement trElem) && trElem.ValueKind == JsonValueKind.String
                    ? trElem.GetString() ?? string.Empty
                    : string.Empty;
                if (string.IsNullOrWhiteSpace(transcript))
                {
                    return;
                }

                double confidence = firstAlt.TryGetProperty("confidence", out JsonElement confElem) && confElem.ValueKind == JsonValueKind.Number
                    ? confElem.GetDouble()
                    : 0.9;

                string detectedLang = string.Empty;
                if (channel.TryGetProperty("detected_language", out JsonElement dlElem) && dlElem.ValueKind == JsonValueKind.String)
                {
                    detectedLang = CaptionTextCleaner.NormalizeLanguageCode(dlElem.GetString());
                }
                else if (firstAlt.TryGetProperty("languages", out JsonElement langsElem) &&
                         langsElem.ValueKind == JsonValueKind.Array &&
                         langsElem.GetArrayLength() > 0)
                {
                    detectedLang = CaptionTextCleaner.NormalizeLanguageCode(langsElem[0].GetString());
                }

                bool isFinal = root.TryGetProperty("is_final", out JsonElement finalElem) && finalElem.ValueKind == JsonValueKind.True;
                double durationSec = root.TryGetProperty("duration", out JsonElement durElem) && durElem.ValueKind == JsonValueKind.Number
                    ? durElem.GetDouble()
                    : 1.5;

                _onTranscript(new DeepgramTranscriptEvent(
                    transcript.Trim(),
                    detectedLang,
                    isFinal,
                    Math.Clamp((int)Math.Round(durationSec * 1000), 600, 10000),
                    Math.Round(confidence, 2)));
            }
            catch (JsonException)
            {
                // Ignore malformed WebSocket frame.
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1)
            {
                return;
            }

            _audioChannel.Writer.TryComplete();
            _sessionCts.Cancel();

            try
            {
                if (_ws.State == WebSocketState.Open)
                {
                    using var closeCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                    byte[] finalizeMsg = Encoding.UTF8.GetBytes("{\"type\":\"CloseStream\"}");
                    await _ws.SendAsync(finalizeMsg, WebSocketMessageType.Text, true, closeCts.Token).ConfigureAwait(false);
                    await _ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Done", closeCts.Token).ConfigureAwait(false);
                }
            }
            catch
            {
                // Best-effort close handshake.
            }

            if (_sendTask is not null)
            {
                try { await _sendTask.ConfigureAwait(false); } catch { }
            }

            if (_receiveTask is not null)
            {
                try { await _receiveTask.ConfigureAwait(false); } catch { }
            }

            _ws.Dispose();
            _sessionCts.Dispose();
        }
    }
}
