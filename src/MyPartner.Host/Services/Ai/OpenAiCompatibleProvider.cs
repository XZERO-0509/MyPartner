using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using MyPartner.Core.Security;

namespace MyPartner.Host.Services.Ai;

/// <summary>
/// OpenAI-compatible provider supporting OpenAI, OpenRouter, DeepSeek, Groq, and local LM Studio,
/// protected by strict SSRF validation via <see cref="AiEndpointValidator"/>.
/// </summary>
internal sealed class OpenAiCompatibleProvider : IAiProvider, IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly bool _skipDnsCheckForMock;

    public OpenAiCompatibleProvider(HttpMessageHandler? handler = null, bool skipDnsCheckForMock = false)
    {
        _ownsHttp = handler is null;
        _skipDnsCheckForMock = skipDnsCheckForMock;
        HttpMessageHandler effective = handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(4),
        };
        _http = new HttpClient(effective, disposeHandler: handler is null)
        {
            Timeout = TimeSpan.FromMinutes(3),
        };
    }

    public string ProviderId => "openaiCompat";
    public bool SupportsWebSearch => false;
    public bool RequiresNetwork => true;
    public bool SupportsVision(AiExecutionRequest request) => request.OpenAiSupportsVision;

    public async IAsyncEnumerable<AiStreamChunk> StreamAsync(
        AiExecutionRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        AiEndpointValidationResult endpointCheck = _skipDnsCheckForMock
            ? AiEndpointValidator.ValidateOpenAiBaseUrl(request.BaseUrl)
            : await AiEndpointValidator.ValidateOpenAiBaseUrlWithDnsAsync(request.BaseUrl, cancellationToken).ConfigureAwait(false);

        if (!endpointCheck.IsValid || endpointCheck.NormalizedUri is null)
        {
            throw new InvalidOperationException(endpointCheck.RejectionReason ?? "Invalid OpenAI-compatible Base URL.");
        }

        string url = $"{endpointCheck.NormalizedUri.AbsoluteUri.TrimEnd('/')}/chat/completions";
        List<object> messages = BuildMessages(request);
        string bodyJson = JsonSerializer.Serialize(new
        {
            model = string.IsNullOrWhiteSpace(request.Model) ? "gpt-4o-mini" : request.Model.Trim(),
            messages,
            stream = true,
        });

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(bodyJson, Encoding.UTF8, "application/json"),
        };
        if (!string.IsNullOrWhiteSpace(request.ApiKey))
        {
            httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", request.ApiKey.Trim());
        }

        using HttpResponseMessage response = await _http
            .SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            string err = await SafeReadSnippetAsync(response, cancellationToken).ConfigureAwait(false);
            throw new HttpRequestException(
                $"Provider returned HTTP {(int)response.StatusCode}: {AiEndpointValidator.RedactSecrets(err, request.ApiKey)}",
                null,
                response.StatusCode);
        }

        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);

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

            string data = line[5..].Trim();
            if (string.IsNullOrEmpty(data))
            {
                continue;
            }

            if (data == "[DONE]")
            {
                break;
            }

            string? delta = ExtractDeltaText(data);
            if (!string.IsNullOrEmpty(delta))
            {
                yield return new AiStreamChunk(DeltaText: delta, Done: false);
            }
        }

        yield return new AiStreamChunk(Done: true);
    }

    public async Task<(bool Ok, string Message)> TestConnectionAsync(
        AiExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        AiEndpointValidationResult endpointCheck = _skipDnsCheckForMock
            ? AiEndpointValidator.ValidateOpenAiBaseUrl(request.BaseUrl)
            : await AiEndpointValidator.ValidateOpenAiBaseUrlWithDnsAsync(request.BaseUrl, cancellationToken).ConfigureAwait(false);

        if (!endpointCheck.IsValid || endpointCheck.NormalizedUri is null)
        {
            return (false, endpointCheck.RejectionReason ?? "Invalid Base URL.");
        }

        string url = $"{endpointCheck.NormalizedUri.AbsoluteUri.TrimEnd('/')}/models";
        using var httpReq = new HttpRequestMessage(HttpMethod.Get, url);
        if (!string.IsNullOrWhiteSpace(request.ApiKey))
        {
            httpReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", request.ApiKey.Trim());
        }

        try
        {
            using HttpResponseMessage res = await _http.SendAsync(httpReq, cancellationToken).ConfigureAwait(false);
            if (res.IsSuccessStatusCode)
            {
                return (true, $"Connected cleanly to {endpointCheck.NormalizedUri.Host}.");
            }

            string body = await SafeReadSnippetAsync(res, cancellationToken).ConfigureAwait(false);
            return (false, $"HTTP {(int)res.StatusCode}: {AiEndpointValidator.RedactSecrets(body, request.ApiKey)}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (false, AiEndpointValidator.RedactSecrets(ex.Message, request.ApiKey));
        }
    }

    private static List<object> BuildMessages(AiExecutionRequest request)
    {
        List<object> messages = [];
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            messages.Add(new { role = "system", content = request.SystemPrompt });
        }

        foreach (AiConversationTurn turn in request.Turns)
        {
            if (turn.ImagePngBytes is { Length: > 0 } && request.OpenAiSupportsVision)
            {
                string dataUrl = $"data:image/png;base64,{Convert.ToBase64String(turn.ImagePngBytes)}";
                messages.Add(new
                {
                    role = turn.Role,
                    content = new object[]
                    {
                        new { type = "text", text = turn.Content },
                        new { type = "image_url", image_url = new { url = dataUrl } },
                    },
                });
            }
            else
            {
                messages.Add(new { role = turn.Role, content = turn.Content });
            }
        }

        return messages;
    }

    private static string? ExtractDeltaText(string dataJson)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(dataJson);
            if (doc.RootElement.TryGetProperty("choices", out JsonElement choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0)
            {
                JsonElement choice = choices[0];
                if (choice.TryGetProperty("delta", out JsonElement delta) &&
                    delta.TryGetProperty("content", out JsonElement contentEl) &&
                    contentEl.ValueKind == JsonValueKind.String)
                {
                    return contentEl.GetString();
                }
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    private static async Task<string> SafeReadSnippetAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            string raw = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return raw.Length > 260 ? raw[..260] : raw;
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
