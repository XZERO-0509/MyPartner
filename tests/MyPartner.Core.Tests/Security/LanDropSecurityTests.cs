using System.Net;
using System.Text.Json;
using MyPartner.Core.Bridge;
using MyPartner.Core.Repositories;
using MyPartner.Core.Security;
using MyPartner.Core.Storage;
using Xunit;

namespace MyPartner.Core.Tests.Security;

public sealed class LanDropSecurityTests
{
    [Fact]
    public void GenerateShareToken_ReturnsUniqueHighEntropyUrlSafeTokens()
    {
        string t1 = LanDropSecurity.GenerateShareToken();
        string t2 = LanDropSecurity.GenerateShareToken();

        Assert.Equal(43, t1.Length);
        Assert.Equal(43, t2.Length);
        Assert.NotEqual(t1, t2);
        Assert.DoesNotContain('+', t1);
        Assert.DoesNotContain('/', t1);
        Assert.DoesNotContain('=', t1);
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("10.0.0.5", true)]
    [InlineData("10.255.255.254", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.31.254.12", true)]
    [InlineData("192.168.1.42", true)]
    [InlineData("::1", true)]
    [InlineData("::ffff:192.168.0.10", true)]
    [InlineData("172.15.255.255", false)]
    [InlineData("172.32.0.1", false)]
    [InlineData("169.254.10.20", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("::ffff:8.8.8.8", false)]
    [InlineData("2001:db8::1", false)]
    public void IsPrivateLanIpv4_AllowsOnlyPrivateAndLoopback(string ipText, bool expected)
    {
        IPAddress ip = IPAddress.Parse(ipText);
        Assert.Equal(expected, LanDropSecurity.IsPrivateLanIpv4(ip));
    }

    [Fact]
    public void IsPrivateLanIpv4_NullReturnsFalse()
    {
        Assert.False(LanDropSecurity.IsPrivateLanIpv4(null));
    }

    [Fact]
    public void ValidateConstantTimePathToken_ValidatesExactPathAndAllowsQueryString()
    {
        string token = LanDropSecurity.GenerateShareToken();

        Assert.True(LanDropSecurity.ValidateConstantTimePathToken(token, $"/d/{token}"));
        Assert.True(LanDropSecurity.ValidateConstantTimePathToken(token, $"/d/{token}?dl=1"));

        Assert.False(LanDropSecurity.ValidateConstantTimePathToken(token, $"/d/{token}/extra"));
        Assert.False(LanDropSecurity.ValidateConstantTimePathToken(token, $"/other/{token}"));
        Assert.False(LanDropSecurity.ValidateConstantTimePathToken(token, "/d/wrong"));
        Assert.False(LanDropSecurity.ValidateConstantTimePathToken(token, "/d/"));
        Assert.False(LanDropSecurity.ValidateConstantTimePathToken("", "/d/abc"));
    }

    [Fact]
    public void SanitizeDownloadFileName_StripsHeaderInjectionAndTraversal()
    {
        (string ascii, string rfc5987) = LanDropSecurity.SanitizeDownloadFileName(
            "../../evil\r\nX-Injected: yes;\"quote\".pdf");

        Assert.DoesNotContain('\r', ascii);
        Assert.DoesNotContain('\n', ascii);
        Assert.DoesNotContain('"', ascii);
        Assert.DoesNotContain(';', ascii);
        Assert.DoesNotContain('/', ascii);
        Assert.DoesNotContain('\\', ascii);
        Assert.DoesNotContain("%0D", rfc5987, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("%0A", rfc5987, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(".pdf", ascii);
    }

    [Fact]
    public void SanitizeDownloadFileName_HandlesUnicodeAndBlankNames()
    {
        (string ascii, string rfc5987) = LanDropSecurity.SanitizeDownloadFileName("報告書 2027.pdf");
        Assert.EndsWith(".pdf", ascii);
        Assert.Contains("%E5%A0%B1", rfc5987);

        (string fallbackAscii, string fallbackRfc) = LanDropSecurity.SanitizeDownloadFileName("///\"\"");
        Assert.Equal("download.bin", fallbackAscii);
        Assert.Equal("download.bin", fallbackRfc);
    }

    [Theory]
    [InlineData("GET /d/abc123 HTTP/1.1", true, "GET", "/d/abc123")]
    [InlineData("HEAD /d/abc123 HTTP/1.0", true, "HEAD", "/d/abc123")]
    [InlineData("GET /d/../etc/passwd HTTP/1.1", false, "", "")]
    [InlineData("GET /d/%2e%2e/secret HTTP/1.1", false, "", "")]
    [InlineData("GET /d/foo\\bar HTTP/1.1", false, "", "")]
    [InlineData("GET /d/foo%2fbar HTTP/1.1", false, "", "")]
    [InlineData("GET /d/foo\nbar HTTP/1.1", false, "", "")]
    [InlineData("GET /d/abc HTTP/2.0", false, "", "")]
    [InlineData("get /d/abc HTTP/1.1", false, "", "")]
    public void TryParseHttpRequestLine_EnforcesStrictSyntax(string line, bool expectedOk, string expectedMethod, string expectedPath)
    {
        bool ok = LanDropSecurity.TryParseHttpRequestLine(line, out string method, out string path);
        Assert.Equal(expectedOk, ok);
        if (expectedOk)
        {
            Assert.Equal(expectedMethod, method);
            Assert.Equal(expectedPath, path);
        }
    }

    [Fact]
    public async Task HostCommandDispatcher_ValidatesAndDispatchesV3Commands()
    {
        string tempDb = Path.Combine(Path.GetTempPath(), $"mypartner-v3-dispatch-{Guid.NewGuid():N}.db");
        try
        {
            await using var conn = await MyPartnerDatabase.InitializeAsync(tempDb);
            var settingsRepo = new SettingsRepository(conn);
            var prodRepo = new ProductivityRepository(conn);
            var calRepo = new CalendarRepository(conn);
            var shelfRepo = new ShelfClipboardRepository(conn, Path.GetTempPath());
            var backupSvc = new BackupService(conn);

            var fakeAudio = new FakeAudioService();
            var fakeLan = new FakeLanDropService();
            var fakeSys = new FakeSystemActions();

            var dispatcher = new HostCommandDispatcher(
                settingsRepo, prodRepo, calRepo, shelfRepo, backupSvc,
                audioControlService: fakeAudio,
                systemWindowActions: fakeSys);
            dispatcher.BindLocalFileDropService(fakeLan);

            // audio:listAppSessions
            BridgeResponse listResp = await DispatchAsync(dispatcher, "audio:listAppSessions", "{}");
            Assert.True(listResp.Ok);

            // audio:setAppSessionVolume valid + invalid bounds/empty sessionId
            Assert.True((await DispatchAsync(dispatcher, "audio:setAppSessionVolume", """{"sessionId":"s1","volume":0.5}""")).Ok);
            Assert.False((await DispatchAsync(dispatcher, "audio:setAppSessionVolume", """{"sessionId":"s1","volume":1.5}""")).Ok);
            Assert.False((await DispatchAsync(dispatcher, "audio:setAppSessionVolume", """{"sessionId":"","volume":0.5}""")).Ok);

            // audio:setAppSessionMute valid + invalid non-bool
            Assert.True((await DispatchAsync(dispatcher, "audio:setAppSessionMute", """{"sessionId":"s1","muted":true}""")).Ok);
            Assert.False((await DispatchAsync(dispatcher, "audio:setAppSessionMute", """{"sessionId":"s1","muted":"yes"}""")).Ok);

            // shelf:startLanShare invalid/missing + stop/status
            Assert.False((await DispatchAsync(dispatcher, "shelf:startLanShare", """{"itemId":0}""")).Ok);
            BridgeResponse missingShare = await DispatchAsync(dispatcher, "shelf:startLanShare", """{"itemId":9999}""");
            Assert.False(missingShare.Ok);
            Assert.Equal("not_found", missingShare.ErrorCode);
            Assert.True((await DispatchAsync(dispatcher, "shelf:getLanShareStatus", "{}")).Ok);
            Assert.True((await DispatchAsync(dispatcher, "shelf:stopLanShare", "{}")).Ok);

            // media:openLyricsStage
            Assert.True((await DispatchAsync(dispatcher, "media:openLyricsStage", "{}")).Ok);
            Assert.Equal(1, fakeSys.LyricsStageOpenCount);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(tempDb))
            {
                try { File.Delete(tempDb); } catch { }
            }
        }
    }

    private static Task<BridgeResponse> DispatchAsync(HostCommandDispatcher dispatcher, string type, string payloadJson)
    {
        using var doc = JsonDocument.Parse(payloadJson);
        return dispatcher.DispatchAsync(new BridgeEnvelope("req-1", type, doc.RootElement.Clone()), CommandSource.WebViewUi);
    }

    private sealed class FakeAudioService : IAudioControlService
    {
        public Task SetVolumeAsync(double normalizedVolume, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ToggleMuteAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<AppAudioSessionInfo>> ListAppSessionsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AppAudioSessionInfo>>(
            [
                new AppAudioSessionInfo("s1", 10, "Spotify", "spotify", 70, false, true, "#1DB954"),
            ]);
        public Task<bool> SetAppSessionVolumeAsync(string sessionId, double normalizedVolume, CancellationToken cancellationToken = default) =>
            Task.FromResult(sessionId == "s1");
        public Task<bool> SetAppSessionMuteAsync(string sessionId, bool muted, CancellationToken cancellationToken = default) =>
            Task.FromResult(sessionId == "s1");
    }

    private sealed class FakeLanDropService : ILocalFileDropService
    {
        public Task<LanShareStatus> StartShareAsync(FileShelfItem item, CancellationToken cancellationToken = default) =>
            Task.FromResult(LanShareStatus.Inactive);
        public Task<LanShareStatus> StopShareAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(LanShareStatus.Inactive);
        public LanShareStatus GetStatus() => LanShareStatus.Inactive;
    }

    private sealed class FakeSystemActions : ISystemWindowActions
    {
        public int LyricsStageOpenCount { get; private set; }
        public Task SetHitRectsAsync(IReadOnlyList<MyPartner.Core.Island.HitRectDip> rects, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RequestFocusAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ReleaseFocusAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task OpenSettingsWindowAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> SetStartupAsync(bool enabled, CancellationToken cancellationToken = default) => Task.FromResult(enabled);
        public Task OpenExternalLinkAsync(Uri url, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task CopyClipboardItemAsync(ClipboardEntry entry, byte[]? imageBytes, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<string?> PickIcsFilePathAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> PickBackupImportPathAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> SaveBackupExportAsync(string jsonContent, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task OpenLyricsStageAsync(CancellationToken cancellationToken = default)
        {
            LyricsStageOpenCount++;
            return Task.CompletedTask;
        }
    }
}
