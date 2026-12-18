using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MyPartner.Core.Captions;

/// <summary>
/// Cleans live STT outputs (hallucination removal, repetition filtering), normalizes ISO language
/// codes across Whisper/Groq/Deepgram/Translator, and exports valid SubRip (.srt) transcripts.
/// </summary>
public static partial class CaptionTextCleaner
{
    private static readonly Regex BracketedTagPattern = new(@"\[[^\]]{1,48}\]|\([^\)]{1,48}\)", RegexOptions.Compiled);
    private static readonly Regex MultiWhitespacePattern = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex MusicSymbolPattern = new(@"[♪♫♬]+", RegexOptions.Compiled);

    private static readonly HashSet<string> SilenceHallucinations = new(StringComparer.OrdinalIgnoreCase)
    {
        "thank you for watching",
        "thanks for watching",
        "thank you very much for watching",
        "subscribe",
        "please subscribe",
        "like and subscribe",
        "subtitles by",
        "captions by",
        "amara.org",
        "you",
        "thank you",
        "thanks",
        "bye",
        "bye bye",
        "terima kasih telah menonton",
        "terima kasih sudah menonton",
        "terima kasih banyak telah menonton",
        "jangan lupa subscribe",
        "selamat menonton",
        "ご視聴ありがとうございました",
        "ご視聴ありがとうございます",
        "字幕",
        "チャンネル登録お願いします",
        "시청해 주셔서 감사합니다",
        "구독과 좋아요 부탁드립니다",
        "谢谢观看",
        "感谢收看",
        "请订阅",
        "gracias por ver",
        "merci d'avoir regardé",
        "danke fürs zuschauen",
    };

