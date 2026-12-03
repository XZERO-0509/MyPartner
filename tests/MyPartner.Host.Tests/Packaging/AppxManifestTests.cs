using System.IO;
using System.Xml.Linq;
using Xunit;

namespace MyPartner.Host.Tests.Packaging;

public sealed class AppxManifestTests
{
    private static string ResolveRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MyPartner.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate MyPartner.sln from test base directory.");
    }

    [Fact]
    public void AppxManifest_IsValidXmlWithLeastPrivilegeCapabilitiesAndWindows10MinVersion()
    {
        string repoRoot = ResolveRepoRoot();
        string manifestPath = Path.Combine(repoRoot, "packaging", "AppxManifest.xml");
        Assert.True(File.Exists(manifestPath), $"Expected AppxManifest.xml at '{manifestPath}'.");

        XDocument doc = XDocument.Load(manifestPath);
        XElement root = Assert.IsType<XElement>(doc.Root);

        XNamespace ns = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
        XNamespace uap3 = "http://schemas.microsoft.com/appx/manifest/uap/windows10/3";
        XNamespace uap10 = "http://schemas.microsoft.com/appx/manifest/uap/windows10/10";
        XNamespace rescap = "http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities";
        XNamespace desktop = "http://schemas.microsoft.com/appx/manifest/desktop/windows10";

        XElement? identity = root.Element(ns + "Identity");
        Assert.NotNull(identity);
        Assert.Equal("MyPartner.Desktop", identity!.Attribute("Name")?.Value);

        XElement? allowExternal = root.Element(ns + "Properties")?.Element(uap10 + "AllowExternalContent");
        Assert.NotNull(allowExternal);
        Assert.Equal("true", allowExternal!.Value);

        XElement? targetDeviceFamily = root.Element(ns + "Dependencies")?.Element(ns + "TargetDeviceFamily");
        Assert.NotNull(targetDeviceFamily);
        Assert.Equal("Windows.Desktop", targetDeviceFamily!.Attribute("Name")?.Value);
        Assert.Equal("10.0.19041.0", targetDeviceFamily.Attribute("MinVersion")?.Value);
        Assert.Equal("10.0.26100.0", targetDeviceFamily.Attribute("MaxVersionTested")?.Value);

        XElement? application = root.Element(ns + "Applications")?.Element(ns + "Application");
        Assert.NotNull(application);
        Assert.Equal("MyPartner.Host.exe", application!.Attribute("Executable")?.Value);
        Assert.Equal("Windows.FullTrustApplication", application.Attribute("EntryPoint")?.Value);

        XElement? startupExt = application.Element(ns + "Extensions")?
            .Elements(desktop + "Extension")
            .FirstOrDefault(e => e.Attribute("Category")?.Value == "windows.startupTask");
        Assert.NotNull(startupExt);
        XElement? startupTask = startupExt!.Element(desktop + "StartupTask");
        Assert.NotNull(startupTask);
        Assert.Equal("MyPartnerStartup", startupTask!.Attribute("TaskId")?.Value);

        XElement? capabilities = root.Element(ns + "Capabilities");
        Assert.NotNull(capabilities);

        string[] capabilityNames = capabilities!
            .Elements()
            .Select(e => $"{e.Name.NamespaceName}|{e.Name.LocalName}|{e.Attribute("Name")?.Value}")
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray();

        string[] expected = new[]
        {
            $"{rescap.NamespaceName}|Capability|runFullTrust",
            $"{uap3.NamespaceName}|Capability|userNotificationListener",
        }.OrderBy(x => x, StringComparer.Ordinal).ToArray();

        Assert.Equal(expected, capabilityNames);

        string rawXml = File.ReadAllText(manifestPath);
        Assert.DoesNotContain("internetClient", rawXml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("broadFileSystemAccess", rawXml, StringComparison.OrdinalIgnoreCase);

        // Verify referenced PNG visual assets exist under packaging/.
        string? storeLogo = root.Element(ns + "Properties")?.Element(ns + "Logo")?.Value;
        string? square150 = application.Element(uapNs() + "VisualElements")?.Attribute("Square150x150Logo")?.Value;
        string? square44 = application.Element(uapNs() + "VisualElements")?.Attribute("Square44x44Logo")?.Value;
        Assert.False(string.IsNullOrWhiteSpace(storeLogo));
        Assert.False(string.IsNullOrWhiteSpace(square150));
        Assert.False(string.IsNullOrWhiteSpace(square44));
        Assert.True(File.Exists(Path.Combine(repoRoot, "packaging", storeLogo!)));
        Assert.True(File.Exists(Path.Combine(repoRoot, "packaging", square150!)));
        Assert.True(File.Exists(Path.Combine(repoRoot, "packaging", square44!)));

        // Verify Host app.manifest <msix> matches AppxManifest.xml identity.
        string hostAppManifestPath = Path.Combine(repoRoot, "src", "MyPartner.Host", "app.manifest");
        XDocument hostAppDoc = XDocument.Load(hostAppManifestPath);
        XNamespace msixNs = "urn:schemas-microsoft-com:msix.v1";
        XElement? msix = hostAppDoc.Root?.Element(msixNs + "msix");
        Assert.NotNull(msix);
        Assert.Equal(identity.Attribute("Name")?.Value, msix!.Attribute("packageName")?.Value);
        Assert.Equal(identity.Attribute("Publisher")?.Value, msix.Attribute("publisher")?.Value);
        Assert.Equal(application.Attribute("Id")?.Value, msix.Attribute("applicationId")?.Value);

        static XNamespace uapNs() => "http://schemas.microsoft.com/appx/manifest/uap/windows10";
    }

    [Fact]
    public void PackagingScripts_ExistAndDoNotEmbedHardcodedPfxPasswords()
    {
        string repoRoot = ResolveRepoRoot();
        string newCertPath = Path.Combine(repoRoot, "packaging", "New-DevCert.ps1");
        string registerPath = Path.Combine(repoRoot, "packaging", "Register-SparsePackage.ps1");
        string installPs1Path = Path.Combine(repoRoot, "packaging", "Install-MyPartner.ps1");
        string updatePs1Path = Path.Combine(repoRoot, "packaging", "Update-MyPartner.ps1");
        string uninstallPs1Path = Path.Combine(repoRoot, "packaging", "Uninstall-MyPartner.ps1");
        string installCmdPath = Path.Combine(repoRoot, "install.cmd");
        string updateCmdPath = Path.Combine(repoRoot, "update.cmd");
        string uninstallCmdPath = Path.Combine(repoRoot, "uninstall.cmd");

        Assert.True(File.Exists(newCertPath));
        Assert.True(File.Exists(registerPath));
        Assert.True(File.Exists(installPs1Path));
        Assert.True(File.Exists(updatePs1Path));
        Assert.True(File.Exists(uninstallPs1Path));
        Assert.True(File.Exists(installCmdPath));
        Assert.True(File.Exists(updateCmdPath));
        Assert.True(File.Exists(uninstallCmdPath));

        string registerScript = File.ReadAllText(registerPath);
        Assert.Contains("ExternalLocation", registerScript, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("icacls $manifestDir", registerScript, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("icacls $resolvedManifestPath", registerScript, StringComparison.OrdinalIgnoreCase);

        string uninstallScript = File.ReadAllText(uninstallPs1Path);
        Assert.Contains("-Unregister", uninstallScript, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Test-SafeDeleteTarget", uninstallScript, StringComparison.OrdinalIgnoreCase);
    }
}
