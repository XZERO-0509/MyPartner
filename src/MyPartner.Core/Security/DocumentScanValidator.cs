using System.IO;

namespace MyPartner.Core.Security;

/// <summary>
/// Supported safe document types for offline schedule scanning.
/// </summary>
public enum DocumentScanKind
{
    Pdf = 1,
    Image = 2,
}

/// <summary>
/// Result of path, symlink, size, extension, and magic-byte validation for a schedule scan file.
/// </summary>
public sealed record DocumentScanValidationResult(
    bool IsValid,
    DocumentScanKind Kind,
    string CanonicalPath,
    long FileSizeBytes,
    string? RejectionReason);

/// <summary>
/// Enforces strict local-path, reparse-point, size, extension, and magic-byte validation
/// on untrusted PDF and photo files prior to isolated rasterization/OCR.
/// </summary>
public static class DocumentScanValidator
{
    public const int MaxImageBytes = 10 * 1024 * 1024;
    public const int MaxPdfBytes = 15 * 1024 * 1024;
    public const int MaxPdfPages = 5;

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".jpg",
        ".jpeg",
        ".webp",
        ".bmp",
    };

    private static DocumentScanValidationResult Reject(string reason) =>
        new(false, default, string.Empty, 0, reason);

    /// <summary>
    /// Validates a file on disk against local-path, symlink/reparse-point, extension, size,
    /// and magic-byte signature policies.
    /// </summary>
    public static DocumentScanValidationResult ValidateFile(string? rawPath)
    {
        (DocumentScanValidationResult result, _) = ValidateFileCore(rawPath, readAllBytes: false);
        return result;
    }

    /// <summary>
    /// Atomically validates and reads a PDF or image file from a single open <see cref="FileStream"/>
    /// to prevent TOCTOU swaps, parent-directory symlink/junction bypasses, and oversized reads.
    /// </summary>
    public static (DocumentScanValidationResult Validation, byte[]? Bytes) ValidateAndReadFile(string? rawPath)
    {
        return ValidateFileCore(rawPath, readAllBytes: true);
    }

    private static (DocumentScanValidationResult Validation, byte[]? Bytes) ValidateFileCore(
        string? rawPath,
        bool readAllBytes)
    {
        PathValidationResult pathCheck = FilePathValidator.ValidateLocalPath(rawPath);
        if (!pathCheck.IsValid)
        {
            return (Reject(pathCheck.RejectionReason ?? "Invalid file path."), null);
        }

        string canonical = pathCheck.CanonicalPath;
        if (FilePathValidator.IsNetworkDrive(canonical))
        {
            return (Reject("Network drives are not allowed."), null);
        }

        if (!File.Exists(canonical))
        {
            return (Reject("Selected file does not exist."), null);
        }

        try
        {
            if (FilePathValidator.ContainsReparsePointInPath(canonical))
            {
                return (Reject("Symlinks and reparse points are not allowed."), null);
            }

            string ext = Path.GetExtension(canonical);
            bool isPdfExt = string.Equals(ext, ".pdf", StringComparison.OrdinalIgnoreCase);
            bool isImgExt = ImageExtensions.Contains(ext);
            if (!isPdfExt && !isImgExt)
            {
                return (Reject($"Unsupported file extension '{ext}'. Only PDF, PNG, JPG, WEBP, and BMP are allowed."), null);
            }

            int maxBytes = isPdfExt ? MaxPdfBytes : MaxImageBytes;
            using FileStream fs = new(canonical, FileMode.Open, FileAccess.Read, FileShare.Read);

            if (FilePathValidator.ContainsReparsePointInPath(canonical))
            {
                return (Reject("Symlinks and reparse points are not allowed."), null);
            }

            long streamLength = fs.Length;
            if (streamLength <= 0)
            {
                return (Reject("Selected file is empty."), null);
            }

            if (streamLength > maxBytes)
            {
                return (Reject($"File size exceeds the {(maxBytes / (1024 * 1024))} MB safety limit."), null);
            }

            if (!readAllBytes)
            {
                byte[] header = new byte[Math.Min(16, (int)streamLength)];
                int read = fs.Read(header, 0, header.Length);
                ReadOnlySpan<byte> span = header.AsSpan(0, read);

                if (isPdfExt)
                {
                    return HasPdfSignature(span)
                        ? (new DocumentScanValidationResult(true, DocumentScanKind.Pdf, canonical, streamLength, null), null)
                        : (Reject("File header does not match a valid PDF signature (%PDF-)."), null);
                }

                return HasSupportedImageSignature(ext, span)
                    ? (new DocumentScanValidationResult(true, DocumentScanKind.Image, canonical, streamLength, null), null)
                    : (Reject("File header does not match the image format signature."), null);
            }

            using var ms = new MemoryStream((int)Math.Min(streamLength, maxBytes));
            byte[] buffer = new byte[16_384];
            long totalRead = 0;
            while (true)
            {
                int maxToRead = (int)Math.Min(buffer.Length, (maxBytes - totalRead) + 1);
                int read = fs.Read(buffer, 0, maxToRead);
                if (read == 0)
                {
                    break;
                }

                totalRead += read;
                if (totalRead > maxBytes)
                {
                    return (Reject($"File size exceeds the {(maxBytes / (1024 * 1024))} MB safety limit."), null);
                }

                ms.Write(buffer, 0, read);
            }

            if (totalRead <= 0)
            {
                return (Reject("Selected file is empty."), null);
            }

            byte[] allBytes = ms.ToArray();
            ReadOnlySpan<byte> fullHeader = allBytes.AsSpan(0, Math.Min(16, allBytes.Length));

            if (isPdfExt)
            {
                return HasPdfSignature(fullHeader)
                    ? (new DocumentScanValidationResult(true, DocumentScanKind.Pdf, canonical, allBytes.Length, null), allBytes)
                    : (Reject("File header does not match a valid PDF signature (%PDF-)."), null);
            }

            return HasSupportedImageSignature(ext, fullHeader)
                ? (new DocumentScanValidationResult(true, DocumentScanKind.Image, canonical, allBytes.Length, null), allBytes)
                : (Reject("File header does not match the image format signature."), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return (Reject($"Unable to read selected file: {ex.Message}"), null);
        }
    }

    /// <summary>
    /// Validates PDF or image magic bytes directly (useful for testing in-memory buffers).
    /// </summary>
    public static bool HasPdfSignature(ReadOnlySpan<byte> header)
    {
        // Allow optional UTF-8 BOM or leading whitespace only in rare malformed headers, within first 8 bytes.
        int start = 0;
        if (header.Length >= 3 && header[0] == 0xEF && header[1] == 0xBB && header[2] == 0xBF)
        {
            start = 3;
        }

        ReadOnlySpan<byte> slice = header[start..];
        return slice.Length >= 5 &&
               slice[0] == (byte)'%' &&
               slice[1] == (byte)'P' &&
               slice[2] == (byte)'D' &&
               slice[3] == (byte)'F' &&
               slice[4] == (byte)'-';
    }

    public static bool HasSupportedImageSignature(string extension, ReadOnlySpan<byte> header)
    {
        if (string.Equals(extension, ".png", StringComparison.OrdinalIgnoreCase))
        {
            return header.Length >= 8 &&
                   header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47 &&
                   header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A;
        }

        if (string.Equals(extension, ".jpg", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(extension, ".jpeg", StringComparison.OrdinalIgnoreCase))
        {
            return header.Length >= 3 &&
                   header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;
        }

        if (string.Equals(extension, ".bmp", StringComparison.OrdinalIgnoreCase))
        {
            return header.Length >= 2 &&
                   header[0] == (byte)'B' && header[1] == (byte)'M';
        }

        if (string.Equals(extension, ".webp", StringComparison.OrdinalIgnoreCase))
        {
            return header.Length >= 12 &&
                   header[0] == (byte)'R' && header[1] == (byte)'I' && header[2] == (byte)'F' && header[3] == (byte)'F' &&
                   header[8] == (byte)'W' && header[9] == (byte)'E' && header[10] == (byte)'B' && header[11] == (byte)'P';
        }

        return false;
    }
}
