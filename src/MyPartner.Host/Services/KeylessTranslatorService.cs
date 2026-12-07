using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace MyPartner.Host.Services;

/// <summary>
/// Free keyless translation engine using Google Translate public web endpoint (<c>client=gtx</c>)
/// with automatic chunking, optional pronunciation/dictionary breakdown, and MyMemory fallback.
/// </summary>
internal sealed class KeylessTranslatorService : IDisposable
{
    private static readonly Dictionary<string, string> LanguageCodeMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["auto-detect"] = "auto",
        ["auto"] = "auto",
        ["indonesian"] = "id",
        ["indonesia"] = "id",
        ["english"] = "en",
        ["japanese"] = "ja",
        ["korean"] = "ko",
        ["chinese (simplified)"] = "zh-CN",
        ["chinese simplified"] = "zh-CN",
        ["chinese"] = "zh-CN",
        ["chinese (traditional)"] = "zh-TW",
        ["chinese traditional"] = "zh-TW",
        ["vietnamese"] = "vi",
        ["thai"] = "th",
        ["malay"] = "ms",
        ["arabic"] = "ar",
        ["spanish"] = "es",
        ["french"] = "fr",
        ["german"] = "de",
        ["italian"] = "it",
        ["portuguese"] = "pt",
        ["russian"] = "ru",
        ["dutch"] = "nl",
        ["hindi"] = "hi",
        ["turkish"] = "tr",
        ["polish"] = "pl",
        ["ukrainian"] = "uk",
        ["filipino"] = "tl",
        ["tagalog"] = "tl",
        ["javanese"] = "jw",
        ["sundanese"] = "su",
        ["swedish"] = "sv",
        ["norwegian"] = "no",
        ["danish"] = "da",
        ["finnish"] = "fi",
        ["greek"] = "el",
        ["hebrew"] = "iw",
        ["persian"] = "fa",
        ["urdu"] = "ur",
        ["bengali"] = "bn",
        ["tamil"] = "ta",
    };

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public KeylessTranslatorService(HttpMessageHandler? handler = null)
    {
        _ownsHttp = handler is null;
        HttpMessageHandler effective = handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(8),
        };
        _http = new HttpClient(effective, disposeHandler: handler is null)
        {
            Timeout = TimeSpan.FromSeconds(20),
        };
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0");
    }

    public async Task<string> TranslateAsync(
        string text,
        string? sourceLanguage,
        string? targetLanguage,
        bool includeNuance = false,
        CancellationToken cancellationToken = default)
    {
        string trimmed = (text ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return string.Empty;
        }

        string sl = ResolveLanguageCode(sourceLanguage, defaultCode: "auto");
        string tl = ResolveLanguageCode(targetLanguage, defaultCode: "id");
        if (tl == "auto")
        {
            tl = "id";
        }

        IReadOnlyList<string> chunks = SplitIntoChunks(trimmed, maxChunkLength: 1450);
        var translatedBuilder = new StringBuilder();
        var romanizationBuilder = new StringBuilder();
        List<string> vocabRows = [];

        foreach (string chunk in chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            (string translated, string? romanization, IReadOnlyList<string> vocab) =
                await TranslateChunkWithFallbackAsync(chunk, sl, tl, includeNuance && chunks.Count == 1, cancellationToken)
                    .ConfigureAwait(false);

            if (translatedBuilder.Length > 0)
            {
                translatedBuilder.AppendLine();
            }

            translatedBuilder.Append(translated);
            if (!string.IsNullOrWhiteSpace(romanization))
            {
                if (romanizationBuilder.Length > 0)
                {
                    romanizationBuilder.Append(' ');
                }

                romanizationBuilder.Append(romanization.Trim());
            }

            if (vocab.Count > 0 && vocabRows.Count == 0)
            {
                vocabRows.AddRange(vocab);
            }
        }

        if (!includeNuance)
        {
            return translatedBuilder.ToString().Trim();
        }

        var full = new StringBuilder(translatedBuilder.ToString().Trim());
        if (romanizationBuilder.Length > 0 || vocabRows.Count > 0)
        {
            full.AppendLine();
            full.AppendLine();
            full.AppendLine("### Nuance & Vocabulary Breakdown");
            if (romanizationBuilder.Length > 0)
            {
                full.AppendLine($"- **Bacaan / Pelafalan:** `{romanizationBuilder}`");
            }

            foreach (string row in vocabRows.Take(8))
            {
                full.AppendLine($"- {row}");
            }
        }

        return full.ToString().Trim();
    }

    internal static string ResolveLanguageCode(string? nameOrCode, string defaultCode)
    {
        if (string.IsNullOrWhiteSpace(nameOrCode))
        {
            return defaultCode;
        }

        string clean = nameOrCode.Trim();
        if (LanguageCodeMap.TryGetValue(clean, out string? mapped))
        {
            return mapped;
        }

        // Accept standard ISO codes directly (e.g. "id", "en", "zh-CN")
        if (clean.Length is >= 2 and <= 6 && !clean.Contains(' ', StringComparison.Ordinal))
        {
            return clean;
        }

        // Handle names with native script suffix e.g. "Japanese (日本語)"
        int parenIdx = clean.IndexOf('(', StringComparison.Ordinal);
        if (parenIdx > 0)
        {
            string beforeParen = clean[..parenIdx].Trim();
            if (LanguageCodeMap.TryGetValue(beforeParen, out string? prefixMapped))
            {
                return prefixMapped;
            }
        }

        return defaultCode;
    }

    private async Task<(string Translated, string? Romanization, IReadOnlyList<string> Vocab)> TranslateChunkWithFallbackAsync(
        string chunk,
        string sl,
        string tl,
        bool includeDictionary,
        CancellationToken ct)
    {
        try
        {
            return await TranslateViaGoogleGtxAsync(chunk, sl, tl, includeDictionary, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException)
        {
            string myMemoryText = await TranslateViaMyMemoryAsync(chunk, sl, tl, ct).ConfigureAwait(false);
            return (myMemoryText, null, []);
        }
    }

    private async Task<(string Translated, string? Romanization, IReadOnlyList<string> Vocab)> TranslateViaGoogleGtxAsync(
        string chunk,
        string sl,
        string tl,
        bool includeDictionary,
        CancellationToken ct)
    {
        string url =
            $"https://translate.googleapis.com/translate_a/single?client=gtx&sl={Uri.EscapeDataString(sl)}&tl={Uri.EscapeDataString(tl)}&dt=t&dt=rm&dt=bd&q={Uri.EscapeDataString(chunk)}";

        using HttpResponseMessage res = await _http.GetAsync(url, ct).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();

        string json = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0 || root[0].ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("Unexpected translation response format.");
        }

        var textSb = new StringBuilder();
        var romajiSb = new StringBuilder();
        foreach (JsonElement segment in root[0].EnumerateArray())
        {
            if (segment.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            if (segment.GetArrayLength() > 0 && segment[0].ValueKind == JsonValueKind.String)
            {
                textSb.Append(segment[0].GetString());
            }

            string? rm = null;
            if (segment.GetArrayLength() > 2 && segment[2].ValueKind == JsonValueKind.String)
            {
                rm = segment[2].GetString();
            }

            if (string.IsNullOrWhiteSpace(rm) && segment.GetArrayLength() > 3 && segment[3].ValueKind == JsonValueKind.String)
            {
                rm = segment[3].GetString();
            }

            if (!string.IsNullOrWhiteSpace(rm))
            {
                romajiSb.Append(rm).Append(' ');
            }
        }

        string translated = textSb.ToString().Trim();
        if (string.IsNullOrEmpty(translated))
        {
            throw new InvalidOperationException("Empty translation output returned.");
        }

        List<string> vocab = [];
        if (includeDictionary && root.GetArrayLength() > 1 && root[1].ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement group in root[1].EnumerateArray())
            {
                if (group.ValueKind != JsonValueKind.Array || group.GetArrayLength() < 2)
                {
                    continue;
                }

                string? pos = group[0].ValueKind == JsonValueKind.String ? group[0].GetString() : null;
                if (group[1].ValueKind == JsonValueKind.Array)
                {
                    List<string> terms = [];
                    foreach (JsonElement t in group[1].EnumerateArray().Take(4))
                    {
                        if (t.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(t.GetString()))
                        {
                            terms.Add(t.GetString()!);
                        }
                    }

                    if (terms.Count > 0)
                    {
                        string label = string.IsNullOrWhiteSpace(pos) ? "Sinonim" : pos;
                        vocab.Add($"**{label}:** {string.Join(", ", terms)}");
                    }
                }
            }
        }

        string? romaji = romajiSb.Length > 0 ? romajiSb.ToString().Trim() : null;
        return (translated, romaji, vocab);
    }

    private async Task<string> TranslateViaMyMemoryAsync(string chunk, string sl, string tl, CancellationToken ct)
    {
        string effectiveSl = sl == "auto" ? (tl == "en" ? "id" : "en") : sl;
        string capped = chunk.Length > 480 ? chunk[..480] : chunk;
        string url =
            $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(capped)}&langpair={Uri.EscapeDataString(effectiveSl)}|{Uri.EscapeDataString(tl)}";

        using HttpResponseMessage res = await _http.GetAsync(url, ct).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();

        string json = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using JsonDocument doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("responseData", out JsonElement rd) &&
            rd.TryGetProperty("translatedText", out JsonElement tt) &&
            tt.ValueKind == JsonValueKind.String)
        {
            string? translated = tt.GetString();
            if (!string.IsNullOrWhiteSpace(translated))
            {
                return translated.Trim();
            }
        }

        throw new InvalidOperationException("Gagal menerjemahkan teks. Periksa koneksi internet.");
    }

    private static IReadOnlyList<string> SplitIntoChunks(string text, int maxChunkLength)
    {
        if (text.Length <= maxChunkLength)
        {
            return [text];
        }

        List<string> chunks = [];
        var current = new StringBuilder();
        string[] lines = text.Split('\n');
        foreach (string line in lines)
        {
            if (current.Length + line.Length + 1 > maxChunkLength && current.Length > 0)
            {
                chunks.Add(current.ToString().TrimEnd());
                current.Clear();
            }

            if (line.Length > maxChunkLength)
            {
                for (int i = 0; i < line.Length; i += maxChunkLength)
                {
                    int len = Math.Min(maxChunkLength, line.Length - i);
                    chunks.Add(line.Substring(i, len));
                }
            }
            else
            {
                current.AppendLine(line);
            }
        }

        if (current.Length > 0)
        {
            chunks.Add(current.ToString().TrimEnd());
        }

        return chunks;
    }

    public void Dispose()
    {
        if (_ownsHttp)
        {
            _http.Dispose();
        }
    }
}
