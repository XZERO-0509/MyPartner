using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MyPartner.Core.Security;

/// <summary>
/// Sanitizes untrusted image payloads by rejecting SVG/XML/oversized inputs,
/// downscaling oversized dimensions, and re-encoding raster frames to clean PNG bytes.
/// </summary>
public static class ImageSanitizer
{
    private const int DefaultMaxDimension = 512;
    private const int DefaultMaxInputBytes = 5_242_880;
    private const int MaxDecodeDimension = 8_192;
    private const long MaxDecodePixels = 25_000_000;

    /// <summary>
    /// Decodes a raster image payload and re-encodes it as clean PNG bytes within the specified bounds.
    /// Returns <see langword="null"/> if the payload is empty, exceeds <paramref name="maxInputBytes"/>,
    /// resembles SVG/XML markup, or cannot be decoded as a valid raster image.
    /// </summary>
    public static byte[]? SanitizeToPng(
        byte[]? rawBytes,
        int maxWidth = DefaultMaxDimension,
        int maxHeight = DefaultMaxDimension,
        int maxInputBytes = DefaultMaxInputBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxHeight);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxInputBytes);

        if (rawBytes is null || rawBytes.Length == 0 || rawBytes.Length > maxInputBytes)
        {
            return null;
        }

        if (HasMarkupOrSvgPrefix(rawBytes))
        {
            return null;
        }

        try
        {
            using var inputStream = new MemoryStream(rawBytes, writable: false);
            BitmapDecoder decoder = BitmapDecoder.Create(
                inputStream,
                BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.None);

            if (decoder.Frames.Count == 0)
            {
                return null;
            }

            BitmapFrame frame = decoder.Frames[0];
            if (frame.PixelWidth <= 0 ||
                frame.PixelHeight <= 0 ||
                frame.PixelWidth > MaxDecodeDimension ||
                frame.PixelHeight > MaxDecodeDimension ||
                (long)frame.PixelWidth * frame.PixelHeight > MaxDecodePixels)
            {
                return null;
            }

            BitmapSource source = ScaleIfNeeded(frame, maxWidth, maxHeight);
            BitmapFrame cleanFrame = BitmapFrame.Create(source, null, null, null);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(cleanFrame);

            using var outputStream = new MemoryStream();
            encoder.Save(outputStream);
            return outputStream.ToArray();
        }
        catch (Exception ex) when (ex is NotSupportedException
                                      or FileFormatException
                                      or InvalidOperationException
                                      or IOException
                                      or COMException
                                      or NullReferenceException
                                      or ArgumentException
                                      or OutOfMemoryException)
        {
            return null;
        }
    }

    private static BitmapSource ScaleIfNeeded(BitmapFrame frame, int maxWidth, int maxHeight)
    {
        if (frame.PixelWidth <= maxWidth && frame.PixelHeight <= maxHeight)
        {
            return frame;
        }

        double scaleX = (double)maxWidth / frame.PixelWidth;
        double scaleY = (double)maxHeight / frame.PixelHeight;
        double scale = Math.Min(scaleX, scaleY);

        return new TransformedBitmap(frame, new ScaleTransform(scale, scale));
    }

    private static bool HasMarkupOrSvgPrefix(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            bytes = bytes[3..];
        }

        int index = 0;
        while (index < bytes.Length && bytes[index] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
        {
            index++;
        }

        if (index >= bytes.Length)
        {
            return true;
        }

        ReadOnlySpan<byte> trimmed = bytes[index..];
        if (trimmed[0] == (byte)'<')
        {
            return true;
        }

        return trimmed.Length >= 3 &&
               (trimmed[0] | 0x20) == (byte)'s' &&
               (trimmed[1] | 0x20) == (byte)'v' &&
               (trimmed[2] | 0x20) == (byte)'g';
    }
}
