using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using MyPartner.Core.Repositories;
using MyPartner.Core.Storage;
using MyPartner.Host.Services;
using Xunit;

namespace MyPartner.Host.Tests.Services;

public sealed class ClipboardWatcherServiceTests : IAsyncLifetime
{
    private string _tempDir = string.Empty;
    private string _imagesDir = string.Empty;
    private SqliteConnection _connection = null!;
    private ShelfClipboardRepository _repository = null!;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mypartner-clip-test-{Guid.NewGuid():N}");
        _imagesDir = Path.Combine(_tempDir, "clipboard_images");
        Directory.CreateDirectory(_imagesDir);
        _connection = await MyPartnerDatabase.InitializeAsync(Path.Combine(_tempDir, "test.db"));
        _repository = new ShelfClipboardRepository(_connection, _imagesDir);
    }

    public async Task DisposeAsync()
    {
        SqliteConnection.ClearPool(_connection);
        await _connection.DisposeAsync();
        if (Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public async Task CapturePipeline_RespectsExclusionFormatsPauseModuleToggleAndSelfCopy()
    {
        List<(string Type, object Payload)> pushes = [];
        using var watcher = new ClipboardWatcherService(
            _repository,
            _imagesDir,
            (t, p) => pushes.Add((t, p)));

        // Password manager exclusion marker: must NOT persist or emit clipboard:updated.
        await watcher.ProcessClipboardSnapshotAsync(new ClipboardCapturedPayload(
            FormatNames: ["CF_UNICODETEXT", "ExcludeClipboardContentFromMonitorProcessing"],
            CanIncludeInClipboardHistory: null,
            Text: "super-secret-password",
            RawImageBytes: null));
        Assert.Empty(await _repository.ListClipboardEntriesAsync());
        Assert.Empty(pushes);

        // CanIncludeInClipboardHistory == 0: must NOT persist.
        await watcher.ProcessClipboardSnapshotAsync(new ClipboardCapturedPayload(
            FormatNames: ["CF_UNICODETEXT", "CanIncludeInClipboardHistory"],
            CanIncludeInClipboardHistory: 0,
            Text: "123456-otp",
            RawImageBytes: null));
        Assert.Empty(await _repository.ListClipboardEntriesAsync());

        // Self-triggered host copy suppression: must NOT duplicate or push.
        watcher.NotifyHostCopyStarting();
        await watcher.ProcessClipboardSnapshotAsync(new ClipboardCapturedPayload(
            FormatNames: ["CF_UNICODETEXT"],
            CanIncludeInClipboardHistory: 1,
            Text: "host-re-copied",
            RawImageBytes: null));
        watcher.NotifyHostCopyCompleted(0);
        Assert.Empty(await _repository.ListClipboardEntriesAsync());

        // Paused capture toggle: ignored.
        watcher.UpdateSettings(HostSettingsSnapshot.Default with { ClipboardCapturePaused = true });
        await watcher.ProcessClipboardSnapshotAsync(new ClipboardCapturedPayload(
            FormatNames: ["CF_UNICODETEXT"],
            CanIncludeInClipboardHistory: 1,
            Text: "while-paused",
            RawImageBytes: null));
        Assert.Empty(await _repository.ListClipboardEntriesAsync());

        // Disabled Shelf/Clipboard module: ignored.
        watcher.UpdateSettings(HostSettingsSnapshot.Default with { ModuleShelfClipboardEnabled = false });
        await watcher.ProcessClipboardSnapshotAsync(new ClipboardCapturedPayload(
            FormatNames: ["CF_UNICODETEXT"],
            CanIncludeInClipboardHistory: 1,
            Text: "while-disabled",
            RawImageBytes: null));
        Assert.Empty(await _repository.ListClipboardEntriesAsync());

        // Valid normal capture: persisted encrypted & pushes clipboard:updated.
        watcher.UpdateSettings(HostSettingsSnapshot.Default);
        await watcher.ProcessClipboardSnapshotAsync(new ClipboardCapturedPayload(
            FormatNames: ["CF_UNICODETEXT"],
            CanIncludeInClipboardHistory: 1,
            Text: "hello clipboard",
            RawImageBytes: null));

        IReadOnlyList<ClipboardEntry> entries = await _repository.ListClipboardEntriesAsync();
        Assert.Single(entries);
        Assert.Equal("hello clipboard", entries[0].TextContent);
        Assert.Single(pushes);
        Assert.Equal("clipboard:updated", pushes[0].Type);
    }

    [Fact]
    public async Task CapturePipeline_SanitizesImagesEnforcesCapAndClearsUnpinnedOnSessionLock()
    {
        List<(string Type, object Payload)> pushes = [];
        using var watcher = new ClipboardWatcherService(
            _repository,
            _imagesDir,
            (t, p) => pushes.Add((t, p)));

        watcher.UpdateSettings(HostSettingsSnapshot.Default with
        {
            ClipboardMaxUnpinned = 2,
            ClipboardClearOnLock = true,
        });

        // SVG image payload must be rejected cleanly by ImageSanitizer.
        byte[] svgBytes = System.Text.Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>");
        await watcher.ProcessClipboardSnapshotAsync(new ClipboardCapturedPayload(
            FormatNames: ["PNG"],
            CanIncludeInClipboardHistory: null,
            Text: null,
            RawImageBytes: svgBytes));
        Assert.Empty(await _repository.ListClipboardEntriesAsync());

        // Valid BMP payload is sanitized to PNG, stored DPAPI-encrypted, and downscaled if >512px.
        byte[] largeBmp = CreateSolidBmp(800, 400);
        await watcher.ProcessClipboardSnapshotAsync(new ClipboardCapturedPayload(
            FormatNames: ["CF_BITMAP"],
            CanIncludeInClipboardHistory: null,
            Text: null,
            RawImageBytes: largeBmp));

        IReadOnlyList<ClipboardEntry> afterImage = await _repository.ListClipboardEntriesAsync();
        Assert.Single(afterImage);
        Assert.Equal("image", afterImage[0].ContentType);

        // Pin the image entry, then add 3 text clips -> unpinned cap = 2 keeps pinned + latest 2 unpinned.
        ClipboardEntry? pinned = await _repository.ToggleClipboardPinAsync(afterImage[0].Id);
        Assert.NotNull(pinned);
        Assert.True(pinned!.Pinned);

        await watcher.ProcessClipboardSnapshotAsync(new ClipboardCapturedPayload(["CF_UNICODETEXT"], null, "clip-1", null));
        await watcher.ProcessClipboardSnapshotAsync(new ClipboardCapturedPayload(["CF_UNICODETEXT"], null, "clip-2", null));
        await watcher.ProcessClipboardSnapshotAsync(new ClipboardCapturedPayload(["CF_UNICODETEXT"], null, "clip-3", null));

        IReadOnlyList<ClipboardEntry> capped = await _repository.ListClipboardEntriesAsync();
        Assert.Equal(3, capped.Count);
        Assert.Contains(capped, e => e.Pinned && e.ContentType == "image");
        Assert.DoesNotContain(capped, e => e.TextContent == "clip-1");

        // Session unlock does not clear.
        await watcher.HandleSessionSwitchAsync(SessionSwitchReason.SessionUnlock);
        Assert.Equal(3, (await _repository.ListClipboardEntriesAsync()).Count);

        // Session lock clears unpinned entries when ClipboardClearOnLock is true while preserving pinned entry.
        pushes.Clear();
        await watcher.HandleSessionSwitchAsync(SessionSwitchReason.SessionLock);
        IReadOnlyList<ClipboardEntry> afterLock = await _repository.ListClipboardEntriesAsync();
        Assert.Single(afterLock);
        Assert.True(afterLock[0].Pinned);
        Assert.Contains(pushes, p => p.Type == "clipboard:updated");
    }

    [Fact]
    public void ReadNullTerminatedUnicode_TruncatesAtFirstEmbeddedNul()
    {
        byte[] utf16Bytes = Encoding.Unicode.GetBytes("hello\0junk\0more");
        nint unmanagedPtr = Marshal.AllocHGlobal(utf16Bytes.Length);
        try
        {
            Marshal.Copy(utf16Bytes, 0, unmanagedPtr, utf16Bytes.Length);
            string? parsed = ClipboardWatcherService.ReadNullTerminatedUnicode(unmanagedPtr, (nuint)utf16Bytes.Length);
            Assert.Equal("hello", parsed);
        }
        finally
        {
            Marshal.FreeHGlobal(unmanagedPtr);
        }

        byte[] leadingNul = Encoding.Unicode.GetBytes("\0secret");
        nint leadingPtr = Marshal.AllocHGlobal(leadingNul.Length);
        try
        {
            Marshal.Copy(leadingNul, 0, leadingPtr, leadingNul.Length);
            Assert.Equal(string.Empty, ClipboardWatcherService.ReadNullTerminatedUnicode(leadingPtr, (nuint)leadingNul.Length));
        }
        finally
        {
            Marshal.FreeHGlobal(leadingPtr);
        }

        Assert.Null(ClipboardWatcherService.ReadNullTerminatedUnicode(0, 10));
    }

    [Fact]
    public void FallbackHelpers_FallThroughWhitespaceTextToImageAndRejectToctouSequenceChange()
    {
        Assert.False(ClipboardWatcherService.ShouldSelectTextPayload(null, hasImage: true));
        Assert.False(ClipboardWatcherService.ShouldSelectTextPayload(string.Empty, hasImage: true));
        Assert.False(ClipboardWatcherService.ShouldSelectTextPayload("   \r\n\t", hasImage: true));
        Assert.True(ClipboardWatcherService.ShouldSelectTextPayload("copied text", hasImage: true));
        Assert.True(ClipboardWatcherService.ShouldSelectTextPayload(" ", hasImage: false));

        Assert.True(ClipboardWatcherService.ShouldAcceptFallbackBitmap(sequenceBefore: 42, sequenceAfter: 42, recheckShouldIgnore: false));
        Assert.False(ClipboardWatcherService.ShouldAcceptFallbackBitmap(sequenceBefore: 42, sequenceAfter: 43, recheckShouldIgnore: false));
        Assert.False(ClipboardWatcherService.ShouldAcceptFallbackBitmap(sequenceBefore: 42, sequenceAfter: 42, recheckShouldIgnore: true));
        Assert.False(ClipboardWatcherService.ShouldAcceptFallbackBitmap(sequenceBefore: 0, sequenceAfter: 0, recheckShouldIgnore: false));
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
        return bmp;
    }
}
