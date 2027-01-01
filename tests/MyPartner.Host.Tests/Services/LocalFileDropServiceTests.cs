using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using MyPartner.Core.Bridge;
using MyPartner.Core.Repositories;
using MyPartner.Host.Services;
using Xunit;

namespace MyPartner.Host.Tests.Services;

public sealed class LocalFileDropServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _sampleFile;
    private readonly byte[] _sampleBytes;

    public LocalFileDropServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mypartner-landrop-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _sampleFile = Path.Combine(_tempDir, "hello report.txt");
        _sampleBytes = Encoding.UTF8.GetBytes("MyPartner v3.0 LAN Drop payload verification!");
        File.WriteAllBytes(_sampleFile, _sampleBytes);
    }

    [Fact]
    public async Task StartShare_ServesExactBytesWithSecurityHeadersAndAutoStopsAtMaxDownloads()
    {
        using var service = new LocalFileDropService(
            bindAddressOverride: IPAddress.Loopback,
            ttl: TimeSpan.FromMinutes(2),
            maxDownloads: 2);

        var item = new FileShelfItem(1, _sampleFile, "hello report.txt", _sampleBytes.Length, DateTimeOffset.UtcNow);
        LanShareStatus status = await service.StartShareAsync(item);

        Assert.True(status.Active);
        Assert.NotNull(status.Url);
        Assert.InRange(status.QrSize, 21, 57);
        Assert.Equal(status.QrSize * status.QrSize, status.QrModules!.Length);

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

        // 1. Wrong token returns 404
        string badUrl = $"http://127.0.0.1:{status.Port}/d/invalid-token";
        using HttpResponseMessage badResp = await http.GetAsync(badUrl);
        Assert.Equal(HttpStatusCode.NotFound, badResp.StatusCode);

        // 2. Non-GET/HEAD returns 405
        using HttpResponseMessage postResp = await http.PostAsync(status.Url, new StringContent("x"));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, postResp.StatusCode);

        // 3. HEAD succeeds without consuming download quota
        using HttpRequestMessage headReq = new(HttpMethod.Head, status.Url);
        using HttpResponseMessage headResp = await http.SendAsync(headReq);
        Assert.Equal(HttpStatusCode.OK, headResp.StatusCode);
        Assert.Equal(_sampleBytes.Length, headResp.Content.Headers.ContentLength);
        Assert.Equal(0, service.GetStatus().DownloadsUsed);

        // 4. First GET returns exact bytes + security headers
        using HttpResponseMessage get1 = await http.GetAsync(status.Url);
        Assert.Equal(HttpStatusCode.OK, get1.StatusCode);
        Assert.Equal("application/octet-stream", get1.Content.Headers.ContentType?.MediaType);
        Assert.True(get1.Headers.TryGetValues("X-Content-Type-Options", out var nosniff));
        Assert.Contains("nosniff", nosniff);
        Assert.True(get1.Headers.TryGetValues("Content-Security-Policy", out var csp));
        Assert.Contains("default-src 'none'", csp);
        Assert.Equal("attachment", get1.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal(_sampleBytes, await get1.Content.ReadAsByteArrayAsync());
        Assert.True(service.GetStatus().Active);

        // 5. Second GET reaches maxDownloads=2 and auto-stops the server
        using HttpResponseMessage get2 = await http.GetAsync(status.Url);
        Assert.Equal(HttpStatusCode.OK, get2.StatusCode);
        Assert.Equal(_sampleBytes, await get2.Content.ReadAsByteArrayAsync());

        // Give async auto-stop a moment to release the socket.
        await Task.Delay(80);
        Assert.False(service.GetStatus().Active);
    }

    [Fact]
    public async Task StartShare_RejectsMissingFile()
    {
        using var service = new LocalFileDropService(
            bindAddressOverride: IPAddress.Loopback,
            ttl: TimeSpan.FromMinutes(1),
            maxDownloads: 1);

        var missing = new FileShelfItem(9, Path.Combine(_tempDir, "does-not-exist.bin"), "does-not-exist.bin", 10, DateTimeOffset.UtcNow);
        await Assert.ThrowsAsync<FileNotFoundException>(() => service.StartShareAsync(missing));
    }

    [Fact]
    public void IsSymbolicLinkOrJunction_ReturnsFalseForRegularFile()
    {
        Assert.False(LocalFileDropService.IsSymbolicLinkOrJunction(_sampleFile));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup lock in temp dir.
        }
    }
}
