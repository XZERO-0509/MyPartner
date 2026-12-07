using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.RegularExpressions;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace MyPartner.Host.Services.Ai;

/// <summary>
/// Offline Windows <see cref="OcrEngine"/> extractor used when Screen-Snip Vision falls back
/// to text-only local models or when translating captured screen regions.
/// </summary>
internal static partial class OfflineOcrHelper
{
    private static readonly string[] PreferredPrefixes = ["ja", "en", "id", "zh", "ko"];

    public static Task<string> ExtractTextFromPngAsync(
        byte[] pngBytes,
        CancellationToken cancellationToken = default) =>
        ExtractTextFromPngAsync(pngBytes, sourceLanguageHint: null, cancellationToken);

    public static async Task<string> ExtractTextFromPngAsync(
        byte[] pngBytes,
        string? sourceLanguageHint,
        CancellationToken cancellationToken = default)
    {
        if (pngBytes is null || pngBytes.Length == 0)
        {
            return string.Empty;
        }

        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(pngBytes.AsBuffer()).AsTask(cancellationToken).ConfigureAwait(false);
        stream.Seek(0);

        BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream).AsTask(cancellationToken).ConfigureAwait(false);
        BitmapTransform transform = BuildUpscaleTransform(decoder.PixelWidth, decoder.PixelHeight);

