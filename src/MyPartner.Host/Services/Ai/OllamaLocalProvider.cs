using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using MyPartner.Core.Security;

namespace MyPartner.Host.Services.Ai;

/// <summary>
/// 100% offline Ollama provider hard-pinned to loopback <c>http://127.0.0.1:{port}</c>.
/// </summary>
internal sealed class OllamaLocalProvider : IAiProvider, IDisposable
{
    private static readonly string[] VisionModelMarkers =
    [
        "gemma3",
        "llava",
        "vision",
        "vl",
        "minicpm-v",
        "moondream",
        "bakllava",
    ];

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public OllamaLocalProvider(HttpMessageHandler? handler = null)
    {
        _ownsHttp = handler is null;
        HttpMessageHandler effective = handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(2),
        };
        _http = new HttpClient(effective, disposeHandler: handler is null)
        {
            Timeout = TimeSpan.FromMinutes(4),
        };
    }

    public string ProviderId => "ollama";
    public bool SupportsWebSearch => false;
    public bool RequiresNetwork => false;

    public bool SupportsVision(AiExecutionRequest request) => IsVisionCapableModel(request.Model);

    public static bool IsVisionCapableModel(string? modelName)
    {
        if (string.IsNullOrWhiteSpace(modelName))
        {
            return false;
        }

        string lower = modelName.Trim().ToLowerInvariant();
        foreach (string marker in VisionModelMarkers)
        {
            if (lower.Contains(marker, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(int port, CancellationToken cancellationToken = default)
    {
        Uri baseUri = AiEndpointValidator.BuildPinnedOllamaBaseUri(port);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(2));

        try
        {
            using HttpResponseMessage res = await _http
                .GetAsync(new Uri(baseUri, "/api/tags"), timeoutCts.Token)
                .ConfigureAwait(false);
            if (!res.IsSuccessStatusCode)
            {
                return [];
            }

            string json = await res.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("models", out JsonElement modelsEl) ||
                modelsEl.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            List<string> names = [];
            foreach (JsonElement m in modelsEl.EnumerateArray())
            {
                if (m.TryGetProperty("name", out JsonElement nameEl) && nameEl.ValueKind == JsonValueKind.String)
                {
                    string? name = nameEl.GetString();
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        names.Add(name.Trim());
                    }
                }
            }

            return names;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return [];
        }
    }

    public async IAsyncEnumerable<AiStreamChunk> StreamAsync(
        AiExecutionRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Uri baseUri = AiEndpointValidator.BuildPinnedOllamaBaseUri(request.OllamaPort);
        string model = string.IsNullOrWhiteSpace(request.Model) ? "gemma3:4b" : request.Model.Trim();

        List<object> messages = [];
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            messages.Add(new { role = "system", content = request.SystemPrompt });
        }

        bool includeImages = IsVisionCapableModel(model);
        foreach (AiConversationTurn turn in request.Turns)
        {
            if (includeImages && turn.ImagePngBytes is { Length: > 0 })
            {
                messages.Add(new
                {
                    role = turn.Role,
                    content = turn.Content,
                    images = new[] { Convert.ToBase64String(turn.ImagePngBytes) },
                });
            }
            else
            {
                messages.Add(new { role = turn.Role, content = turn.Content });
            }
        }

        string jsonBody = JsonSerializer.Serialize(new
        {
            model,
            messages,
            stream = true,
            options = new
            {
                temperature = Math.Clamp(request.Temperature, 0.0, 1.5),
                num_predict = Math.Clamp(request.MaxOutputTokens, 512, 8192),
            },
        });

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, "/api/chat"))
        {
            Content = new StringContent(jsonBody, Encoding.UTF8, "application/json"),
        };

        using HttpResponseMessage response = await _http
            .SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            string err = await SafeReadSnippetAsync(response, cancellationToken).ConfigureAwait(false);
            throw new HttpRequestException($"Ollama returned HTTP {(int)response.StatusCode}: {err}", null, response.StatusCode);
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

            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            using JsonDocument doc = JsonDocument.Parse(line);
            string? delta = null;
            if (doc.RootElement.TryGetProperty("message", out JsonElement msgEl) &&
                msgEl.TryGetProperty("content", out JsonElement contentEl) &&
                contentEl.ValueKind == JsonValueKind.String)
            {
                delta = contentEl.GetString();
            }

            bool done = doc.RootElement.TryGetProperty("done", out JsonElement doneEl) &&
                        doneEl.ValueKind == JsonValueKind.True;

            if (!string.IsNullOrEmpty(delta) || done)
            {
                yield return new AiStreamChunk(DeltaText: delta, Done: done);
            }

            if (done)
            {
                yield break;
            }
        }

        yield return new AiStreamChunk(Done: true);
    }

    public async Task<(bool Ok, string Message)> TestConnectionAsync(
        AiExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> models = await ListModelsAsync(request.OllamaPort, cancellationToken).ConfigureAwait(false);
        if (models.Count == 0)
        {
            return (false, $"Ollama not detected on 127.0.0.1:{Math.Clamp(request.OllamaPort, 1024, 65535)}.");
        }

        string targetModel = string.IsNullOrWhiteSpace(request.Model) ? "gemma3:4b" : request.Model.Trim();
        bool hasTarget = models.Any(m => string.Equals(m, targetModel, StringComparison.OrdinalIgnoreCase) ||
                                         m.StartsWith(targetModel + ":", StringComparison.OrdinalIgnoreCase));
        return hasTarget
            ? (true, $"Ollama running ({models.Count} models). '{targetModel}' ready.")
            : (true, $"Ollama running ({models.Count} models), but '{targetModel}' was not found. Pull it with: ollama pull {targetModel}");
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
            return response.ReasonPhrase ?? "Ollama error";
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
