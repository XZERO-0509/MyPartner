using System.Text.Json;
using System.Text.RegularExpressions;

namespace MyPartner.Core.Updates;

/// <summary>
/// Live snapshot of application auto-update state pushed from Host to Island and Settings UIs.
/// </summary>
public sealed record AppUpdateStateSnapshot(
    string CurrentVersion,
    string Status,
    string? LatestVersion = null,
    string? ReleaseName = null,
    string? ReleaseNotes = null,
    string? DownloadUrl = null,
    string? ReleasePageUrl = null,
    long? AssetSizeBytes = null,
    double? DownloadProgress = null,
    string? ErrorMessage = null,
    string UpdateMode = "ask",
    string? DeferredVersion = null,
    long? DeferredUntilUtcMs = null,
    long? LastCheckedUtcMs = null);

/// <summary>
/// Parsed metadata for the latest published GitHub Release.
/// </summary>
public sealed record GitHubReleaseInfo(
    string TagName,
    string Version,
    string ReleaseName,
    string ReleaseNotes,
    string? InstallerDownloadUrl,
    string? InstallerFileName,
    long? InstallerSizeBytes,
    string? ChecksumsUrl,
    string ReleasePageUrl);

/// <summary>
/// Pure helper logic for semantic version comparison, GitHub release parsing,
/// checksum extraction, and trusted HTTPS download URL validation.
/// </summary>
public static partial class AppUpdateHelper
{
    private static readonly HashSet<string> TrustedDownloadHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "github-releases.githubusercontent.com",
    };

    private static readonly Regex Sha256LinePattern = new(
        @"^([a-fA-F0-9]{64})\s+\*?(.+?)\s*$",
        RegexOptions.Compiled);

    public static bool TryParseVersion(string? raw, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string cleaned = raw.Trim();
        if (cleaned.StartsWith('v') || cleaned.StartsWith('V'))
        {
            cleaned = cleaned[1..];
        }

        int metaIdx = cleaned.IndexOfAny(['-', '+']);
        if (metaIdx > 0)
        {
            cleaned = cleaned[..metaIdx];
        }

        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return false;
        }

        string[] parts = cleaned.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 2 or > 4)
        {
            return false;
        }

        int[] nums = [0, 0, 0, 0];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out int n) || n < 0)
            {
                return false;
            }

            nums[i] = n;
        }

        version = new Version(nums[0], nums[1], nums[2], nums[3]);
        return true;
    }

    public static bool IsNewerVersion(string? current, string? candidate) =>
        TryParseVersion(current, out Version cur) &&
        TryParseVersion(candidate, out Version next) &&
        next > cur;

    public static string NormalizeVersionLabel(string? raw) =>
        TryParseVersion(raw, out Version v)
            ? (v.Revision > 0 ? $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}" : $"{v.Major}.{v.Minor}.{v.Build}")
            : (raw?.Trim().TrimStart('v', 'V') ?? "0.0.0");

    public static bool IsTrustedDownloadUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo) || string.IsNullOrEmpty(uri.Host))
        {
            return false;
        }

        return TrustedDownloadHosts.Contains(uri.Host);
    }

    public static bool ParseGitHubReleaseJson(string? json, out GitHubReleaseInfo? release)
    {
        release = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (root.TryGetProperty("draft", out JsonElement draftEl) && draftEl.ValueKind == JsonValueKind.True)
            {
                return false;
            }

            if (root.TryGetProperty("prerelease", out JsonElement preEl) && preEl.ValueKind == JsonValueKind.True)
            {
                return false;
            }

            string tagName = root.TryGetProperty("tag_name", out JsonElement tagEl) && tagEl.ValueKind == JsonValueKind.String
                ? tagEl.GetString() ?? string.Empty
                : string.Empty;
            if (!TryParseVersion(tagName, out _))
            {
                return false;
            }

            string releaseName = root.TryGetProperty("name", out JsonElement nameEl) && nameEl.ValueKind == JsonValueKind.String
                ? (string.IsNullOrWhiteSpace(nameEl.GetString()) ? tagName : nameEl.GetString()!.Trim())
                : tagName;
            string body = root.TryGetProperty("body", out JsonElement bodyEl) && bodyEl.ValueKind == JsonValueKind.String
                ? bodyEl.GetString() ?? string.Empty
                : string.Empty;
            string htmlUrl = root.TryGetProperty("html_url", out JsonElement htmlEl) && htmlEl.ValueKind == JsonValueKind.String
                ? htmlEl.GetString() ?? string.Empty
                : string.Empty;

            string? installerUrl = null;
            string? installerName = null;
            long? installerSize = null;
            string? fallbackExeUrl = null;
            string? fallbackExeName = null;
            long? fallbackExeSize = null;
            string? checksumsUrl = null;

            if (root.TryGetProperty("assets", out JsonElement assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement asset in assetsEl.EnumerateArray())
                {
                    if (asset.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    string name = asset.TryGetProperty("name", out JsonElement aName) && aName.ValueKind == JsonValueKind.String
                        ? aName.GetString() ?? string.Empty
                        : string.Empty;
                    string url = asset.TryGetProperty("browser_download_url", out JsonElement aUrl) && aUrl.ValueKind == JsonValueKind.String
                        ? aUrl.GetString() ?? string.Empty
                        : string.Empty;
                    long? size = asset.TryGetProperty("size", out JsonElement aSize) && aSize.TryGetInt64(out long parsedSize)
                        ? parsedSize
                        : null;

                    if (string.IsNullOrWhiteSpace(name) || !IsTrustedDownloadUrl(url))
                    {
                        continue;
                    }

                    if (string.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        checksumsUrl = url;
                    }
                    else if (string.Equals(name, "MyPartner-Setup-x64.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        installerUrl = url;
                        installerName = name;
                        installerSize = size;
                    }
                    else if (fallbackExeUrl is null && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        if (name.Contains("Setup", StringComparison.OrdinalIgnoreCase) || fallbackExeName is null)
                        {
                            fallbackExeUrl = url;
                            fallbackExeName = name;
                            fallbackExeSize = size;
                        }
                    }
                }
            }

            release = new GitHubReleaseInfo(
                TagName: tagName,
                Version: NormalizeVersionLabel(tagName),
                ReleaseName: releaseName,
                ReleaseNotes: TrimReleaseNotes(body),
                InstallerDownloadUrl: installerUrl ?? fallbackExeUrl,
                InstallerFileName: installerName ?? fallbackExeName,
                InstallerSizeBytes: installerSize ?? fallbackExeSize,
                ChecksumsUrl: checksumsUrl,
                ReleasePageUrl: htmlUrl);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static bool TryExtractSha256ForFile(string? checksumsText, string? fileName, out string sha256Hex)
    {
        sha256Hex = string.Empty;
        if (string.IsNullOrWhiteSpace(checksumsText) || string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        string targetName = fileName.Trim();
        string[] lines = checksumsText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < lines.Length; i++)
        {
            Match match = Sha256LinePattern.Match(lines[i].Trim());
            if (!match.Success)
            {
                continue;
            }

            string candidateHash = match.Groups[1].Value;
            string candidateFile = match.Groups[2].Value.Trim();
            if (string.Equals(candidateFile, targetName, StringComparison.OrdinalIgnoreCase) ||
                candidateFile.EndsWith($"/{targetName}", StringComparison.OrdinalIgnoreCase) ||
                candidateFile.EndsWith($"\\{targetName}", StringComparison.OrdinalIgnoreCase))
            {
                sha256Hex = candidateHash.ToLowerInvariant();
                return true;
            }
        }

        return false;
    }

    public static string TrimReleaseNotes(string? body, int maxChars = 400)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return string.Empty;
        }

        string[] lines = body.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        List<string> kept = [];
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            line = line.TrimStart('#', '>', ' ', '\t').Trim();
            if (line.Length > 0)
            {
                kept.Add(line);
            }
        }

        string joined = string.Join(" · ", kept);
        return joined.Length <= maxChars ? joined : $"{joined[..(maxChars - 1)].TrimEnd()}…";
    }
}
