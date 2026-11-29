using System.IO;
using System.Runtime.InteropServices;

namespace MyPartner.Core.Storage;

/// <summary>
/// Resolves and initializes local application storage paths for MyPartner.
/// </summary>
public sealed record AppStoragePaths(
    string BaseDir,
    string DbPath,
    string ClipboardImagesDir,
    string WebView2DataDir)
{
    /// <summary>
    /// Resolves the storage root from <paramref name="localFolderOverride"/>, packaged LocalFolder,
    /// or %LOCALAPPDATA%\MyPartner during unpackaged execution, and creates required subdirectories.
    /// </summary>
    public static AppStoragePaths Resolve(string? localFolderOverride = null)
    {
        string baseDir = ResolveBaseDirectory(localFolderOverride);
        string dbPath = Path.Combine(baseDir, "mypartner.db");
        string clipboardImagesDir = Path.Combine(baseDir, "clipboard_images");
        string webView2DataDir = Path.Combine(baseDir, "WebView2Data");

        Directory.CreateDirectory(baseDir);
        Directory.CreateDirectory(clipboardImagesDir);
        Directory.CreateDirectory(webView2DataDir);

        return new AppStoragePaths(baseDir, dbPath, clipboardImagesDir, webView2DataDir);
    }

    private static string ResolveBaseDirectory(string? localFolderOverride)
    {
        if (!string.IsNullOrWhiteSpace(localFolderOverride))
        {
            return Path.GetFullPath(localFolderOverride);
        }

        try
        {
            string packagedLocalFolder = Windows.Storage.ApplicationData.Current.LocalFolder.Path;
            if (!string.IsNullOrWhiteSpace(packagedLocalFolder))
            {
                return Path.GetFullPath(packagedLocalFolder);
            }
        }
        catch (InvalidOperationException)
        {
            // Unpackaged execution (such as unit tests) has no package identity.
        }
        catch (COMException)
        {
            // Missing package identity can surface as COMException depending on host activation.
        }

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "MyPartner");
    }
}
