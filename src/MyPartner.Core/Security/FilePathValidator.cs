using System.Collections.Frozen;
using System.IO;

namespace MyPartner.Core.Security;

/// <summary>
/// Action to take when a user activates a file item on the File Shelf.
/// </summary>
public enum FileOpenAction
{
    OpenDirect,
    RevealInExplorer,
    Missing,
}

/// <summary>
/// Result of validating and canonicalizing a local file path.
/// </summary>
public sealed record PathValidationResult(
    bool IsValid,
    string CanonicalPath,
    string? RejectionReason);

/// <summary>
/// Validates local Windows file paths and determines safe open actions against executable extensions.
/// </summary>
public static class FilePathValidator
{
    private static readonly FrozenSet<string> SafeOpenExtensions = FrozenSet.ToFrozenSet(
        [
            ".txt",
            ".md",
            ".markdown",
            ".rtf",
            ".csv",
            ".tsv",
            ".json",
            ".xml",
            ".yaml",
            ".yml",
            ".log",
            ".pdf",
            ".docx",
            ".xlsx",
            ".pptx",
            ".odt",
            ".ods",
            ".odp",
            ".epub",
            ".png",
            ".jpg",
            ".jpeg",
            ".gif",
            ".webp",
            ".bmp",
            ".ico",
            ".tif",
            ".tiff",
            ".avif",
            ".heic",
            ".mp3",
            ".wav",
            ".flac",
            ".aac",
            ".ogg",
            ".m4a",
            ".mp4",
            ".mkv",
            ".webm",
            ".mov",
            ".avi",
            ".zip",
            ".7z",
            ".tar",
            ".gz",
        ],
        StringComparer.OrdinalIgnoreCase);

    private static PathValidationResult Reject(string reason) => new(false, string.Empty, reason);

    /// <summary>
    /// Returns <see langword="true"/> if <paramref name="canonicalPath"/> resides on a mapped network drive.
    /// </summary>
    public static bool IsNetworkDrive(string? canonicalPath)
    {
        if (string.IsNullOrWhiteSpace(canonicalPath))
        {
            return false;
        }

        try
        {
            string? root = Path.GetPathRoot(canonicalPath);
            if (string.IsNullOrWhiteSpace(root))
            {
                return false;
            }

            return new DriveInfo(root).DriveType == DriveType.Network;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Walks <paramref name="canonicalPath"/> and its parent directories to detect any symlink or junction reparse points.
    /// </summary>
    public static bool ContainsReparsePointInPath(string? canonicalPath)
    {
        if (string.IsNullOrWhiteSpace(canonicalPath))
        {
            return false;
        }

        try
        {
            string? current = canonicalPath;
            string? root = Path.GetPathRoot(canonicalPath);

            while (!string.IsNullOrEmpty(current) && !string.Equals(current, root, StringComparison.OrdinalIgnoreCase))
            {
                if (File.Exists(current) || Directory.Exists(current))
                {
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    {
                        return true;
                    }
                }

                string? parent = Path.GetDirectoryName(current);
                if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                current = parent;
            }

            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// Validates that <paramref name="rawPath"/> is a rooted local drive path without UNC prefixes,
    /// URI schemes, alternate data streams, or <c>..</c> traversal segments.
    /// </summary>
    public static PathValidationResult ValidateLocalPath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return Reject("Path cannot be null or whitespace.");
        }

        if (rawPath.IndexOf('\0') >= 0)
        {
            return Reject("Path contains null bytes.");
        }

        if (rawPath.StartsWith(@"\\", StringComparison.Ordinal) ||
            rawPath.StartsWith("//", StringComparison.Ordinal))
        {
            return Reject("UNC and device paths are not allowed.");
        }

        if (rawPath.Contains("://", StringComparison.Ordinal))
        {
            return Reject("URI schemes are not allowed.");
        }

        int firstColon = rawPath.IndexOf(':');
        if (firstColon >= 0)
        {
            bool validDriveColon =
                firstColon == 1 &&
                char.IsAsciiLetter(rawPath[0]) &&
                rawPath.Length >= 3 &&
                (rawPath[2] == '\\' || rawPath[2] == '/');

            if (!validDriveColon || rawPath.IndexOf(':', firstColon + 1) >= 0)
            {
                return Reject("Invalid drive specifier, URI scheme, or alternate data stream.");
            }
        }

        if (!Path.IsPathFullyQualified(rawPath))
        {
            return Reject("Relative and drive-relative paths are not allowed.");
        }

        if (ContainsTraversalSegment(rawPath))
        {
            return Reject("Parent directory traversal ('..') is not allowed.");
        }

        string canonicalPath;
        try
        {
            canonicalPath = Path.GetFullPath(rawPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Reject($"Path canonicalization failed: {ex.Message}");
        }

        if (canonicalPath.StartsWith(@"\\", StringComparison.Ordinal) ||
            !Path.IsPathFullyQualified(canonicalPath))
        {
            return Reject("Canonical path is not a rooted local path.");
        }

        if (IsNetworkDrive(canonicalPath))
        {
            return Reject("Network drives are not allowed.");
        }

        return new PathValidationResult(true, canonicalPath, null);
    }

    /// <summary>
    /// Determines whether an existing file should be opened directly or revealed in Explorer instead.
    /// </summary>
    public static FileOpenAction DetermineOpenAction(string? canonicalPath)
    {
        if (string.IsNullOrWhiteSpace(canonicalPath) || !File.Exists(canonicalPath))
        {
            return FileOpenAction.Missing;
        }

        if (IsNetworkDrive(canonicalPath) || ContainsReparsePointInPath(canonicalPath))
        {
            return FileOpenAction.RevealInExplorer;
        }

        string extension = Path.GetExtension(canonicalPath);
        return SafeOpenExtensions.Contains(extension)
            ? FileOpenAction.OpenDirect
            : FileOpenAction.RevealInExplorer;
    }

    private static bool ContainsTraversalSegment(string path)
    {
        string[] segments = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string segment in segments)
        {
            if (segment == "..")
            {
                return true;
            }
        }

        return false;
    }
}
