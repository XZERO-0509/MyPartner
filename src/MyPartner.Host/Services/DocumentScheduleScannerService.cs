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
    private const uint MaxPdfRenderWidthPx = 1800;
    private const int MaxSanitizedImageDimension = 2400;
    private static readonly TimeSpan ScanTimeout = TimeSpan.FromSeconds(15);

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

        DocumentScanValidationResult validation = DocumentScanValidator.ValidateFile(selectedPath);
        if (!validation.IsValid)
        {
            throw new ArgumentException(validation.RejectionReason ?? "Selected document failed security validation.");
        }

        using var scanTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        scanTimeoutCts.CancelAfter(ScanTimeout);
        CancellationToken scanToken = scanTimeoutCts.Token;

        byte[] rawBytes = await File.ReadAllBytesAsync(validation.CanonicalPath, scanToken).ConfigureAwait(false);
        string ocrText = validation.Kind == DocumentScanKind.Pdf
            ? await ExtractTextFromPdfAsync(rawBytes, scanToken).ConfigureAwait(false)
            : await ExtractTextFromImageAsync(rawBytes, scanToken).ConfigureAwait(false);

        return ScheduleTextExtractor.Extract(
            ocrText,
            DateTimeOffset.Now,
            Path.GetFileName(validation.CanonicalPath));
    }

    private async Task<string> ExtractTextFromImageAsync(byte[] rawBytes, CancellationToken cancellationToken)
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

        OcrEngine engine = ResolveOcrEngine();
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(cleanPng.AsBuffer()).AsTask(cancellationToken).ConfigureAwait(false);
        stream.Seek(0);

        BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream).AsTask(cancellationToken).ConfigureAwait(false);
        using SoftwareBitmap bitmap = await decoder
            .GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied)
            .AsTask(cancellationToken)
            .ConfigureAwait(false);

        OcrResult ocrResult = await engine.RecognizeAsync(bitmap).AsTask(cancellationToken).ConfigureAwait(false);
        return FormatOcrLines(ocrResult);
    }

    private async Task<string> ExtractTextFromPdfAsync(byte[] rawPdfBytes, CancellationToken cancellationToken)
    {
        OcrEngine engine = ResolveOcrEngine();
        using var pdfStream = new InMemoryRandomAccessStream();
        await pdfStream.WriteAsync(rawPdfBytes.AsBuffer()).AsTask(cancellationToken).ConfigureAwait(false);
        pdfStream.Seek(0);

        // Static WinRT PDF rasterization renders pages to bitmaps only (no PDF JS, launch, or URI actions).
        PdfDocument pdfDoc = await PdfDocument.LoadFromStreamAsync(pdfStream).AsTask(cancellationToken).ConfigureAwait(false);
        uint pageCount = Math.Min(pdfDoc.PageCount, (uint)DocumentScanValidator.MaxPdfPages);

        var combinedText = new StringBuilder();
        for (uint i = 0; i < pageCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using PdfPage page = pdfDoc.GetPage(i);
            using var pageImageStream = new InMemoryRandomAccessStream();

            var renderOptions = new PdfPageRenderOptions
            {
                DestinationWidth = MaxPdfRenderWidthPx,
            };

            await page.RenderToStreamAsync(pageImageStream, renderOptions).AsTask(cancellationToken).ConfigureAwait(false);
            pageImageStream.Seek(0);

            BitmapDecoder decoder = await BitmapDecoder.CreateAsync(pageImageStream).AsTask(cancellationToken).ConfigureAwait(false);
            using SoftwareBitmap bitmap = await decoder
                .GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied)
                .AsTask(cancellationToken)
                .ConfigureAwait(false);

            OcrResult ocrResult = await engine.RecognizeAsync(bitmap).AsTask(cancellationToken).ConfigureAwait(false);
            string pageText = FormatOcrLines(ocrResult);
            if (!string.IsNullOrWhiteSpace(pageText))
            {
                combinedText.AppendLine(pageText);
            }
        }

        return combinedText.ToString();
    }

    private static OcrEngine ResolveOcrEngine()
    {
        OcrEngine? engine = OcrEngine.TryCreateFromUserProfileLanguages()
                            ?? OcrEngine.TryCreateFromLanguage(new Language("en-US"));

        return engine ?? throw new InvalidOperationException(
            "Windows Offline OCR language pack is unavailable. Enable an OCR language in Windows Settings (Time & Language).");
    }

    private static string FormatOcrLines(OcrResult result)
    {
        if (result?.Lines is null || result.Lines.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        foreach (OcrLine line in result.Lines)
        {
            if (!string.IsNullOrWhiteSpace(line.Text))
            {
                sb.AppendLine(line.Text);
            }
        }

        return sb.ToString();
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
