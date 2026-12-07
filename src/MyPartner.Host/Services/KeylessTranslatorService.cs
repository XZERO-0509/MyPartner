using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MyPartner.Host.Services;

/// <summary>
/// Free keyless translation engine using Google Translate public web endpoints
/// (<c>client=gtx</c> via HTTP POST, <c>clients5</c> neural fallback) with script-aware
/// sentence/paragraph chunking, optional pronunciation breakdown, and MyMemory last-resort fallback.
/// </summary>
internal sealed partial class KeylessTranslatorService : IDisposable
{
    private static readonly Dictionary<string, string> LanguageCodeMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["auto-detect"] = "auto",
        ["auto"] = "auto",
        ["afrikaans"] = "af",
        ["albanian"] = "sq",
        ["shqip"] = "sq",
        ["amharic"] = "am",
        ["arabic"] = "ar",
        ["armenian"] = "hy",
        ["azerbaijani"] = "az",
        ["basque"] = "eu",
        ["bengali"] = "bn",
        ["bosnian"] = "bs",
        ["bulgarian"] = "bg",
        ["burmese"] = "my",
        ["myanmar"] = "my",
        ["catalan"] = "ca",
        ["cebuano"] = "ceb",
        ["chinese (simplified)"] = "zh-CN",
        ["chinese simplified"] = "zh-CN",
        ["simplified chinese"] = "zh-CN",
        ["chinese"] = "zh-CN",
        ["chinese (traditional)"] = "zh-TW",
        ["chinese traditional"] = "zh-TW",
        ["traditional chinese"] = "zh-TW",
        ["croatian"] = "hr",
        ["czech"] = "cs",
        ["danish"] = "da",
        ["dutch"] = "nl",
        ["english"] = "en",
        ["academic english"] = "en",
        ["estonian"] = "et",
        ["filipino"] = "tl",
        ["tagalog"] = "tl",
        ["tagalog / filipino"] = "tl",
        ["finnish"] = "fi",
        ["french"] = "fr",
        ["galician"] = "gl",
        ["georgian"] = "ka",
        ["german"] = "de",
        ["greek"] = "el",
        ["gujarati"] = "gu",
        ["hebrew"] = "iw",
        ["hindi"] = "hi",
        ["hungarian"] = "hu",
        ["icelandic"] = "is",
        ["indonesian"] = "id",
        ["indonesia"] = "id",
        ["bahasa indonesia"] = "id",
        ["formal indonesian"] = "id",
        ["bahasa indonesia baku"] = "id",
        ["irish"] = "ga",
        ["italian"] = "it",
        ["japanese"] = "ja",
        ["japanese keigo (敬語)"] = "ja",
        ["japanese keigo"] = "ja",
        ["casual japanese"] = "ja",
        ["javanese"] = "jv",
        ["basa jawa"] = "jv",
        ["kannada"] = "kn",
        ["kazakh"] = "kk",
        ["khmer"] = "km",
        ["korean"] = "ko",
        ["lao"] = "lo",
        ["latin"] = "la",
        ["latvian"] = "lv",
        ["lithuanian"] = "lt",
        ["malay"] = "ms",
        ["bahasa melayu"] = "ms",
        ["malayalam"] = "ml",
        ["marathi"] = "mr",
        ["mongolian"] = "mn",
        ["nepali"] = "ne",
        ["norwegian"] = "no",
        ["persian"] = "fa",
        ["polish"] = "pl",
        ["portuguese"] = "pt",
        ["punjabi"] = "pa",
        ["romanian"] = "ro",
        ["russian"] = "ru",
        ["serbian"] = "sr",
        ["sinhala"] = "si",
        ["slovak"] = "sk",
        ["slovenian"] = "sl",
        ["spanish"] = "es",
        ["sundanese"] = "su",
        ["basa sunda"] = "su",
        ["swahili"] = "sw",
        ["swedish"] = "sv",
        ["tamil"] = "ta",
        ["telugu"] = "te",
        ["thai"] = "th",
        ["turkish"] = "tr",
        ["ukrainian"] = "uk",
        ["urdu"] = "ur",
        ["uzbek"] = "uz",
        ["vietnamese"] = "vi",
        ["welsh"] = "cy",
    };

    private static readonly Dictionary<string, string> StyleCodeAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ja-keigo"] = "ja",
        ["ja-casual"] = "ja",
        ["id-formal"] = "id",
        ["en-acad"] = "en",
        ["he"] = "iw",
        ["jw"] = "jv",
        ["fil"] = "tl",
        ["zh"] = "zh-CN",
        ["zh-hans"] = "zh-CN",
        ["zh-hant"] = "zh-TW",
    };

    private static readonly HashSet<string> ValidIsoCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "auto", "af", "sq", "am", "ar", "hy", "az", "eu", "bn", "bs", "bg", "my",
        "ca", "ceb", "zh-CN", "zh-TW", "hr", "cs", "da", "nl", "en", "et", "fi",
        "fr", "gl", "ka", "de", "el", "gu", "iw", "he", "hi", "hu", "is", "id",
        "ga", "it", "ja", "jv", "jw", "kn", "kk", "km", "ko", "lo", "la", "lv",
        "lt", "ms", "ml", "mr", "mn", "ne", "no", "fa", "pl", "pt", "pa", "ro",
        "ru", "sr", "si", "sk", "sl", "es", "su", "sw", "sv", "tl", "ta", "te",
        "th", "tr", "uk", "ur", "uz", "vi", "cy",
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
            Timeout = TimeSpan.FromSeconds(25),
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
        string trimmed = (text ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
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

        IReadOnlyList<string> chunks = SplitIntoChunks(trimmed, maxChunkLength: 3200);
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
                translatedBuilder.Append("\n\n");
            }

            translatedBuilder.Append(translated);
            if (!string.IsNullOrWhiteSpace(romanization))
            {
                string cleanRm = romanization.Trim();
                if (!string.Equals(cleanRm, translated, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(cleanRm, chunk.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    if (romanizationBuilder.Length > 0)
                    {
                        romanizationBuilder.Append(' ');
                    }

                    romanizationBuilder.Append(cleanRm);
                }
            }

            if (vocab.Count > 0 && vocabRows.Count == 0)
            {
                vocabRows.AddRange(vocab);
            }
        }

        string finalTranslation = translatedBuilder.ToString().Trim();
        if (!includeNuance)
        {
            return finalTranslation;
        }

        var full = new StringBuilder(finalTranslation);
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

        if (StyleCodeAliases.TryGetValue(clean, out string? styleAlias))
        {
            return styleAlias;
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

        // Handle slash-separated aliases e.g. "Tagalog / Filipino"
        int slashIdx = clean.IndexOf('/', StringComparison.Ordinal);
        if (slashIdx > 0)
        {
            string beforeSlash = clean[..slashIdx].Trim();
            if (LanguageCodeMap.TryGetValue(beforeSlash, out string? slashMapped))
            {
                return slashMapped;
            }
        }

        // Accept valid lowercase ISO codes only (never accept English words like "Latin" or "Czech")
        if (IsoCodeRegex().IsMatch(clean) && ValidIsoCodes.Contains(clean))
        {
            if (StyleCodeAliases.TryGetValue(clean, out string? normalizedIso))
            {
                return normalizedIso;
            }

            return clean.Contains('-', StringComparison.Ordinal) ? clean : clean.ToLowerInvariant();
        }

        return defaultCode;
    }

    internal static string DetectLikelySourceLanguage(string text, string targetCode)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            int cjkCount = 0;
            int kanaCount = 0;
            int hangulCount = 0;
            int cyrillicCount = 0;
            int arabicCount = 0;
            int thaiCount = 0;
            int devanagariCount = 0;

            foreach (char ch in text)
            {
                if ((ch >= '\u3040' && ch <= '\u309F') || (ch >= '\u30A0' && ch <= '\u30FF') || (ch >= '\uFF66' && ch <= '\uFF9F'))
                {
                    kanaCount++;
                }
                else if (ch >= '\uAC00' && ch <= '\uD7AF')
                {
                    hangulCount++;
                }
                else if ((ch >= '\u4E00' && ch <= '\u9FFF') || (ch >= '\u3400' && ch <= '\u4DBF'))
                {
                    cjkCount++;
                }
                else if (ch >= '\u0400' && ch <= '\u04FF')
                {
                    cyrillicCount++;
                }
                else if (ch >= '\u0600' && ch <= '\u06FF')
                {
                    arabicCount++;
                }
                else if (ch >= '\u0E00' && ch <= '\u0E7F')
                {
                    thaiCount++;
                }
                else if (ch >= '\u0900' && ch <= '\u097F')
                {
                    devanagariCount++;
                }
            }

            if (kanaCount > 0)
            {
                return "ja";
            }

            if (hangulCount > 0)
            {
                return "ko";
            }

            if (cjkCount > 0)
            {
                return "zh-CN";
            }

            if (cyrillicCount > 0)
            {
                return "ru";
            }

            if (arabicCount > 0)
            {
                return "ar";
            }

            if (thaiCount > 0)
            {
                return "th";
            }

            if (devanagariCount > 0)
            {
                return "hi";
            }
        }

        return string.Equals(targetCode, "en", StringComparison.OrdinalIgnoreCase) ? "id" : "en";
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
            try
            {
                string clients5Text = await TranslateViaGoogleClients5Async(chunk, sl, tl, ct).ConfigureAwait(false);
                return (clients5Text, null, []);
            }
            catch (Exception fallbackEx) when (fallbackEx is HttpRequestException or JsonException or InvalidOperationException)
            {
                string myMemoryText = await TranslateViaMyMemoryAsync(chunk, sl, tl, ct).ConfigureAwait(false);
                return (myMemoryText, null, []);
            }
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
            $"https://translate.googleapis.com/translate_a/single?client=gtx&sl={Uri.EscapeDataString(sl)}&tl={Uri.EscapeDataString(tl)}&dt=t&dt=rm&dt=bd";

        using var form = new FormUrlEncodedContent([new KeyValuePair<string, string>("q", chunk)]);
        using HttpResponseMessage res = await _http.PostAsync(url, form, ct).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();

        string json = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0 || root[0].ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("Unexpected translation response format.");
        }

        var textSb = new StringBuilder();
        var romajiParts = new List<string>();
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
                string cleanRm = rm.Trim();
                if (!romajiParts.Contains(cleanRm, StringComparer.Ordinal))
                {
                    romajiParts.Add(cleanRm);
                }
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

        string? romaji = romajiParts.Count > 0 ? string.Join(" ", romajiParts) : null;
        return (translated, romaji, vocab);
    }

    private async Task<string> TranslateViaGoogleClients5Async(string chunk, string sl, string tl, CancellationToken ct)
    {
        string url =
            $"https://clients5.google.com/translate_a/t?client=dict-chrome-ex&sl={Uri.EscapeDataString(sl)}&tl={Uri.EscapeDataString(tl)}";

        using var form = new FormUrlEncodedContent([new KeyValuePair<string, string>("q", chunk)]);
        using HttpResponseMessage res = await _http.PostAsync(url, form, ct).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();

        string json = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
        {
            throw new InvalidOperationException("Unexpected clients5 response format.");
        }

        var sb = new StringBuilder();
        foreach (JsonElement item in root.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                sb.Append(item.GetString());
            }
            else if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() > 0 && item[0].ValueKind == JsonValueKind.String)
            {
                sb.Append(item[0].GetString());
            }
        }

        string result = sb.ToString().Trim();
        if (string.IsNullOrEmpty(result))
        {
            throw new InvalidOperationException("Empty clients5 translation returned.");
        }

        return result;
    }

    private async Task<string> TranslateViaMyMemoryAsync(string chunk, string sl, string tl, CancellationToken ct)
    {
        string effectiveSl = sl == "auto" ? DetectLikelySourceLanguage(chunk, tl) : sl;
        if (string.Equals(effectiveSl, tl, StringComparison.OrdinalIgnoreCase))
        {
            effectiveSl = string.Equals(tl, "en", StringComparison.OrdinalIgnoreCase) ? "id" : "en";
        }

        IReadOnlyList<string> subChunks = SplitIntoChunks(chunk, maxChunkLength: 450);
        var combined = new StringBuilder();

        foreach (string sub in subChunks)
        {
            ct.ThrowIfCancellationRequested();
            string url =
                $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(sub)}&langpair={Uri.EscapeDataString(effectiveSl)}|{Uri.EscapeDataString(tl)}";

            using HttpResponseMessage res = await _http.GetAsync(url, ct).ConfigureAwait(false);
            res.EnsureSuccessStatusCode();

            string json = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("responseData", out JsonElement rd) ||
                !rd.TryGetProperty("translatedText", out JsonElement tt) ||
                tt.ValueKind != JsonValueKind.String)
            {
                throw new InvalidOperationException("Gagal menerjemahkan teks. Periksa koneksi internet.");
            }

            string? translated = tt.GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(translated) ||
                translated.Contains("MYMEMORY WARNING", StringComparison.OrdinalIgnoreCase) ||
                translated.Contains("PLEASE SELECT TWO DISTINCT LANGUAGES", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Gagal menerjemahkan teks via layanan cadangan.");
            }

            if (combined.Length > 0)
            {
                combined.Append(' ');
            }

            combined.Append(translated);
        }

        string result = combined.ToString().Trim();
        if (string.IsNullOrEmpty(result))
        {
            throw new InvalidOperationException("Gagal menerjemahkan teks. Periksa koneksi internet.");
        }

        return result;
    }

    internal static IReadOnlyList<string> SplitIntoChunks(string text, int maxChunkLength)
    {
        if (text.Length <= maxChunkLength)
        {
            return [text];
        }

        List<string> chunks = [];
        var current = new StringBuilder();
        string[] paragraphs = text.Split(["\n\n"], StringSplitOptions.None);

        foreach (string paragraph in paragraphs)
        {
            string trimmedPara = paragraph.Trim();
            if (trimmedPara.Length == 0)
            {
                continue;
            }

            if (current.Length > 0 && current.Length + trimmedPara.Length + 2 <= maxChunkLength)
            {
                current.Append("\n\n").Append(trimmedPara);
                continue;
            }

            if (current.Length > 0)
            {
                chunks.Add(current.ToString());
                current.Clear();
            }

            if (trimmedPara.Length <= maxChunkLength)
            {
                current.Append(trimmedPara);
                continue;
            }

            foreach (string slice in SplitParagraphCleanly(trimmedPara, maxChunkLength))
            {
                chunks.Add(slice);
            }
        }

        if (current.Length > 0)
        {
            chunks.Add(current.ToString());
        }

        return chunks;
    }

    private static IEnumerable<string> SplitParagraphCleanly(string paragraph, int maxChunkLength)
    {
        int start = 0;
        while (start < paragraph.Length)
        {
            int remaining = paragraph.Length - start;
            if (remaining <= maxChunkLength)
            {
                yield return paragraph[start..].Trim();
                yield break;
            }

            int end = start + maxChunkLength;
            int splitAt = -1;

            // Prefer newline boundary, then sentence punctuation, then space
            int minPreferred = start + (maxChunkLength / 2);
            int nl = paragraph.LastIndexOf('\n', end - 1, end - minPreferred);
            if (nl >= minPreferred)
            {
                splitAt = nl + 1;
            }
            else
            {
                for (int i = end - 1; i >= minPreferred; i--)
                {
                    char c = paragraph[i];
                    if (c is '。' or '！' or '？' or '.' or '!' or '?')
                    {
                        if (c is '.' or '!' or '?' && i + 1 < paragraph.Length && !char.IsWhiteSpace(paragraph[i + 1]))
                        {
                            continue;
                        }

                        splitAt = i + 1;
                        break;
                    }
                }
            }

            if (splitAt < 0)
            {
                int sp = paragraph.LastIndexOf(' ', end - 1, end - start);
                if (sp > start)
                {
                    splitAt = sp + 1;
                }
                else
                {
                    splitAt = end;
                }
            }

            string piece = paragraph[start..splitAt].Trim();
            if (!string.IsNullOrEmpty(piece))
            {
                yield return piece;
            }

            start = splitAt;
            while (start < paragraph.Length && char.IsWhiteSpace(paragraph[start]))
            {
                start++;
            }
        }
    }

    [GeneratedRegex(@"^(?:auto|[a-z]{2}(?:-[A-Za-z]{2,6})?|[a-z]{3})$")]
    private static partial Regex IsoCodeRegex();

    public void Dispose()
    {
        if (_ownsHttp)
        {
            _http.Dispose();
        }
    }
}
