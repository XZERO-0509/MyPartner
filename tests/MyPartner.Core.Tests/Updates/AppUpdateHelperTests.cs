using MyPartner.Core.Updates;
using Xunit;

namespace MyPartner.Core.Tests.Updates;

public sealed class AppUpdateHelperTests
{
    [Theory]
    [InlineData("2.6.0", "2.6.1", true)]
    [InlineData("v2.5.6.0", "2.6.0", true)]
    [InlineData("2.6.0", "2.6.0.0", false)]
    [InlineData("2.6.1", "2.6.0", false)]
    [InlineData("2.6.0-beta.1", "2.6.1", true)]
    [InlineData("invalid", "2.6.0", false)]
    public void IsNewerVersion_ComparesNormalizedSemanticVersions(string current, string candidate, bool expected)
    {
        Assert.Equal(expected, AppUpdateHelper.IsNewerVersion(current, candidate));
    }

    [Theory]
    [InlineData("https://github.com/XZERO-0509/MyPartner/releases/download/v2.6.0/MyPartner-Setup-x64.exe", true)]
    [InlineData("https://objects.githubusercontent.com/github-production-release-asset/1234", true)]
    [InlineData("https://release-assets.githubusercontent.com/file.exe", true)]
    [InlineData("http://github.com/XZERO-0509/MyPartner/releases/download/v2.6.0/MyPartner-Setup-x64.exe", false)]
    [InlineData("https://evil.example.com/MyPartner-Setup-x64.exe", false)]
    [InlineData("https://user:pass@github.com/XZERO-0509/MyPartner/releases/download/v2.6.0/setup.exe", false)]
    [InlineData("", false)]
    public void IsTrustedDownloadUrl_AllowsOnlyTrustedHttpsGitHubHosts(string url, bool expected)
    {
        Assert.Equal(expected, AppUpdateHelper.IsTrustedDownloadUrl(url));
    }

    [Fact]
    public void ParseGitHubReleaseJson_SelectsInstallerExeAndChecksumsAndIgnoresDrafts()
    {
        const string json = """
        {
          "tag_name": "v2.7.0",
          "name": "MyPartner 2.7.0",
          "body": "### Highlights\n- Added smooth update engine\n- Fixed caption accuracy",
          "html_url": "https://github.com/XZERO-0509/MyPartner/releases/tag/v2.7.0",
          "draft": false,
          "prerelease": false,
          "assets": [
            {
              "name": "MyPartner-Portable-x64.zip",
              "size": 90000000,
              "browser_download_url": "https://github.com/XZERO-0509/MyPartner/releases/download/v2.7.0/MyPartner-Portable-x64.zip"
            },
            {
              "name": "MyPartner-Setup-x64.exe",
              "size": 85000000,
              "browser_download_url": "https://github.com/XZERO-0509/MyPartner/releases/download/v2.7.0/MyPartner-Setup-x64.exe"
            },
            {
              "name": "SHA256SUMS.txt",
              "size": 256,
              "browser_download_url": "https://github.com/XZERO-0509/MyPartner/releases/download/v2.7.0/SHA256SUMS.txt"
            }
          ]
        }
        """;

        Assert.True(AppUpdateHelper.ParseGitHubReleaseJson(json, out GitHubReleaseInfo? release));
        Assert.NotNull(release);
        Assert.Equal("2.7.0", release!.Version);
        Assert.Equal("MyPartner-Setup-x64.exe", release.InstallerFileName);
        Assert.Equal(85000000, release.InstallerSizeBytes);
        Assert.NotNull(release.ChecksumsUrl);
        Assert.Contains("Added smooth update engine", release.ReleaseNotes);

        const string draftJson = """{"tag_name":"v2.8.0","draft":true,"prerelease":false,"assets":[]}""";
        Assert.False(AppUpdateHelper.ParseGitHubReleaseJson(draftJson, out _));
    }

    [Fact]
    public void TryExtractSha256ForFile_ParsesStandardChecksumManifest()
    {
        const string hashA = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        const string hashB = "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";
        string manifest = $"{hashA}  MyPartner-Setup-x64.exe\n{hashB} *MyPartner-Portable-x64.zip\n";

        Assert.True(AppUpdateHelper.TryExtractSha256ForFile(manifest, "MyPartner-Setup-x64.exe", out string extractedA));
        Assert.Equal(hashA, extractedA);
        Assert.True(AppUpdateHelper.TryExtractSha256ForFile(manifest, "MyPartner-Portable-x64.zip", out string extractedB));
        Assert.Equal(hashB, extractedB);
        Assert.False(AppUpdateHelper.TryExtractSha256ForFile(manifest, "missing.exe", out _));
    }
}
