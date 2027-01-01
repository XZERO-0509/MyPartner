using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace MyPartner.Core.Security;

/// <summary>
/// Pure, unit-testable security primitives for ephemeral local Wi-Fi (LAN) file sharing.
/// </summary>
public static class LanDropSecurity
{
    public const int MaxRequestLineLength = 512;
    public const int MaxRequestPathLength = 256;
    private const int TokenByteLength = 32;

    /// <summary>
    /// Generates a 256-bit cryptographically random URL-safe base64url share token (43 chars).
    /// </summary>
    public static string GenerateShareToken()
    {
        Span<byte> buffer = stackalloc byte[TokenByteLength];
        RandomNumberGenerator.Fill(buffer);
        return Convert.ToBase64String(buffer)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    /// <summary>
    /// Returns <see langword="true"/> only for RFC1918 private LAN IPv4 addresses
    /// (<c>10.0.0.0/8</c>, <c>172.16.0.0/12</c>, <c>192.168.0.0/16</c>) or loopback (<c>127.0.0.0/8</c>).
    /// IPv4-mapped IPv6 addresses are unwrapped via <see cref="IPAddress.MapToIPv4"/>.
    /// Rejects unspecified (<c>0.0.0.0</c>), link-local (<c>169.254.x.x</c>), multicast, and public IPs.
    /// </summary>
    public static bool IsPrivateLanIpv4(IPAddress? address)
    {
        if (address is null)
        {
            return false;
        }

        if (address.Equals(IPAddress.IPv6Loopback))
        {
            return true;
        }

        IPAddress effective = address.IsIPv4MappedToIPv6
            ? address.MapToIPv4()
            : address;

        if (effective.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        Span<byte> b = stackalloc byte[4];
        if (!effective.TryWriteBytes(b, out int written) || written != 4)
        {
            return false;
        }

        // Loopback 127.0.0.0/8
        if (b[0] == 127)
        {
            return true;
        }

        // RFC1918 10.0.0.0/8
        if (b[0] == 10)
        {
            return true;
        }

        // RFC1918 172.16.0.0/12
        if (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
        {
            return true;
        }

        // RFC1918 192.168.0.0/16
        if (b[0] == 192 && b[1] == 168)
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Validates that <paramref name="requestPath"/> matches <c>/d/{expectedToken}</c> (ignoring an optional
    /// query string) using constant-time byte comparison to prevent timing side channels.
    /// </summary>
    public static bool ValidateConstantTimePathToken(string? expectedToken, string? requestPath)
    {
        if (string.IsNullOrEmpty(expectedToken) || string.IsNullOrEmpty(requestPath))
        {
            return false;
        }

        string pathOnly = requestPath;
        int queryIdx = pathOnly.IndexOf('?');
        if (queryIdx >= 0)
        {
            pathOnly = pathOnly[..queryIdx];
        }

        const string prefix = "/d/";
        if (!pathOnly.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        string providedToken = pathOnly[prefix.Length..];
        if (providedToken.Length == 0 || providedToken.Contains('/'))
        {
            return false;
        }

        byte[] expectedBytes = Encoding.UTF8.GetBytes(expectedToken);
        byte[] providedBytes = Encoding.UTF8.GetBytes(providedToken);
        return expectedBytes.Length == providedBytes.Length &&
               CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
    }

    /// <summary>
    /// Sanitizes an arbitrary filename for safe inclusion in an HTTP <c>Content-Disposition: attachment</c>
    /// header, returning both an ASCII fallback and an RFC-5987 UTF-8 percent-encoded filename.
    /// </summary>
    public static (string AsciiFallback, string Rfc5987Encoded) SanitizeDownloadFileName(string? rawName)
    {
        string baseName = string.Empty;
        if (!string.IsNullOrWhiteSpace(rawName))
        {
            // Normalize both Windows and POSIX separators before extracting the leaf name.
            string normalized = rawName.Replace('\\', '/');
            int lastSlash = normalized.LastIndexOf('/');
            baseName = lastSlash >= 0 ? normalized[(lastSlash + 1)..] : normalized;
        }

        StringBuilder cleaned = new(baseName.Length);
        foreach (char c in baseName)
        {
            if (char.IsControl(c) || c is '"' or '\'' or '\\' or '/' or ';' or ':')
            {
                continue;
            }

            cleaned.Append(c);
        }

        string safeUtf8 = cleaned.ToString().Trim(' ', '.');
        if (string.IsNullOrEmpty(safeUtf8))
        {
            safeUtf8 = "download.bin";
        }

        if (safeUtf8.Length > 180)
        {
            string ext = Path.GetExtension(safeUtf8);
            if (ext.Length > 16)
            {
                ext = ext[..16];
            }

            safeUtf8 = safeUtf8[..Math.Max(1, 180 - ext.Length)] + ext;
        }

        StringBuilder ascii = new(safeUtf8.Length);
        foreach (char c in safeUtf8)
        {
            if (c is >= ' ' and <= '~' && c is not ('"' or '\\' or ';'))
            {
                ascii.Append(c);
            }
            else
            {
                ascii.Append('_');
            }
        }

        string asciiFallback = ascii.ToString().Trim(' ', '.');
        if (string.IsNullOrEmpty(asciiFallback))
        {
            asciiFallback = "download.bin";
        }

        return (asciiFallback, EncodeRfc5987(safeUtf8));
    }

    /// <summary>
    /// Strictly parses an HTTP/1.x request line (<c>METHOD PATH HTTP/1.0|1.1</c>).
    /// Rejects oversized paths, directory traversal (<c>..</c>), backslashes, and control characters.
    /// </summary>
    public static bool TryParseHttpRequestLine(string? line, out string method, out string path)
    {
        method = string.Empty;
        path = string.Empty;

        if (string.IsNullOrEmpty(line) || line.Length > MaxRequestLineLength)
        {
            return false;
        }

        foreach (char c in line)
        {
            if (char.IsControl(c))
            {
                return false;
            }
        }

        string[] parts = line.Split(' ');
        if (parts.Length != 3)
        {
            return false;
        }

        string candidateMethod = parts[0];
        string candidatePath = parts[1];
        string candidateVersion = parts[2];

        if (candidateVersion is not ("HTTP/1.0" or "HTTP/1.1"))
        {
            return false;
        }

        if (candidateMethod.Length == 0 || candidateMethod.Length > 16)
        {
            return false;
        }

        foreach (char c in candidateMethod)
        {
            if (c is < 'A' or > 'Z')
            {
                return false;
            }
        }

        if (candidatePath.Length == 0 ||
            candidatePath.Length > MaxRequestPathLength ||
            candidatePath[0] != '/' ||
            candidatePath.Contains('\\') ||
            candidatePath.Contains("..", StringComparison.Ordinal) ||
            candidatePath.Contains("%2e%2e", StringComparison.OrdinalIgnoreCase) ||
            candidatePath.Contains("%2f", StringComparison.OrdinalIgnoreCase) ||
            candidatePath.Contains("%5c", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        method = candidateMethod;
        path = candidatePath;
        return true;
    }

    private static string EncodeRfc5987(string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        StringBuilder sb = new(bytes.Length * 2);
        foreach (byte b in bytes)
        {
            bool isAttrChar =
                b is (>= (byte)'A' and <= (byte)'Z')
                    or (>= (byte)'a' and <= (byte)'z')
                    or (>= (byte)'0' and <= (byte)'9')
                    or (byte)'!' or (byte)'#' or (byte)'$' or (byte)'&'
                    or (byte)'+' or (byte)'-' or (byte)'.' or (byte)'^'
                    or (byte)'_' or (byte)'`' or (byte)'|' or (byte)'~';

            if (isAttrChar)
            {
                sb.Append((char)b);
            }
            else
            {
                sb.Append('%');
                sb.Append(b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        return sb.ToString();
    }
}