    private static readonly Dictionary<string, string> LanguageAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["auto"] = "auto",
        ["auto-detect"] = "auto",
        ["id"] = "id",
        ["ind"] = "id",
        ["indonesian"] = "id",
        ["bahasa indonesia"] = "id",
        ["en"] = "en",
        ["eng"] = "en",
        ["english"] = "en",
        ["ja"] = "ja",
        ["jpn"] = "ja",
        ["japanese"] = "ja",
        ["ko"] = "ko",
        ["kor"] = "ko",
        ["korean"] = "ko",
        ["zh"] = "zh",
        ["zho"] = "zh",
        ["chi"] = "zh",
        ["chinese"] = "zh",
        ["zh-cn"] = "zh-CN",
        ["zh-tw"] = "zh-TW",
        ["mandarin"] = "zh",
        ["ms"] = "ms",
        ["msa"] = "ms",
        ["malay"] = "ms",
        ["jv"] = "jv",
        ["javanese"] = "jv",
        ["su"] = "su",
        ["sundanese"] = "su",
        ["vi"] = "vi",
        ["vie"] = "vi",
        ["vietnamese"] = "vi",
        ["th"] = "th",
        ["tha"] = "th",
        ["thai"] = "th",
        ["tl"] = "tl",
        ["fil"] = "tl",
        ["tagalog"] = "tl",
        ["filipino"] = "tl",
        ["es"] = "es",
        ["spa"] = "es",
        ["spanish"] = "es",
        ["fr"] = "fr",
        ["fra"] = "fr",
        ["french"] = "fr",
        ["de"] = "de",
        ["deu"] = "de",
        ["german"] = "de",
        ["ar"] = "ar",
        ["ara"] = "ar",
        ["arabic"] = "ar",
        ["pt"] = "pt",
        ["por"] = "pt",
        ["portuguese"] = "pt",
        ["ru"] = "ru",
        ["rus"] = "ru",
        ["russian"] = "ru",
        ["hi"] = "hi",
        ["hin"] = "hi",
        ["hindi"] = "hi",
        ["it"] = "it",
        ["ita"] = "it",
        ["italian"] = "it",
        ["nl"] = "nl",
        ["nld"] = "nl",
        ["dutch"] = "nl",
        ["tr"] = "tr",
        ["tur"] = "tr",
        ["turkish"] = "tr",
    };

    public static string SanitizeTranscript(string? raw, double rmsEnergy = 0.05)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string text = BracketedTagPattern.Replace(raw, " ");
        text = MusicSymbolPattern.Replace(text, " ");
        text = MultiWhitespacePattern.Replace(text, " ").Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        bool hasLetterOrDigit = text.Any(char.IsLetterOrDigit);
        if (!hasLetterOrDigit)
        {
            return string.Empty;
        }

        string strippedPunct = text.Trim().Trim('.', ',', '!', '?', ';', ':', '-', '—', '"', '\'', '。', '、', '！', '？');
        if (string.IsNullOrWhiteSpace(strippedPunct))
        {
            return string.Empty;
        }

        if (SilenceHallucinations.Contains(strippedPunct) &&
            (rmsEnergy < 0.032 || strippedPunct.Length <= 28))
        {
            return string.Empty;
        }

        if (HasPathologicalRepetition(strippedPunct))
        {
            return string.Empty;
        }

        return text;
    }

    public static string NormalizeLanguageCode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string trimmed = raw.Trim();
        if (LanguageAliases.TryGetValue(trimmed, out string? mapped))
        {
            return mapped;
        }

        string lower = trimmed.ToLowerInvariant();
        if (LanguageAliases.TryGetValue(lower, out string? mappedLower))
        {
            return mappedLower;
        }

        int dashIdx = lower.IndexOf('-');
        if (dashIdx > 0)
        {
            string basePart = lower[..dashIdx];
            if (LanguageAliases.TryGetValue(basePart, out string? baseMapped))
            {
                return trimmed;
            }
        }

        return lower.Length <= 8 ? lower : lower[..2];
    }

    public static string ToLanguageBadge(string? raw)
    {
        string normalized = NormalizeLanguageCode(raw);
        if (string.IsNullOrWhiteSpace(normalized) || string.Equals(normalized, "auto", StringComparison.OrdinalIgnoreCase))
        {
            return "AUTO";
        }

        int dashIdx = normalized.IndexOf('-');
        string code = dashIdx > 0 ? normalized[..dashIdx] : normalized;
        return code.ToUpperInvariant();
    }

    public static bool AreSameBaseLanguage(string? sourceLang, string? targetLang)
    {
        string src = NormalizeLanguageCode(sourceLang);
        string tgt = NormalizeLanguageCode(targetLang);
        if (string.IsNullOrWhiteSpace(src) ||
            string.IsNullOrWhiteSpace(tgt) ||
            string.Equals(src, "auto", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(tgt, "auto", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string srcBase = ExtractBase(src);
        string tgtBase = ExtractBase(tgt);
        return string.Equals(srcBase, tgtBase, StringComparison.OrdinalIgnoreCase);
    }

    private static readonly HashSet<string> IndonesianLexicalMarkers = new(StringComparer.OrdinalIgnoreCase)
    {
        "aku", "kamu", "saya", "yang", "tidak", "nggak", "enggak", "gak", "dengan", "untuk",
        "sudah", "udah", "kalau", "kalo", "semuanya", "terima", "kasih", "selamat", "banget",
        "bisa", "jadi", "lagi", "sekarang", "gimana", "kenapa", "apa", "kita", "mereka", "ini",
        "itu", "dari", "adalah", "atau", "juga", "belum", "harus", "mau", "buat", "hari",
        "kalian", "teman", "halo", "mantap", "bagus", "bgt", "aja", "dong", "deh", "nih",
    };

    private static readonly HashSet<string> EnglishLexicalMarkers = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "this", "that", "with", "from", "have", "would", "could", "should", "welcome",
        "everyone", "because", "really", "about", "they", "their", "you", "are", "what",
        "when", "where", "please", "thank", "thanks", "hello", "today", "stream", "live",
        "guys", "just", "like", "know", "think", "going", "right", "here", "very", "much",
    };

    public static string RefineDetectedLanguage(string? whisperLang, string? decodedText, string? previousConfidentLang = null)
    {
        string normalized = NormalizeLanguageCode(whisperLang);
        if (!string.IsNullOrWhiteSpace(decodedText))
        {
            bool hasHiraganaOrKatakana = false;
            bool hasHangul = false;
            bool hasHan = false;
            bool hasCyrillic = false;
            bool hasArabic = false;
            bool hasThai = false;
            bool hasDevanagari = false;

            foreach (char ch in decodedText)
            {
                if (ch is (>= '\u3040' and <= '\u30FF') or (>= '\uFF66' and <= '\uFF9F'))
                {
                    hasHiraganaOrKatakana = true;
                }
                else if (ch is (>= '\uAC00' and <= '\uD7AF') or (>= '\u1100' and <= '\u11FF'))
                {
                    hasHangul = true;
                }
                else if (ch is >= '\u4E00' and <= '\u9FFF')
                {
                    hasHan = true;
                }
                else if (ch is >= '\u0400' and <= '\u04FF')
                {
                    hasCyrillic = true;
                }
                else if (ch is >= '\u0600' and <= '\u06FF')
                {
                    hasArabic = true;
                }
                else if (ch is >= '\u0E00' and <= '\u0E7F')
                {
                    hasThai = true;
                }
                else if (ch is >= '\u0900' and <= '\u097F')
                {
                    hasDevanagari = true;
                }
            }

            if (hasHiraganaOrKatakana)
            {
                return "ja";
            }

            if (hasHangul)
            {
                return "ko";
            }

            if (hasHan)
            {
                return string.Equals(normalized, "zh-TW", StringComparison.OrdinalIgnoreCase) ? "zh-TW" : "zh";
            }

            if (hasThai)
            {
                return "th";
            }

            if (hasArabic)
            {
                return "ar";
            }

            if (hasDevanagari)
            {
                return "hi";
            }

            if (hasCyrillic && normalized is "" or "auto" or "en")
            {
                return "ru";
            }

            string[] tokens = decodedText.Split(
                [' ', '\t', ',', '.', '!', '?', ';', ':', '"', '\'', '(', ')', '-', '—'],
                StringSplitOptions.RemoveEmptyEntries);
            int idHits = 0;
            int enHits = 0;
            foreach (string token in tokens)
            {
                if (IndonesianLexicalMarkers.Contains(token))
                {
                    idHits++;
                }

                if (EnglishLexicalMarkers.Contains(token))
                {
                    enHits++;
                }
            }

            if (idHits >= 2 && idHits > enHits)
            {
                return "id";
            }

            if (enHits >= 2 && enHits > idHits)
            {
                return "en";
            }
        }

        if (!string.IsNullOrWhiteSpace(normalized) && !string.Equals(normalized, "auto", StringComparison.OrdinalIgnoreCase))
        {
            return normalized;
        }

        string prev = NormalizeLanguageCode(previousConfidentLang);
        return !string.IsNullOrWhiteSpace(prev) && !string.Equals(prev, "auto", StringComparison.OrdinalIgnoreCase)
            ? prev
            : "auto";
    }

    public static IReadOnlyList<string> SplitIntoWordChunks(string? text, int wordsPerChunk)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        int size = Math.Clamp(wordsPerChunk, 1, 12);
        string normalized = MultiWhitespacePattern.Replace(text.Trim(), " ");
        string[] words = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (words.Length == 1 && words[0].Length > size * 2 && !words[0].Any(static c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z'))
        {
            // Non-spaced CJK/Japanese/Chinese text fallback: slice cleanly by short glyph groups.
            int charStep = Math.Max(2, size * 2);
            string compact = words[0];
            List<string> cjkChunks = new((compact.Length + charStep - 1) / charStep);
            for (int i = 0; i < compact.Length; i += charStep)
            {
                cjkChunks.Add(compact.Substring(i, Math.Min(charStep, compact.Length - i)));
            }

            return cjkChunks;
        }

        List<string> chunks = new((words.Length + size - 1) / size);
        for (int i = 0; i < words.Length; i += size)
        {
            int len = Math.Min(size, words.Length - i);
            chunks.Add(string.Join(' ', words, i, len));
        }

        return chunks;
    }

    public static string FormatSrt(IReadOnlyList<CaptionLineEntry> lines)
    {
        if (lines is null || lines.Count == 0)
        {
            return string.Empty;
        }

        List<CaptionLineEntry> ordered = lines
            .Where(static l => l.IsFinal && !string.IsNullOrWhiteSpace(l.OriginalText))
            .OrderBy(static l => l.TimestampMs)
            .ToList();
        if (ordered.Count == 0)
        {
            ordered = lines
                .Where(static l => !string.IsNullOrWhiteSpace(l.OriginalText))
                .OrderBy(static l => l.TimestampMs)
                .ToList();
        }

        if (ordered.Count == 0)
        {
            return string.Empty;
        }

        long baseTs = ordered[0].TimestampMs;
        var sb = new StringBuilder();
        for (int i = 0; i < ordered.Count; i++)
        {
            CaptionLineEntry line = ordered[i];
            long startMs = Math.Max(0L, line.TimestampMs - baseTs);
            int duration = Math.Clamp(line.DurationMs > 0 ? line.DurationMs : 2500, 800, 12000);
            long endMs = startMs + duration;

            if (i + 1 < ordered.Count)
            {
                long nextStartMs = Math.Max(startMs + 500, ordered[i + 1].TimestampMs - baseTs);
                if (endMs > nextStartMs)
                {
                    endMs = nextStartMs;
                }
            }

            sb.Append(CultureInfo.InvariantCulture, $"{i + 1}\r\n");
            sb.Append(FormatSrtTimestamp(startMs));
            sb.Append(" --> ");
            sb.Append(FormatSrtTimestamp(endMs));
            sb.Append("\r\n");
            sb.Append(line.OriginalText.Trim());
            sb.Append("\r\n");
            if (!string.IsNullOrWhiteSpace(line.TranslatedText))
            {
                sb.Append(line.TranslatedText.Trim());
                sb.Append("\r\n");
            }
            sb.Append("\r\n");
        }

        return sb.ToString();
    }

    private static string ExtractBase(string code)
    {
        int dashIdx = code.IndexOf('-');
        return dashIdx > 0 ? code[..dashIdx] : code;
    }

    private static bool HasPathologicalRepetition(string text)
    {
        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length >= 5)
        {
            int streak = 1;
            for (int i = 1; i < words.Length; i++)
            {
                if (string.Equals(words[i], words[i - 1], StringComparison.OrdinalIgnoreCase))
                {
                    streak++;
                    if (streak >= 4)
                    {
                        return true;
                    }
                }
                else
                {
                    streak = 1;
                }
            }
        }

        // Check repeated 2-word bigram loops (e.g. "thank you thank you thank you thank you")
        if (words.Length >= 8)
        {
            for (int i = 0; i <= words.Length - 8; i++)
            {
                string w0 = words[i];
                string w1 = words[i + 1];
                int pairStreak = 1;
                for (int j = i + 2; j <= words.Length - 2; j += 2)
                {
                    if (string.Equals(words[j], w0, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(words[j + 1], w1, StringComparison.OrdinalIgnoreCase))
                    {
                        pairStreak++;
                        if (pairStreak >= 4)
                        {
                            return true;
                        }
                    }
                    else
                    {
                        break;
                    }
                }
            }
        }

        return false;
    }

    private static string FormatSrtTimestamp(long totalMs)
    {
        TimeSpan ts = TimeSpan.FromMilliseconds(Math.Max(0, totalMs));
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00},{ts.Milliseconds:000}");
    }
}