        using SoftwareBitmap bitmap = await decoder
            .GetSoftwareBitmapAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                transform,
                ExifOrientationMode.RespectExifOrientation,
                ColorManagementMode.DoNotColorManage)
            .AsTask(cancellationToken)
            .ConfigureAwait(false);

        string? preferredPrefix = MapLanguageHintToOcrPrefix(sourceLanguageHint);
        IReadOnlyList<OcrEngine> engines = ResolveEngines(preferredPrefix);

        string bestText = string.Empty;
        double bestScore = double.NegativeInfinity;

        foreach (OcrEngine engine in engines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            OcrResult result = await engine.RecognizeAsync(bitmap).AsTask(cancellationToken).ConfigureAwait(false);
            string tag = engine.RecognizerLanguage.LanguageTag;
            string formatted = FormatOcrResult(result, tag);
            if (string.IsNullOrWhiteSpace(formatted))
            {
                continue;
            }

            double score = ScoreOcrResult(formatted, tag, preferredPrefix);
            if (score > bestScore)
            {
                bestScore = score;
                bestText = formatted;
            }
        }

        return bestText;
    }

    internal static string CleanupCjkOcrText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        string current = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        // Repeatedly collapse single ASCII spaces between two CJK / Kana / CJK-punctuation glyphs
        string previous;
        do
        {
            previous = current;
            current = BetweenCjkSpacesRegex().Replace(current, "$1$2");
        }
        while (!string.Equals(current, previous, StringComparison.Ordinal));

        return current.Trim();
    }

    private static BitmapTransform BuildUpscaleTransform(uint width, uint height)
    {
        var transform = new BitmapTransform();
        if (width == 0 || height == 0)
        {
            return transform;
        }

        if (width < 600 || height < 200)
        {
            double factor = width < 300 || height < 100 ? 3.0 : 2.0;
            uint maxDim = Math.Max(width, height);
            if (maxDim * factor > 2600)
            {
                factor = Math.Max(1.0, 2600.0 / maxDim);
            }

            if (factor > 1.05)
            {
                transform.ScaledWidth = (uint)Math.Round(width * factor);
                transform.ScaledHeight = (uint)Math.Round(height * factor);
                transform.InterpolationMode = BitmapInterpolationMode.Fant;
            }
        }

        return transform;
    }

    private static string? MapLanguageHintToOcrPrefix(string? sourceLanguageHint)
    {
        if (string.IsNullOrWhiteSpace(sourceLanguageHint))
        {
            return null;
        }

        string clean = sourceLanguageHint.Trim();
        if (clean.Contains("auto", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string code = KeylessTranslatorService.ResolveLanguageCode(clean, string.Empty);
        if (string.IsNullOrEmpty(code))
        {
            return null;
        }

        if (code.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            return "zh";
        }

        if (code is "ja" or "ko")
        {
            return code;
        }

        // Indonesian, Malay, European Latin-script languages work best with Latin/English OCR
        return "en";
    }

    private static string FormatOcrResult(OcrResult? result, string langTag)
    {
        if (result is null)
        {
            return string.Empty;
        }

        bool isCjk = langTag.StartsWith("ja", StringComparison.OrdinalIgnoreCase) ||
                     langTag.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ||
                     langTag.StartsWith("ko", StringComparison.OrdinalIgnoreCase);

        if (result.Lines is { Count: > 0 })
        {
            var sb = new StringBuilder();
            foreach (OcrLine line in result.Lines)
            {
                string lineText = line.Text?.Trim() ?? string.Empty;
                if (lineText.Length == 0)
                {
                    continue;
                }

                if (isCjk)
                {
                    lineText = CleanupCjkOcrText(lineText);
                }

                if (sb.Length > 0)
                {
                    sb.AppendLine();
                }

                sb.Append(lineText);
            }

            return sb.ToString().Trim();
        }

        string raw = result.Text?.Trim() ?? string.Empty;
        return isCjk ? CleanupCjkOcrText(raw) : raw;
    }

    private static double ScoreOcrResult(string text, string langTag, string? preferredPrefix)
    {
        int cjkKanaCount = 0;
        int latinCount = 0;
        int garbageCount = 0;

        foreach (char ch in text)
        {
            if ((ch >= '\u3040' && ch <= '\u30FF') || (ch >= '\u4E00' && ch <= '\u9FFF') || (ch >= '\uAC00' && ch <= '\uD7AF'))
            {
                cjkKanaCount++;
            }
            else if ((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z'))
            {
                latinCount++;
            }
            else if (!char.IsWhiteSpace(ch) && !char.IsDigit(ch) && ch is not ('.' or ',' or '!' or '?' or ':' or ';' or '-' or '\'' or '"' or '。' or '、'))
            {
                garbageCount++;
            }
        }

        double score = cjkKanaCount * 2.2 + latinCount * 1.0 - garbageCount * 1.5;

        bool engineIsJaZh = langTag.StartsWith("ja", StringComparison.OrdinalIgnoreCase) ||
                            langTag.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        if (engineIsJaZh && cjkKanaCount == 0 && latinCount > 0)
        {
            // Penalize CJK engine when text is purely Latin script
            score -= latinCount * 0.4;
        }

        if (!string.IsNullOrEmpty(preferredPrefix) &&
            langTag.StartsWith(preferredPrefix, StringComparison.OrdinalIgnoreCase))
        {
            score += 8.0;
        }

        return score;
    }

    private static IReadOnlyList<OcrEngine> ResolveEngines(string? preferredPrefix)
    {
        List<OcrEngine> engines = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrEmpty(preferredPrefix))
        {
            OcrEngine? primary = OcrEngine.TryCreateFromUserProfileLanguages();
            if (primary is not null)
            {
                engines.Add(primary);
                seen.Add(primary.RecognizerLanguage.LanguageTag);
            }
        }

        List<Language> ordered = OcrEngine.AvailableRecognizerLanguages
            .OrderBy(lang =>
            {
                string prefix = lang.LanguageTag.Split('-')[0];
                if (!string.IsNullOrEmpty(preferredPrefix) &&
                    string.Equals(prefix, preferredPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    return -1;
                }

                int idx = Array.FindIndex(PreferredPrefixes, p => string.Equals(p, prefix, StringComparison.OrdinalIgnoreCase));
                return idx >= 0 ? idx : int.MaxValue;
            })
            .ThenBy(static l => l.LanguageTag, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (Language lang in ordered)
        {
            if (engines.Count >= 4)
            {
                break;
            }

            if (!seen.Add(lang.LanguageTag))
            {
                continue;
            }

            OcrEngine? candidate = OcrEngine.TryCreateFromLanguage(lang);
            if (candidate is not null)
            {
                engines.Add(candidate);
            }
        }

        return engines;
    }

    [GeneratedRegex(@"([\u3040-\u30FF\u3400-\u9FFF\uF900-\uFAFF\u3000-\u303F\uFF01-\uFF60\uAC00-\uD7AF]) +([\u3040-\u30FF\u3400-\u9FFF\uF900-\uFAFF\u3000-\u303F\uFF01-\uFF60\uAC00-\uD7AF])")]
    private static partial Regex BetweenCjkSpacesRegex();
}
