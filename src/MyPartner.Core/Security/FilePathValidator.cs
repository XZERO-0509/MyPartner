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
    private static readonly FrozenSet<string> ExecutableBlocklist = FrozenSet.ToFrozenSet(
        [
            ".exe",
            ".bat",
            ".cmd",
            ".ps1",
            ".vbs",
            ".vbe",
            ".js",
            ".jse",
            ".wsf",
            ".wsh",
            ".lnk",
            ".scr",
            ".hta",
            ".msi",
            ".com",
            ".pif",
            ".reg",
        ],
        StringComparer.OrdinalIgnoreCase);

    private static PathValidationResult Reject(string reason) => new(false, string.Empty, reason);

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

        string extension = Path.GetExtension(canonicalPath);
        return ExecutableBlocklist.Contains(extension)
            ? FileOpenAction.RevealInExplorer
            : FileOpenAction.OpenDirect;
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
