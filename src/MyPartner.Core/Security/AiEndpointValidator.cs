using System.Net;
using System.Net.Sockets;

namespace MyPartner.Core.Security;

/// <summary>
/// Result of validating an outbound AI endpoint URL against SSRF and scheme rules.
/// </summary>
public readonly record struct AiEndpointValidationResult(
    bool IsValid,
    Uri? NormalizedUri,
    bool IsLoopbackLocal,
    string? RejectionReason);

/// <summary>
/// Enforces SSRF defenses for OpenAI-compatible endpoints, hard loopback pinning for Ollama,
/// and redaction of bearer/API keys from logs and error text.
/// </summary>
public static class AiEndpointValidator
{
    public const int DefaultOllamaPort = 11434;

    /// <summary>
    /// Clamps <paramref name="port"/> to a safe unprivileged port range and pins Ollama strictly to <c>127.0.0.1</c>.
    /// </summary>
    public static Uri BuildPinnedOllamaBaseUri(int port)
    {
        int clamped = Math.Clamp(port, 1024, 65535);
        return new Uri($"http://127.0.0.1:{clamped}", UriKind.Absolute);
    }

    /// <summary>
    /// Validates an OpenAI-compatible base URL syntactically and against private/metadata IP literals.
    /// Remote endpoints require <c>https://</c>; <c>http://</c> is allowed strictly for local loopback servers (LM Studio).
    /// </summary>
    public static AiEndpointValidationResult ValidateOpenAiBaseUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return new AiEndpointValidationResult(false, null, false, "Base URL cannot be empty.");
        }

        string trimmed = rawUrl.Trim().TrimEnd('/');
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
        {
            return new AiEndpointValidationResult(false, null, false, "Base URL must be an absolute URL.");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            return new AiEndpointValidationResult(false, null, false, "Base URL cannot include embedded credentials.");
        }

        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            return new AiEndpointValidationResult(false, null, false, "Base URL cannot contain query strings or fragments.");
        }

        bool isHttp = string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
        bool isHttps = string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        if (!isHttp && !isHttps)
        {
            return new AiEndpointValidationResult(false, null, false, "Base URL scheme must be https:// (or http:// strictly for localhost).");
        }

        string host = uri.Host;
        if (string.IsNullOrWhiteSpace(host))
        {
            return new AiEndpointValidationResult(false, null, false, "Base URL must specify a host.");
        }

        bool explicitLocalhostName = string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase);
        if (IPAddress.TryParse(host, out IPAddress? literalIp))
        {
            bool isLoopbackIp = IsLoopbackAddress(literalIp);
            if (isLoopbackIp)
            {
                return new AiEndpointValidationResult(true, uri, IsLoopbackLocal: true, null);
            }

            if (IsDisallowedPrivateOrMetadataIp(literalIp))
            {
                return new AiEndpointValidationResult(
                    false,
                    null,
                    false,
                    "Base URL cannot target private, link-local, or cloud metadata IP ranges.");
            }
        }
        else if (explicitLocalhostName)
        {
            return new AiEndpointValidationResult(true, uri, IsLoopbackLocal: true, null);
        }

        if (isHttp)
        {
            return new AiEndpointValidationResult(
                false,
                null,
                false,
                "Plain http:// is permitted only for local loopback servers (127.0.0.1 / localhost). Use https:// for remote endpoints.");
        }

        return new AiEndpointValidationResult(true, uri, IsLoopbackLocal: false, null);
    }

    /// <summary>
    /// Performs full SSRF validation including DNS resolution checks for remote OpenAI-compatible hosts.
    /// </summary>
    public static async Task<AiEndpointValidationResult> ValidateOpenAiBaseUrlWithDnsAsync(
        string? rawUrl,
        CancellationToken cancellationToken = default)
    {
        AiEndpointValidationResult syntaxCheck = ValidateOpenAiBaseUrl(rawUrl);
        if (!syntaxCheck.IsValid || syntaxCheck.NormalizedUri is null || syntaxCheck.IsLoopbackLocal)
        {
            return syntaxCheck;
        }

        string host = syntaxCheck.NormalizedUri.Host;
        if (IPAddress.TryParse(host, out _))
        {
            return syntaxCheck;
        }

        try
        {
            IPAddress[] addresses = await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
            if (addresses.Length == 0)
            {
                return new AiEndpointValidationResult(false, null, false, "Endpoint hostname did not resolve to any IP address.");
            }

            foreach (IPAddress address in addresses)
            {
                if (IsDisallowedPrivateOrMetadataIp(address))
                {
                    return new AiEndpointValidationResult(
                        false,
                        null,
                        false,
                        $"Endpoint hostname resolves to a blocked internal/metadata IP address ({address}).");
                }
            }

            return syntaxCheck;
        }
        catch (SocketException ex)
        {
            return new AiEndpointValidationResult(false, null, false, $"DNS resolution failed: {ex.Message}");
        }
    }

    public static bool IsLoopbackAddress(IPAddress address)
    {
        IPAddress normalized = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return IPAddress.IsLoopback(normalized);
    }

    public static bool IsDisallowedPrivateOrMetadataIp(IPAddress address)
    {
        IPAddress ip = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        if (IPAddress.IsLoopback(ip))
        {
            return true;
        }

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            byte[] b = ip.GetAddressBytes();
            if (b[0] == 0) return true; // 0.0.0.0/8
            if (b[0] == 10) return true; // 10.0.0.0/8
            if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true; // 100.64.0.0/10 CGNAT
            if (b[0] == 127) return true; // 127.0.0.0/8
            if (b[0] == 169 && b[1] == 254) return true; // 169.254.0.0/16 Link-local / IMDS
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true; // 172.16.0.0/12
            if (b[0] == 192 && b[1] == 168) return true; // 192.168.0.0/16
            if (b[0] >= 224) return true; // Multicast / Reserved
            return false;
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || ip.IsIPv6UniqueLocal)
            {
                return true;
            }

            byte[] b = ip.GetAddressBytes();
            // fc00::/7 Unique Local Address or :: unspecified
            if ((b[0] & 0xFE) == 0xFC || ip.Equals(IPAddress.IPv6None) || ip.Equals(IPAddress.IPv6Any))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Redacts known secrets before surfacing diagnostic messages to UI or debug logs.
    /// </summary>
    public static string RedactSecrets(string? text, params string?[] secrets)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        string redacted = text;
        foreach (string? secret in secrets)
        {
            if (!string.IsNullOrWhiteSpace(secret) && secret.Trim().Length >= 4)
            {
                redacted = redacted.Replace(secret.Trim(), "[REDACTED]", StringComparison.Ordinal);
            }
        }

        return redacted;
    }
}
