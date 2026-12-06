using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace MyPartner.Host.Services.Ai;

/// <summary>
/// Offline Windows <see cref="OcrEngine"/> extractor used when Screen-Snip Vision falls back
/// to text-only local models or when no AI engine is reachable.
/// </summary>
internal static class OfflineOcrHelper
{
    private static readonly string[] PreferredPrefixes = ["ja", "en", "id", "zh", "ko"];

    public static async Task<string> ExtractTextFromPngAsync(
        byte[] pngBytes,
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
        using SoftwareBitmap bitmap = await decoder
            .GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied)
            .AsTask(cancellationToken)
            .ConfigureAwait(false);

        IReadOnlyList<OcrEngine> engines = ResolveEngines();
        string bestText = string.Empty;

        foreach (OcrEngine engine in engines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            OcrResult result = await engine.RecognizeAsync(bitmap).AsTask(cancellationToken).ConfigureAwait(false);
            string text = result?.Text?.Trim() ?? string.Empty;
            if (text.Length > bestText.Length)
            {
                bestText = text;
            }

            if (bestText.Length >= 40)
            {
                break;
            }
        }

        return bestText;
    }

    private static IReadOnlyList<OcrEngine> ResolveEngines()
    {
        List<OcrEngine> engines = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        OcrEngine? primary = OcrEngine.TryCreateFromUserProfileLanguages();
        if (primary is not null)
        {
            engines.Add(primary);
            seen.Add(primary.RecognizerLanguage.LanguageTag);
        }

        List<Language> ordered = OcrEngine.AvailableRecognizerLanguages
            .OrderBy(lang =>
            {
                string prefix = lang.LanguageTag.Split('-')[0];
                int idx = Array.FindIndex(PreferredPrefixes, p => string.Equals(p, prefix, StringComparison.OrdinalIgnoreCase));
                return idx >= 0 ? idx : int.MaxValue;
            })
            .ThenBy(static l => l.LanguageTag, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (Language lang in ordered)
        {
            if (engines.Count >= 3)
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
}
