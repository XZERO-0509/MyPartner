using System.Buffers.Binary;
using System.Text;
using MyPartner.Core.Security;
using Xunit;

namespace MyPartner.Core.Tests.Security;

public sealed class SecurityGuardsTests : IDisposable
{
    private readonly List<string> _tempFiles = [];

    public void Dispose()
    {
        foreach (string file in _tempFiles)
        {
            if (File.Exists(file))
            {
                try
                {
                    File.Delete(file);
                }
                catch (IOException)
                {
                    // Best-effort cleanup of temp test files.
                }
            }
        }
    }

    private string CreateTempFile(string fileName)
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-{fileName}");
        File.WriteAllText(path, "dummy");
        _tempFiles.Add(path);
        return path;
    }

    [Theory]
    [InlineData("https://app.mypartner.local/island.html", "https://app.mypartner.local", true)]
    [InlineData("https://app.mypartner.local:443/settings.html", "https://app.mypartner.local", true)]
    [InlineData("http://localhost:5173/settings.html", "http://localhost:5173", true)]
    [InlineData("https://evil.com/index.html", "https://app.mypartner.local", false)]
    [InlineData("http://localhost:5173/settings.html", "https://app.mypartner.local", false)]
    [InlineData("https://app.mypartner.local:8443/island.html", "https://app.mypartner.local", false)]
    [InlineData("https://evil.com@app.mypartner.local/island.html", "https://app.mypartner.local", false)]
    [InlineData("not-a-uri", "https://app.mypartner.local", false)]
    [InlineData("", "https://app.mypartner.local", false)]
    public void IsTrustedSource_StrictlyMatchesExactOrigin(string source, string expectedOrigin, bool expected)
        => Assert.Equal(expected, BridgeSecurityGuard.IsTrustedSource(source, expectedOrigin));

    [Theory]
    [InlineData("island:setHitRects", true)]
    [InlineData("island:requestFocus", true)]
    [InlineData("island:releaseFocus", true)]
    [InlineData("media:control", true)]
    [InlineData("media:openLyricsStage", true)]
    [InlineData("audio:setVolume", true)]
    [InlineData("audio:toggleMute", true)]
    [InlineData("audio:listOutputs", true)]
    [InlineData("audio:setDefaultOutput", true)]
    [InlineData("audio:listAppSessions", true)]
    [InlineData("audio:setAppSessionVolume", true)]
    [InlineData("audio:setAppSessionMute", true)]
    [InlineData("system:quickAction", true)]
    [InlineData("display:setBrightness", true)]
    [InlineData("shelf:startDragOut", true)]
    [InlineData("shelf:openFile", true)]
    [InlineData("shelf:revealFile", true)]
    [InlineData("shelf:removeItem", true)]
    [InlineData("shelf:pickFiles", true)]
    [InlineData("shelf:startLanShare", true)]
    [InlineData("shelf:stopLanShare", true)]
    [InlineData("shelf:getLanShareStatus", true)]
    [InlineData("clipboard:copyItem", true)]
    [InlineData("clipboard:togglePin", true)]
    [InlineData("clipboard:deleteItem", true)]
    [InlineData("clipboard:clearUnpinned", true)]
    [InlineData("data:crud", true)]
    [InlineData("calendar:importIcs", true)]
    [InlineData("calendar:scanDocument", true)]
    [InlineData("alarm:snooze", true)]
    [InlineData("alarm:dismiss", true)]
    [InlineData("app:openSettingsWindow", true)]
    [InlineData("app:openAiStudio", true)]
    [InlineData("app:setStartup", true)]
    [InlineData("app:exportBackup", true)]
    [InlineData("app:importBackup", true)]
    [InlineData("app:openExternalLink", true)]
    [InlineData("app:openAppLocation", true)]
    [InlineData("app:runUpdate", true)]
    [InlineData("ai:sendPrompt", true)]
    [InlineData("ai:translate", true)]
    [InlineData("ai:promoteToStudio", true)]
    [InlineData("ai:cancelRequest", true)]
    [InlineData("ai:captureSnip", true)]
    [InlineData("ai:listSessions", true)]
    [InlineData("ai:getSession", true)]
    [InlineData("ai:deleteSession", true)]
    [InlineData("ai:renameSession", true)]
    [InlineData("ai:exportDocument", true)]
    [InlineData("ai:getProviderStatus", true)]
    [InlineData("ai:listOllamaModels", true)]
    [InlineData("ai:listProviderModels", true)]
    [InlineData("ai:saveProviderSecret", true)]
    [InlineData("ai:deleteProviderSecret", true)]
    [InlineData("ai:testProviderConnection", true)]
    [InlineData("studio:windowControl", true)]
    [InlineData("weather:get", true)]
    [InlineData("weather:searchCities", true)]
    [InlineData("weather:setLocation", true)]
    [InlineData("notebook:list", true)]
    [InlineData("notebook:create", true)]
    [InlineData("notebook:pickFiles", true)]
    [InlineData("captions:getState", true)]
    [InlineData("captions:start", true)]
    [InlineData("captions:stop", true)]
    [InlineData("captions:updateConfig", true)]
    [InlineData("captions:downloadModel", true)]
    [InlineData("captions:deleteModel", true)]
    [InlineData("captions:saveApiKey", true)]
    [InlineData("captions:clearHistory", true)]
    [InlineData("captions:sendTest", true)]
    [InlineData("shell:exec", false)]
    [InlineData("ISLAND:SETHITRECTS", false)]
    [InlineData("island:setHitRects ", false)]
    [InlineData("", false)]
    public void IsAllowedCommand_EnforcesSpecAllowlist(string commandType, bool expected)
        => Assert.Equal(expected, BridgeSecurityGuard.IsAllowedCommand(commandType));

    [Theory]
    [InlineData("https://example.com", true)]
    [InlineData("http://example.com/docs?page=1", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("ms-msdt:/id", false)]
    [InlineData("file:///C:/Windows/System32/cmd.exe", false)]
    [InlineData("data:text/html,<script>alert(1)</script>", false)]
    [InlineData("vbscript:msgbox(1)", false)]
    [InlineData("", false)]
    public void IsAllowedExternalLink_AllowsOnlyHttpAndHttps(string url, bool expected)
        => Assert.Equal(expected, BridgeSecurityGuard.IsAllowedExternalLink(url));

    [Theory]
    [InlineData(@"\\evil-server\share\doc.pdf", false)]
    [InlineData("//evil-server/share/doc.pdf", false)]
    [InlineData(@"\\?\C:\Windows\System32\cmd.exe", false)]
    [InlineData("ms-appx:///evil", false)]
    [InlineData("file:///C:/Users/Test/notes.txt", false)]
    [InlineData("ms-msdt:/id", false)]
    [InlineData(@"..\secret.txt", false)]
    [InlineData("relative/notes.txt", false)]
    [InlineData("C:relative.txt", false)]
    [InlineData(@"C:\Users\Test\..\Admin\secret.txt", false)]
    [InlineData(@"C:\Users\Test\notes.txt:ads", false)]
    [InlineData("", false)]
    [InlineData(@"C:\Users\Test\notes.txt", true)]
    [InlineData("C:/Users/Test/notes.txt", true)]
    public void ValidateLocalPath_RejectsUncUriSchemesAndTraversal(string path, bool expectedValid)
    {
        PathValidationResult result = FilePathValidator.ValidateLocalPath(path);
        Assert.Equal(expectedValid, result.IsValid);
        if (expectedValid)
        {
            Assert.False(string.IsNullOrEmpty(result.CanonicalPath));
            Assert.Null(result.RejectionReason);
        }
        else
        {
            Assert.False(string.IsNullOrWhiteSpace(result.RejectionReason));
        }
    }

    [Theory]
    [InlineData("tool.exe", FileOpenAction.RevealInExplorer)]
    [InlineData("TOOL.EXE", FileOpenAction.RevealInExplorer)]
    [InlineData("run.bat", FileOpenAction.RevealInExplorer)]
    [InlineData("run.cmd", FileOpenAction.RevealInExplorer)]
    [InlineData("script.ps1", FileOpenAction.RevealInExplorer)]
    [InlineData("macro.vbs", FileOpenAction.RevealInExplorer)]
    [InlineData("macro.vbe", FileOpenAction.RevealInExplorer)]
    [InlineData("payload.js", FileOpenAction.RevealInExplorer)]
    [InlineData("payload.jse", FileOpenAction.RevealInExplorer)]
    [InlineData("host.wsf", FileOpenAction.RevealInExplorer)]
    [InlineData("host.wsh", FileOpenAction.RevealInExplorer)]
    [InlineData("shortcut.lnk", FileOpenAction.RevealInExplorer)]
    [InlineData("saver.scr", FileOpenAction.RevealInExplorer)]
    [InlineData("app.hta", FileOpenAction.RevealInExplorer)]
    [InlineData("setup.msi", FileOpenAction.RevealInExplorer)]
    [InlineData("legacy.com", FileOpenAction.RevealInExplorer)]
    [InlineData("legacy.pif", FileOpenAction.RevealInExplorer)]
    [InlineData("keys.reg", FileOpenAction.RevealInExplorer)]
    [InlineData("link.url", FileOpenAction.RevealInExplorer)]
    [InlineData("panel.cpl", FileOpenAction.RevealInExplorer)]
    [InlineData("console.msc", FileOpenAction.RevealInExplorer)]
    [InlineData("help.chm", FileOpenAction.RevealInExplorer)]
    [InlineData("app.jar", FileOpenAction.RevealInExplorer)]
    [InlineData("script.py", FileOpenAction.RevealInExplorer)]
    [InlineData("disk.iso", FileOpenAction.RevealInExplorer)]
    [InlineData("macro.docm", FileOpenAction.RevealInExplorer)]
    [InlineData("vector.svg", FileOpenAction.RevealInExplorer)]
    [InlineData("page.html", FileOpenAction.RevealInExplorer)]
    [InlineData("notes.pdf", FileOpenAction.OpenDirect)]
    [InlineData("readme.txt", FileOpenAction.OpenDirect)]
    [InlineData("photo.png", FileOpenAction.OpenDirect)]
    [InlineData("report.docx", FileOpenAction.OpenDirect)]
    public void DetermineOpenAction_RoutesExecutablesToRevealInExplorer(string fileName, FileOpenAction expected)
    {
        string tmp = CreateTempFile(fileName);
        Assert.Equal(expected, FilePathValidator.DetermineOpenAction(tmp));
    }

    [Fact]
    public void DetermineOpenAction_ReturnsMissingWhenFileDoesNotExist()
    {
        string missing = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.txt");
        Assert.Equal(FileOpenAction.Missing, FilePathValidator.DetermineOpenAction(missing));
    }

    [Theory]
    [InlineData("<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>")]
    [InlineData("  \r\n<SVG onload='alert(1)'/>")]
    [InlineData("<?xml version='1.0'?><svg/>")]
    [InlineData("svg<script/>")]
    public void ImageSanitizer_RejectsSvgAndXmlPayloads(string textPayload)
    {
        byte[] payload = Encoding.UTF8.GetBytes(textPayload);
        Assert.Null(ImageSanitizer.SanitizeToPng(payload));
    }

    [Fact]
    public void ImageSanitizer_RejectsOversizedPayloadAndInvalidBytes()
    {
        byte[] overDefaultLimit = new byte[5_242_881];
        overDefaultLimit[0] = 0x42;
        overDefaultLimit[1] = 0x4D;
        Assert.Null(ImageSanitizer.SanitizeToPng(overDefaultLimit));

        byte[] garbage = Encoding.UTF8.GetBytes("not a real image");
        Assert.Null(ImageSanitizer.SanitizeToPng(garbage));

        byte[] corruptPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0xFF];
        Assert.Null(ImageSanitizer.SanitizeToPng(corruptPng));
        Assert.Null(ImageSanitizer.SanitizeToPng([]));
    }

    [Fact]
    public void ImageSanitizer_ReencodesValidRasterToCleanPngAndDownscalesOversizedDimensions()
    {
        byte[] smallBmp = CreateSolidBmp(64, 32);
        byte[]? smallPng = ImageSanitizer.SanitizeToPng(smallBmp);

        Assert.NotNull(smallPng);
        AssertPngHeaderAndDimensions(smallPng, expectedWidth: 64, expectedHeight: 32);

        byte[] oversizedBmp = CreateSolidBmp(1024, 512);
        byte[]? scaledPng = ImageSanitizer.SanitizeToPng(oversizedBmp, maxWidth: 512, maxHeight: 512);

        Assert.NotNull(scaledPng);
        AssertPngHeaderAndDimensions(scaledPng, expectedWidth: 512, expectedHeight: 256);
    }

    [Theory]
    [InlineData("https://api.openai.com/v1", true)]
    [InlineData("http://127.0.0.1:1234/v1", true)]
    [InlineData("http://localhost:1234/v1", true)]
    [InlineData("http://169.254.169.254/latest/meta-data", false)]
    [InlineData("https://169.254.169.254/latest/meta-data", false)]
    [InlineData("https://10.0.0.5/v1", false)]
    [InlineData("https://172.16.0.10/v1", false)]
    [InlineData("https://192.168.1.10/v1", false)]
    [InlineData("http://api.openai.com/v1", false)]
    [InlineData("file:///C:/Windows/System32", false)]
    public void AiEndpointValidator_BlocksSsrfPrivateAndRemoteHttpEndpoints(string url, bool expectedValid)
    {
        AiEndpointValidationResult res = AiEndpointValidator.ValidateOpenAiBaseUrl(url);
        Assert.Equal(expectedValid, res.IsValid);
    }

    [Fact]
    public void AiEndpointValidator_PinsOllamaToLoopbackAndRedactsSecrets()
    {
        Uri lowPort = AiEndpointValidator.BuildPinnedOllamaBaseUri(22);
        Assert.Equal("http://127.0.0.1:1024/", lowPort.AbsoluteUri);

        Uri highPort = AiEndpointValidator.BuildPinnedOllamaBaseUri(99999);
        Assert.Equal("http://127.0.0.1:65535/", highPort.AbsoluteUri);

        string redacted = AiEndpointValidator.RedactSecrets("Failed with key AIzaSySecret12345!", "AIzaSySecret12345!");
        Assert.DoesNotContain("AIzaSySecret12345!", redacted);
        Assert.Contains("[REDACTED]", redacted);
    }

    private static void AssertPngHeaderAndDimensions(byte[] pngBytes, int expectedWidth, int expectedHeight)
    {
        Assert.True(pngBytes.Length >= 24);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, pngBytes[..8]);
        Assert.Equal("IHDR", Encoding.ASCII.GetString(pngBytes, 12, 4));

        int width = BinaryPrimitives.ReadInt32BigEndian(pngBytes.AsSpan(16, 4));
        int height = BinaryPrimitives.ReadInt32BigEndian(pngBytes.AsSpan(20, 4));
        Assert.Equal(expectedWidth, width);
        Assert.Equal(expectedHeight, height);
    }

    private static byte[] CreateSolidBmp(int width, int height)
    {
        const int fileHeaderSize = 14;
        const int dibHeaderSize = 40;
        int stride = ((width * 3) + 3) & ~3;
        int pixelDataSize = stride * height;
        int fileSize = fileHeaderSize + dibHeaderSize + pixelDataSize;

        byte[] bmp = new byte[fileSize];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2, 4), fileSize);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10, 4), fileHeaderSize + dibHeaderSize);

        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(14, 4), dibHeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(18, 4), width);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(22, 4), height);
        BinaryPrimitives.WriteInt16LittleEndian(bmp.AsSpan(26, 2), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bmp.AsSpan(28, 2), 24);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(34, 4), pixelDataSize);

        for (int y = 0; y < height; y++)
        {
            int rowStart = fileHeaderSize + dibHeaderSize + (y * stride);
            for (int x = 0; x < width; x++)
            {
                int px = rowStart + (x * 3);
                bmp[px] = 0xCC;
                bmp[px + 1] = 0x66;
                bmp[px + 2] = 0x33;
            }
        }

        return bmp;
    }
}
