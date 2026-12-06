using System.Text.Json;
using System.Text.RegularExpressions;
using MyPartner.Core.Ai;

namespace MyPartner.Host.Services.Ai;

internal sealed record AiConversationTurn(
    string Role,
    string Content,
    byte[]? ImagePngBytes = null);

internal sealed record AiExecutionRequest(
    string ProviderId,
    string Model,
    string SystemPrompt,
    IReadOnlyList<AiConversationTurn> Turns,
    bool WebSearch = false,
    string? ApiKey = null,
    string? BaseUrl = null,
    int OllamaPort = 11434,
    bool OpenAiSupportsVision = false,
    double Temperature = 0.7,
    int MaxOutputTokens = 4096,
    string ThinkingLevel = "low");

internal sealed record AiStreamChunk(
    string? DeltaText = null,
    IReadOnlyList<AiCitation>? Citations = null,
    bool Done = false);

internal interface IAiProvider
{
    string ProviderId { get; }
    bool SupportsWebSearch { get; }
    bool RequiresNetwork { get; }
    bool SupportsVision(AiExecutionRequest request);

    IAsyncEnumerable<AiStreamChunk> StreamAsync(
        AiExecutionRequest request,
        CancellationToken cancellationToken = default);

    Task<(bool Ok, string Message)> TestConnectionAsync(
        AiExecutionRequest request,
        CancellationToken cancellationToken = default);
}

internal static partial class AiActionBlockParser
{
    private static readonly HashSet<string> AllowedKinds = new(StringComparer.Ordinal)
    {
        "saveNote",
        "addAgenda",
        "addChecklist",
        "startPomodoro",
    };

    [GeneratedRegex(@"```mypartner-actions\s*\r?\n([\s\S]*?)```", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ActionsFenceRegex();

    public static (string CleanContent, IReadOnlyList<AiProposedAction> Actions) ExtractActions(string rawText)
    {
        if (string.IsNullOrEmpty(rawText))
        {
            return (string.Empty, []);
        }

        List<AiProposedAction> actions = [];
        string cleaned = ActionsFenceRegex().Replace(rawText, match =>
        {
            string jsonPayload = match.Groups[1].Value.Trim();
            TryParseActionArray(jsonPayload, actions);
            return string.Empty;
        });

        return (cleaned.TrimEnd(), actions);
    }

    private static void TryParseActionArray(string jsonPayload, List<AiProposedAction> target)
    {
        if (string.IsNullOrWhiteSpace(jsonPayload))
        {
            return;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(jsonPayload);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (JsonElement elem in doc.RootElement.EnumerateArray())
            {
                if (elem.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string? kind = elem.TryGetProperty("kind", out JsonElement kEl) && kEl.ValueKind == JsonValueKind.String
                    ? kEl.GetString()
                    : null;
                string? label = elem.TryGetProperty("label", out JsonElement lEl) && lEl.ValueKind == JsonValueKind.String
                    ? lEl.GetString()
                    : null;

                if (string.IsNullOrWhiteSpace(kind) ||
                    string.IsNullOrWhiteSpace(label) ||
                    !AllowedKinds.Contains(kind))
                {
                    continue;
                }

                Dictionary<string, string> parameters = new(StringComparer.Ordinal);
                if (elem.TryGetProperty("params", out JsonElement pEl) && pEl.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty prop in pEl.EnumerateObject())
                    {
                        parameters[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                            ? (prop.Value.GetString() ?? string.Empty)
                            : prop.Value.ToString();
                    }
                }

                target.Add(new AiProposedAction(kind, label.Trim(), parameters));
                if (target.Count >= 6)
                {
                    break;
                }
            }
        }
        catch (JsonException)
        {
            // Ignore malformed model action blocks safely without corrupting response text.
        }
    }
}
