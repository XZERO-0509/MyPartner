using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using MyPartner.Core.Bridge;
using MyPartner.Core.Calendar;
using MyPartner.Core.Security;
using Windows.Data.Pdf;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace MyPartner.Host.Services;

/// <summary>
/// 100% offline, hardened PDF &amp; photo schedule scanner using <see cref="DocumentScanValidator"/>,
/// <see cref="ImageSanitizer"/> (EXIF/polyglot stripping), static WinRT PDF rasterization,
/// local <see cref="OcrEngine"/>, and <see cref="ScheduleTextExtractor"/>.
/// </summary>
internal sealed class DocumentScheduleScannerService : IScheduleDocumentScanner
{
    private const uint MaxPdfRenderWidthPx = 2400;
    private const uint MaxPdfRenderHeightPx = 3600;
    private const int MaxSanitizedImageDimension = 2400;
    private const int MaxOcrEnginesToTry = 3;
    private static readonly TimeSpan ScanTimeout = TimeSpan.FromSeconds(25);
    private static readonly string[] PreferredFallbackPrefixes = ["ja", "zh", "ko", "en", "id"];

    private readonly Dispatcher _dispatcher;
    private readonly Func<Window?> _getDialogOwner;

    public DocumentScheduleScannerService(Dispatcher dispatcher, Func<Window?> getDialogOwner)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _getDialogOwner = getDialogOwner ?? throw new ArgumentNullException(nameof(getDialogOwner));
    }

    public async Task<ScheduleScanResult> PickAndScanAsync(CancellationToken cancellationToken = default)
    {
        string? selectedPath = await PickDocumentPathAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return new ScheduleScanResult(Cancelled: true, FileName: null, Events: [], Warnings: [], Truncated: false);
        }

        (DocumentScanValidationResult validation, byte[]? rawBytes) = DocumentScanValidator.ValidateAndReadFile(selectedPath);
        if (!validation.IsValid || rawBytes is null)
        {
            throw new ArgumentException(validation.RejectionReason ?? "Selected document failed security validation.");
        }

        using var scanTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        scanTimeoutCts.CancelAfter(ScanTimeout);
        CancellationToken scanToken = scanTimeoutCts.Token;

        IReadOnlyList<OcrEngine> engines = ResolveCandidateOcrEngines();
        List<SoftwareBitmap> bitmaps = validation.Kind == DocumentScanKind.Pdf
            ? await RenderPdfBitmapsAsync(rawBytes, scanToken).ConfigureAwait(false)
            : [await DecodeSanitizedImageBitmapAsync(rawBytes, scanToken).ConfigureAwait(false)];

        string fileName = Path.GetFileName(validation.CanonicalPath);
        try
        {
            ScheduleScanResult? bestResult = null;
            for (int i = 0; i < engines.Count; i++)
            {
                scanToken.ThrowIfCancellationRequested();
                IReadOnlyList<OcrLayoutLine> layoutLines = await RecognizeLayoutLinesAsync(engines[i], bitmaps, scanToken).ConfigureAwait(false);
                ScheduleScanResult candidate = ScheduleTextExtractor.ExtractFromLayout(layoutLines, DateTimeOffset.Now, fileName);

                if (bestResult is null || candidate.Events.Count > bestResult.Events.Count)
                {
                    bestResult = candidate;
                }

                // Stop early once the primary (or an earlier fallback) extracts a rich schedule.
                if (bestResult.Events.Count >= 3)
                {
                    break;
                }
            }

            return bestResult ?? ScheduleTextExtractor.Extract(string.Empty, DateTimeOffset.Now, fileName);
        }
        finally
        {
            foreach (SoftwareBitmap bmp in bitmaps)
            {
                bmp.Dispose();
            }
        }
    }

    private static async Task<SoftwareBitmap> DecodeSanitizedImageBitmapAsync(byte[] rawBytes, CancellationToken cancellationToken)
    {
        // Always strip EXIF/XMP/polyglot bytes and enforce safe raster pixel bounds before OCR.
        byte[]? cleanPng = ImageSanitizer.SanitizeToPng(
            rawBytes,
            maxWidth: MaxSanitizedImageDimension,
            maxHeight: MaxSanitizedImageDimension,
            maxInputBytes: DocumentScanValidator.MaxImageBytes);

        if (cleanPng is null || cleanPng.Length == 0)
        {
            throw new InvalidOperationException("Selected image could not be safely decoded.");
        }

        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(cleanPng.AsBuffer()).AsTask(cancellationToken).ConfigureAwait(false);
        stream.Seek(0);

        BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream).AsTask(cancellationToken).ConfigureAwait(false);
        return await decoder
            .GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied)
            .AsTask(cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<List<SoftwareBitmap>> RenderPdfBitmapsAsync(byte[] rawPdfBytes, CancellationToken cancellationToken)
    {
        using var pdfStream = new InMemoryRandomAccessStream();
        await pdfStream.WriteAsync(rawPdfBytes.AsBuffer()).AsTask(cancellationToken).ConfigureAwait(false);
        pdfStream.Seek(0);

        // Static WinRT PDF rasterization renders pages to bitmaps only (no PDF JS, launch, or URI actions).
        PdfDocument pdfDoc = await PdfDocument.LoadFromStreamAsync(pdfStream).AsTask(cancellationToken).ConfigureAwait(false);
        uint pageCount = Math.Min(pdfDoc.PageCount, (uint)DocumentScanValidator.MaxPdfPages);

        var bitmaps = new List<SoftwareBitmap>((int)pageCount);
        try
        {
            for (uint i = 0; i < pageCount; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using PdfPage page = pdfDoc.GetPage(i);
                using var pageImageStream = new InMemoryRandomAccessStream();

                double pageWidth = Math.Max(1.0, page.Size.Width);
                double pageHeight = Math.Max(1.0, page.Size.Height);
                double scale = Math.Min(MaxPdfRenderWidthPx / pageWidth, MaxPdfRenderHeightPx / pageHeight);
                uint destWidth = (uint)Math.Clamp((int)Math.Round(pageWidth * scale), 1, (int)MaxPdfRenderWidthPx);
                uint destHeight = (uint)Math.Clamp((int)Math.Round(pageHeight * scale), 1, (int)MaxPdfRenderHeightPx);

                var renderOptions = new PdfPageRenderOptions
                {
                    DestinationWidth = destWidth,
                    DestinationHeight = destHeight,
                };

                await page.RenderToStreamAsync(pageImageStream, renderOptions).AsTask(cancellationToken).ConfigureAwait(false);
                pageImageStream.Seek(0);

                BitmapDecoder decoder = await BitmapDecoder.CreateAsync(pageImageStream).AsTask(cancellationToken).ConfigureAwait(false);
                SoftwareBitmap bitmap = await decoder
                    .GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied)
                    .AsTask(cancellationToken)
                    .ConfigureAwait(false);
                bitmaps.Add(bitmap);
            }

            return bitmaps;
        }
        catch
        {
            foreach (SoftwareBitmap bmp in bitmaps)
            {
                bmp.Dispose();
            }

            throw;
        }
    }

    private static async Task<List<OcrLayoutLine>> RecognizeLayoutLinesAsync(
        OcrEngine engine,
        IReadOnlyList<SoftwareBitmap> bitmaps,
        CancellationToken cancellationToken)
    {
        var allLines = new List<OcrLayoutLine>();
        double yOffset = 0;

        foreach (SoftwareBitmap bitmap in bitmaps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            OcrResult ocrResult = await engine.RecognizeAsync(bitmap).AsTask(cancellationToken).ConfigureAwait(false);
            if (ocrResult?.Lines is not null)
            {
                foreach (OcrLine line in ocrResult.Lines)
                {
                    if (string.IsNullOrWhiteSpace(line.Text))
                    {
                        continue;
                    }

                    if (line.Words is { Count: > 0 })
                    {
                        double minX = double.MaxValue;
                        double minY = double.MaxValue;
                        double maxX = double.MinValue;
                        double maxY = double.MinValue;

                        foreach (OcrWord word in line.Words)
                        {
                            global::Windows.Foundation.Rect r = word.BoundingRect;
                            if (r.X < minX) minX = r.X;
                            if (r.Y < minY) minY = r.Y;
                            if (r.X + r.Width > maxX) maxX = r.X + r.Width;
                            if (r.Y + r.Height > maxY) maxY = r.Y + r.Height;
                        }

                        allLines.Add(new OcrLayoutLine(
                            line.Text,
                            minX,
                            yOffset + minY,
                            Math.Max(1.0, maxX - minX),
                            Math.Max(1.0, maxY - minY)));
                    }
                    else
                    {
                        allLines.Add(new OcrLayoutLine(line.Text, 0, yOffset, 0, 0));
                    }
                }
            }

            yOffset += bitmap.PixelHeight + 100.0;
        }

        return allLines;
    }

    private static IReadOnlyList<OcrEngine> ResolveCandidateOcrEngines()
    {
        var engines = new List<OcrEngine>(MaxOcrEnginesToTry);
        var seenTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        OcrEngine? primary = OcrEngine.TryCreateFromUserProfileLanguages();
        if (primary is not null)
        {
            engines.Add(primary);
            seenTags.Add(primary.RecognizerLanguage.LanguageTag);
        }

        string primaryPrefix = primary?.RecognizerLanguage.LanguageTag.Split('-')[0] ?? string.Empty;
        List<Language> orderedAvailable = OcrEngine.AvailableRecognizerLanguages
            .OrderBy(lang =>
            {
                string prefix = lang.LanguageTag.Split('-')[0];
                int idx = Array.FindIndex(
                    PreferredFallbackPrefixes,
                    p => string.Equals(p, prefix, StringComparison.OrdinalIgnoreCase));
                return idx >= 0 ? idx : int.MaxValue;
            })
            .ThenBy(static lang => lang.LanguageTag, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (Language lang in orderedAvailable)
        {
            if (engines.Count >= MaxOcrEnginesToTry)
            {
                break;
            }

            if (seenTags.Contains(lang.LanguageTag))
            {
                continue;
            }

            string prefix = lang.LanguageTag.Split('-')[0];
            if (!string.IsNullOrEmpty(primaryPrefix) &&
                string.Equals(prefix, primaryPrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            OcrEngine? candidate = OcrEngine.TryCreateFromLanguage(lang);
            if (candidate is not null)
            {
                engines.Add(candidate);
                seenTags.Add(candidate.RecognizerLanguage.LanguageTag);
            }
        }

        if (engines.Count == 0)
        {
            OcrEngine? fallback = OcrEngine.TryCreateFromLanguage(new Language("en-US"));
            if (fallback is not null)
            {
                engines.Add(fallback);
            }
        }

        if (engines.Count == 0)
        {
            throw new InvalidOperationException(
                "Windows Offline OCR language pack is unavailable. Enable an OCR language in Windows Settings (Time & Language).");
        }

        return engines;
    }

    private Task<string?> PickDocumentPathAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _dispatcher.CheckAccess()
            ? Task.FromResult(ShowOpenDialog())
            : _dispatcher.InvokeAsync(ShowOpenDialog, DispatcherPriority.Normal, cancellationToken).Task;
    }

    private string? ShowOpenDialog()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Scan Schedule from PDF or Photo (Offline)",
            Filter = "Schedule Documents (*.pdf;*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.pdf;*.png;*.jpg;*.jpeg;*.webp;*.bmp",
            CheckFileExists = true,
            Multiselect = false,
            DereferenceLinks = false,
        };

        Window? owner = _getDialogOwner();
        return (owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog()) == true
            ? dialog.FileName
            : null;
    }
}
