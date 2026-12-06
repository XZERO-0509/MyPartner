using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using MyPartner.Core.Ai;
using MyPartner.Core.Security;
using MyPartner.Host.Windows;
using DrawingBitmap = System.Drawing.Bitmap;
using DrawingGraphics = System.Drawing.Graphics;
using DrawingImageFormat = System.Drawing.Imaging.ImageFormat;
using DrawingPixelFormat = System.Drawing.Imaging.PixelFormat;
using DrawingSize = System.Drawing.Size;

namespace MyPartner.Host.Services.Ai;

/// <summary>
/// Captures a physical pixel rectangle across monitors, sanitizes it via <see cref="ImageSanitizer"/>
/// into clean PNG bytes strictly in RAM, and exposes short-lived <c>snipId</c> tokens.
/// </summary>
internal sealed class ScreenSnipService
{
    private const int MaxSnipBytes = 10 * 1024 * 1024;
    private const int MaxSnipDimension = 2048;
    private const int MaxStoredSnips = 8;
    private static readonly TimeSpan SnipTtl = TimeSpan.FromMinutes(5);

    private sealed record StoredSnip(byte[] PngBytes, DateTimeOffset ExpiresAt);

    private readonly Dispatcher _dispatcher;
    private readonly Func<Window?> _getOwnerForRestore;
    private readonly ConcurrentDictionary<string, StoredSnip> _snips = new(StringComparer.Ordinal);

    public ScreenSnipService(Dispatcher dispatcher, Func<Window?>? getOwnerForRestore = null)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _getOwnerForRestore = getOwnerForRestore ?? (() => null);
    }

    public async Task<AiSnipCaptureResult> CaptureInteractiveAsync(CancellationToken cancellationToken = default)
    {
        SnipPixelRect? rect = await _dispatcher.InvokeAsync(() =>
        {
            var overlay = new ScreenSnipOverlayWindow();
            bool? confirmed = overlay.ShowDialog();
            return confirmed == true ? overlay.CapturedPixelRect : null;
        }, DispatcherPriority.Normal, cancellationToken).Task.ConfigureAwait(false);

        if (rect is null)
        {
            return new AiSnipCaptureResult(Cancelled: true, null, null, 0, 0);
        }

        // Brief yield so DWM removes overlay frame completely before CopyFromScreen reads pixels.
        await Task.Delay(75, cancellationToken).ConfigureAwait(false);

        byte[] rawPng = CapturePhysicalRectAsPng(rect.Value);
        byte[]? sanitizedPng = ImageSanitizer.SanitizeToPng(
            rawPng,
            maxWidth: MaxSnipDimension,
            maxHeight: MaxSnipDimension,
            maxInputBytes: MaxSnipBytes);

        if (sanitizedPng is null || sanitizedPng.Length == 0)
        {
            throw new InvalidOperationException("Captured screen snip failed image sanitization.");
        }

        PruneExpiredSnips();
        string snipId = Guid.NewGuid().ToString("N");
        _snips[snipId] = new StoredSnip(sanitizedPng, DateTimeOffset.UtcNow.Add(SnipTtl));

        _ = _dispatcher.BeginInvoke(() =>
        {
            Window? owner = _getOwnerForRestore();
            if (owner is { IsVisible: true })
            {
                _ = owner.Activate();
            }
        });

        string previewDataUrl = $"data:image/png;base64,{Convert.ToBase64String(sanitizedPng)}";
        return new AiSnipCaptureResult(
            Cancelled: false,
            SnipId: snipId,
            PreviewDataUrl: previewDataUrl,
            Width: rect.Value.WidthPx,
            Height: rect.Value.HeightPx);
    }

    public byte[]? ConsumeSnip(string? snipId)
    {
        PruneExpiredSnips();
        if (string.IsNullOrWhiteSpace(snipId))
        {
            return null;
        }

        return _snips.TryRemove(snipId.Trim(), out StoredSnip? entry) && entry.ExpiresAt > DateTimeOffset.UtcNow
            ? entry.PngBytes
            : null;
    }

    private static byte[] CapturePhysicalRectAsPng(SnipPixelRect rect)
    {
        using var bmp = new DrawingBitmap(rect.WidthPx, rect.HeightPx, DrawingPixelFormat.Format32bppArgb);
        using DrawingGraphics graphics = DrawingGraphics.FromImage(bmp);
        graphics.CopyFromScreen(
            rect.LeftPx,
            rect.TopPx,
            0,
            0,
            new DrawingSize(rect.WidthPx, rect.HeightPx),
            System.Drawing.CopyPixelOperation.SourceCopy);

        using var ms = new MemoryStream();
        bmp.Save(ms, DrawingImageFormat.Png);
        return ms.ToArray();
    }

    private void PruneExpiredSnips()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        foreach (KeyValuePair<string, StoredSnip> item in _snips)
        {
            if (item.Value.ExpiresAt <= now)
            {
                _ = _snips.TryRemove(item.Key, out _);
            }
        }

        while (_snips.Count > MaxStoredSnips)
        {
            string? oldest = _snips.OrderBy(static p => p.Value.ExpiresAt).FirstOrDefault().Key;
            if (oldest is null || !_snips.TryRemove(oldest, out _))
            {
                break;
            }
        }
    }
}
