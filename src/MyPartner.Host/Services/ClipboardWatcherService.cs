using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using MyPartner.Core.Repositories;
using MyPartner.Core.Security;
using MyPartner.Host.Interop;
using WpfClipboard = System.Windows.Clipboard;

namespace MyPartner.Host.Services;

internal sealed record ClipboardCapturedPayload(
    IReadOnlyList<string> FormatNames,
    int? CanIncludeInClipboardHistory,
    string? Text,
    byte[]? RawImageBytes);

/// <summary>
/// Watches Windows clipboard updates via a message-only <see cref="HwndSource"/> (<c>AddClipboardFormatListener</c>),
/// honors password-manager exclusion markers via <see cref="ClipboardFormatFilter"/> prior to reading payloads,
/// sanitizes bitmap images through <see cref="ImageSanitizer"/>, persists entries DPAPI-encrypted,
/// and clears unpinned entries on <see cref="SessionSwitchReason.SessionLock"/> when configured.
/// </summary>
internal sealed class ClipboardWatcherService : IDisposable
{
    private const int MaxTextBytes = 2_097_152;
    private const int MaxImageBytes = 5_242_880;
    private const int MaxImageDimension = 8_192;
    private const long MaxImagePixels = 25_000_000;

    private readonly ShelfClipboardRepository _repository;
    private readonly string _clipboardImagesDir;
    private readonly Action<string, object> _pushToIsland;
    private readonly Dispatcher? _uiDispatcher;
    private readonly SemaphoreSlim? _dbGate;
    private readonly SemaphoreSlim _captureGate = new(1, 1);
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly CancellationToken _lifeToken;
    private readonly object _stateLock = new();

    private HwndSource? _messageHwndSource;
    private bool _sessionEventsSubscribed;
    private bool _started;
    private volatile bool _disposed;

    private bool _moduleEnabled = true;
    private bool _capturePaused;
    private int _maxUnpinned = 20;
    private bool _clearOnLock;

    private int _suppressDepth;
    private uint _lastSelfSequenceNumber;
    private int _inFlightCaptures;

    public ClipboardWatcherService(
        ShelfClipboardRepository repository,
        string clipboardImagesDir,
        Action<string, object> pushToIsland,
        Dispatcher? uiDispatcher = null,
        SemaphoreSlim? dbGate = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        ArgumentException.ThrowIfNullOrWhiteSpace(clipboardImagesDir);
        _clipboardImagesDir = Path.GetFullPath(clipboardImagesDir);
        _pushToIsland = pushToIsland ?? throw new ArgumentNullException(nameof(pushToIsland));
        _uiDispatcher = uiDispatcher;
        _dbGate = dbGate;
        _lifeToken = _disposeCts.Token;
    }

    public void Start()
    {
        lock (_stateLock)
        {
            if (_disposed || _started)
            {
                return;
            }

            _started = true;
        }

        SystemEvents.SessionSwitch += OnSessionSwitch;
        bool keepSessionSub = false;
        lock (_stateLock)
        {
            if (!_disposed)
            {
                _sessionEventsSubscribed = true;
                keepSessionSub = true;
            }
        }

        if (!keepSessionSub)
        {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            return;
        }

        InstallMessageWindow();
    }

    public void UpdateSettings(HostSettingsSnapshot settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _moduleEnabled = settings.ModuleShelfClipboardEnabled;
            _capturePaused = settings.ClipboardCapturePaused;
            _maxUnpinned = Math.Clamp(settings.ClipboardMaxUnpinned, 1, 200);
            _clearOnLock = settings.ClipboardClearOnLock;
        }
    }

    public void NotifyHostCopyStarting()
    {
        _ = Interlocked.Increment(ref _suppressDepth);
    }

    public void NotifyHostCopyCompleted(uint sequenceNumber)
    {
        lock (_stateLock)
        {
            if (sequenceNumber != 0)
            {
                _lastSelfSequenceNumber = sequenceNumber;
            }
        }

        int decremented = Interlocked.Decrement(ref _suppressDepth);
        if (decremented < 0)
        {
            _ = Interlocked.Exchange(ref _suppressDepth, 0);
        }
    }

    internal async Task ProcessClipboardSnapshotAsync(
        ClipboardCapturedPayload? payload,
        CancellationToken cancellationToken = default)
    {
        if (payload is null || _disposed || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        bool enabled;
        bool paused;
        int maxUnpinned;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            enabled = _moduleEnabled;
            paused = _capturePaused;
            maxUnpinned = _maxUnpinned;
        }

        if (!enabled || paused || Volatile.Read(ref _suppressDepth) > 0)
        {
            return;
        }

        if (ClipboardFormatFilter.ShouldIgnore(payload.FormatNames, payload.CanIncludeInClipboardHistory))
        {
            return;
        }

        byte[]? sanitizedImage = null;
        string? textToStore = null;

        if (!string.IsNullOrEmpty(payload.Text))
        {
            textToStore = payload.Text;
        }
        else if (payload.RawImageBytes is { Length: > 0 })
        {
            sanitizedImage = ImageSanitizer.SanitizeToPng(payload.RawImageBytes);
            if (sanitizedImage is null || sanitizedImage.Length == 0)
            {
                return;
            }
        }
        else
        {
            return;
        }

        Interlocked.Increment(ref _inFlightCaptures);
        bool captureGateHeld = false;
        CancellationTokenSource? linkedCts = null;

        try
        {
            CancellationToken effectiveToken = _lifeToken;
            if (cancellationToken.CanBeCanceled)
            {
                linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_lifeToken, cancellationToken);
                effectiveToken = linkedCts.Token;
            }

            await _captureGate.WaitAsync(effectiveToken).ConfigureAwait(false);
            captureGateHeld = true;

            if (_disposed || effectiveToken.IsCancellationRequested)
            {
                return;
            }

            IReadOnlyList<ClipboardEntry>? updatedItems = await RunWithDbGateAsync(async () =>
            {
                ClipboardEntry? added = textToStore is not null
                    ? await _repository.AddClipboardTextAsync(textToStore, maxUnpinned, effectiveToken).ConfigureAwait(false)
                    : await _repository.AddClipboardImageAsync(sanitizedImage!, _clipboardImagesDir, maxUnpinned, effectiveToken).ConfigureAwait(false);

                return added is null
                    ? null
                    : await _repository.ListClipboardEntriesAsync(effectiveToken).ConfigureAwait(false);
            }, effectiveToken).ConfigureAwait(false);

            if (updatedItems is not null && !_disposed)
            {
                SafePushClipboardUpdated(updatedItems);
            }
        }
        catch (OperationCanceledException)
        {
            // Host shutting down or request cancelled.
        }
        catch (ObjectDisposedException)
        {
            // Service disposed mid-operation.
        }
        catch (Exception ex)
        {
            // Never log clipboard contents.
            System.Diagnostics.Debug.WriteLine($"Clipboard capture failed ({ex.GetType().Name}).");
        }
        finally
        {
            if (captureGateHeld)
            {
                try
                {
                    _captureGate.Release();
                }
                catch (ObjectDisposedException)
                {
                }
            }

            linkedCts?.Dispose();
            _ = Interlocked.Decrement(ref _inFlightCaptures);
        }
    }

    internal async Task HandleSessionSwitchAsync(
        SessionSwitchReason reason,
        CancellationToken cancellationToken = default)
    {
        if (reason != SessionSwitchReason.SessionLock || _disposed || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        bool clearOnLock;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            clearOnLock = _clearOnLock;
        }

        if (!clearOnLock)
        {
            return;
        }

        Interlocked.Increment(ref _inFlightCaptures);
        bool captureGateHeld = false;
        CancellationTokenSource? linkedCts = null;

        try
        {
            CancellationToken effectiveToken = _lifeToken;
            if (cancellationToken.CanBeCanceled)
            {
                linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_lifeToken, cancellationToken);
                effectiveToken = linkedCts.Token;
            }

            await _captureGate.WaitAsync(effectiveToken).ConfigureAwait(false);
            captureGateHeld = true;

            if (_disposed || effectiveToken.IsCancellationRequested)
            {
                return;
            }

            IReadOnlyList<ClipboardEntry>? updatedItems = await RunWithDbGateAsync(async () =>
            {
                int deleted = await _repository.ClearUnpinnedClipboardAsync(_clipboardImagesDir, effectiveToken).ConfigureAwait(false);
                return deleted > 0
                    ? await _repository.ListClipboardEntriesAsync(effectiveToken).ConfigureAwait(false)
                    : null;
            }, effectiveToken).ConfigureAwait(false);

            if (updatedItems is not null && !_disposed)
            {
                SafePushClipboardUpdated(updatedItems);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Clipboard lock clear failed ({ex.GetType().Name}).");
        }
        finally
        {
            if (captureGateHeld)
            {
                try
                {
                    _captureGate.Release();
                }
                catch (ObjectDisposedException)
                {
                }
            }

            linkedCts?.Dispose();
            _ = Interlocked.Decrement(ref _inFlightCaptures);
        }
    }

    private void InstallMessageWindow()
    {
        if (_uiDispatcher is null || _uiDispatcher.HasShutdownStarted || _uiDispatcher.HasShutdownFinished)
        {
            return;
        }

        void CreateOnUiThread()
        {
            lock (_stateLock)
            {
                if (_disposed || _messageHwndSource is not null)
                {
                    return;
                }

                var parameters = new HwndSourceParameters("MyPartnerClipboardWatcher")
                {
                    Width = 0,
                    Height = 0,
                    PositionX = 0,
                    PositionY = 0,
                    WindowStyle = 0,
                    ParentWindow = Win32Interop.HWND_MESSAGE,
                };

                var source = new HwndSource(parameters);
                source.AddHook(WndProc);
                if (!Win32Interop.AddClipboardFormatListener(source.Handle))
                {
                    source.RemoveHook(WndProc);
                    source.Dispose();
                    return;
                }

                _messageHwndSource = source;
            }
        }

        if (_uiDispatcher.CheckAccess())
        {
            CreateOnUiThread();
        }
        else
        {
            _ = _uiDispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(CreateOnUiThread));
        }
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == Win32Interop.WM_CLIPBOARDUPDATE && !_disposed)
        {
            _ = HandleClipboardUpdateMessageAsync(hwnd, retryOnBusy: true);
        }

        return nint.Zero;
    }

    private async Task HandleClipboardUpdateMessageAsync(nint hwnd, bool retryOnBusy)
    {
        if (_disposed || _lifeToken.IsCancellationRequested)
        {
            return;
        }

        bool shouldCapture;
        lock (_stateLock)
        {
            shouldCapture = !_disposed && _moduleEnabled && !_capturePaused;
        }

        if (!shouldCapture || Volatile.Read(ref _suppressDepth) > 0)
        {
            return;
        }

        uint seq = Win32Interop.GetClipboardSequenceNumber();
        lock (_stateLock)
        {
            if (seq != 0 && seq == _lastSelfSequenceNumber)
            {
                _lastSelfSequenceNumber = 0;
                return;
            }
        }

        (bool opened, ClipboardCapturedPayload? payload) = TryReadClipboardSafely(hwnd);
        if (!opened && retryOnBusy && !_disposed)
        {
            try
            {
                await Task.Delay(30, _lifeToken);
                if (_disposed)
                {
                    return;
                }

                (opened, payload) = TryReadClipboardSafely(hwnd);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        if (opened && payload is not null)
        {
            await ProcessClipboardSnapshotAsync(payload, _lifeToken).ConfigureAwait(false);
        }
    }

    internal static bool ShouldSelectTextPayload(string? text, bool hasImage)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        return !hasImage || !string.IsNullOrWhiteSpace(text);
    }

    internal static bool ShouldAcceptFallbackBitmap(
        uint sequenceBefore,
        uint sequenceAfter,
        bool recheckShouldIgnore) =>
        sequenceBefore != 0 && sequenceAfter == sequenceBefore && !recheckShouldIgnore;

    private readonly record struct OpenClipboardMetadata(
        IReadOnlyList<string> FormatNames,
        int? CanIncludeFlag,
        bool ShouldIgnore,
        uint? PngFmtId,
        bool HasText,
        bool HasImage);

    private static OpenClipboardMetadata InspectOpenClipboard()
    {
        List<string> formatNames = [];
        uint? canIncludeFmtId = null;
        uint? pngFmtId = null;
        bool hasText = false;
        bool hasImage = false;
        bool sawExcludeMarker = false;

        char[] nameBuffer = new char[256];
        uint fmt = Win32Interop.EnumClipboardFormats(0);
        while (fmt != 0)
        {
            string? name = ResolveClipboardFormatName(fmt, nameBuffer);
            if (!string.IsNullOrWhiteSpace(name))
            {
                formatNames.Add(name);
                if (string.Equals(name, ClipboardFormatFilter.ExcludeFromMonitorFormat, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, ClipboardFormatFilter.ClipboardViewerIgnoreFormat, StringComparison.OrdinalIgnoreCase))
                {
                    sawExcludeMarker = true;
                }
                else if (string.Equals(name, ClipboardFormatFilter.CanIncludeInClipboardHistoryFormat, StringComparison.OrdinalIgnoreCase))
                {
                    canIncludeFmtId = fmt;
                }
                else if (string.Equals(name, "PNG", StringComparison.OrdinalIgnoreCase))
                {
                    pngFmtId = fmt;
                    hasImage = true;
                }
            }

            if (fmt is Win32Interop.CF_UNICODETEXT or Win32Interop.CF_TEXT)
            {
                hasText = true;
            }
            else if (fmt is Win32Interop.CF_BITMAP or Win32Interop.CF_DIB or Win32Interop.CF_DIBV5)
            {
                hasImage = true;
            }

            fmt = Win32Interop.EnumClipboardFormats(fmt);
        }

        int? canIncludeFlag = null;
        if (!sawExcludeMarker && canIncludeFmtId.HasValue)
        {
            canIncludeFlag = ReadDwordClipboardValue(canIncludeFmtId.Value);
        }

        bool shouldIgnore = ClipboardFormatFilter.ShouldIgnore(formatNames, canIncludeFlag);
        return new OpenClipboardMetadata(formatNames, canIncludeFlag, shouldIgnore, pngFmtId, hasText, hasImage);
    }

    private static (bool Opened, ClipboardCapturedPayload? Payload) TryReadClipboardSafely(nint hwnd)
    {
        if (!Win32Interop.OpenClipboard(hwnd))
        {
            return (false, null);
        }

        uint seqBefore;
        OpenClipboardMetadata meta;

        try
        {
            seqBefore = Win32Interop.GetClipboardSequenceNumber();
            meta = InspectOpenClipboard();

            // Evaluate exclusion formats BEFORE reading any text or image payload.
            if (meta.ShouldIgnore)
            {
                return (true, null);
            }

            if (meta.HasText)
            {
                string? text = ReadUnicodeTextFromOpenClipboard();
                if (ShouldSelectTextPayload(text, meta.HasImage))
                {
                    return (true, new ClipboardCapturedPayload(meta.FormatNames, meta.CanIncludeFlag, text, null));
                }
            }

            if (!meta.HasImage)
            {
                return (true, null);
            }

            byte[]? pngBytes = meta.PngFmtId.HasValue ? ReadRawBytesFromOpenClipboard(meta.PngFmtId.Value, MaxImageBytes) : null;
            if (pngBytes is { Length: > 0 })
            {
                return (true, new ClipboardCapturedPayload(meta.FormatNames, meta.CanIncludeFlag, null, pngBytes));
            }
        }
        finally
        {
            _ = Win32Interop.CloseClipboard();
        }

        // Win32 clipboard must be closed before invoking WPF Clipboard.GetImage fallback;
        // re-check sequence number and exclusion markers afterwards to eliminate TOCTOU races.
        byte[]? fallbackBytes = TryReadWpfBitmapAsPngBytes();
        if (fallbackBytes is null || fallbackBytes.Length == 0)
        {
            return (true, null);
        }

        uint seqAfterRead = Win32Interop.GetClipboardSequenceNumber();
        if (seqBefore == 0 || seqAfterRead != seqBefore)
        {
            return (true, null);
        }

        if (!Win32Interop.OpenClipboard(hwnd))
        {
            return (false, null);
        }

        try
        {
            uint seqWhileReopened = Win32Interop.GetClipboardSequenceNumber();
            OpenClipboardMetadata afterMeta = InspectOpenClipboard();
            if (!ShouldAcceptFallbackBitmap(seqBefore, seqWhileReopened, afterMeta.ShouldIgnore))
            {
                return (true, null);
            }

            return (true, new ClipboardCapturedPayload(meta.FormatNames, meta.CanIncludeFlag, null, fallbackBytes));
        }
        finally
        {
            _ = Win32Interop.CloseClipboard();
        }
    }

    private static string? ResolveClipboardFormatName(uint fmt, char[] buffer)
    {
        switch (fmt)
        {
            case Win32Interop.CF_TEXT:
                return "CF_TEXT";
            case Win32Interop.CF_BITMAP:
                return "CF_BITMAP";
            case Win32Interop.CF_DIB:
                return "CF_DIB";
            case Win32Interop.CF_UNICODETEXT:
                return "CF_UNICODETEXT";
            case Win32Interop.CF_HDROP:
                return "CF_HDROP";
            case Win32Interop.CF_DIBV5:
                return "CF_DIBV5";
        }

        int len = Win32Interop.GetClipboardFormatNameW(fmt, buffer, buffer.Length);
        return len > 0 ? new string(buffer, 0, len) : null;
    }

    private static int? ReadDwordClipboardValue(uint formatId)
    {
        nint handle = Win32Interop.GetClipboardData(formatId);
        if (handle == 0)
        {
            return null;
        }

        nuint size = Win32Interop.GlobalSize(handle);
        if (size < sizeof(int))
        {
            return null;
        }

        nint ptr = Win32Interop.GlobalLock(handle);
        if (ptr == 0)
        {
            return null;
        }

        try
        {
            return Marshal.ReadInt32(ptr);
        }
        finally
        {
            _ = Win32Interop.GlobalUnlock(handle);
        }
    }

    private static string? ReadUnicodeTextFromOpenClipboard()
    {
        nint handle = Win32Interop.GetClipboardData(Win32Interop.CF_UNICODETEXT);
        if (handle == 0)
        {
            return null;
        }

        nuint sizeBytes = Win32Interop.GlobalSize(handle);
        if (sizeBytes < 2 || sizeBytes > MaxTextBytes)
        {
            return null;
        }

        nint ptr = Win32Interop.GlobalLock(handle);
        if (ptr == 0)
        {
            return null;
        }

        try
        {
            return ReadNullTerminatedUnicode(ptr, sizeBytes);
        }
        finally
        {
            _ = Win32Interop.GlobalUnlock(handle);
        }
    }

    internal static string? ReadNullTerminatedUnicode(nint ptr, nuint sizeBytes)
    {
        if (ptr == 0 || sizeBytes < 2)
        {
            return null;
        }

        int maxChars = (int)Math.Min(sizeBytes / 2, MaxTextBytes / 2);
        int length = 0;
        while (length < maxChars && Marshal.ReadInt16(ptr, length * 2) != 0)
        {
            length++;
        }

        return length == 0 ? string.Empty : Marshal.PtrToStringUni(ptr, length);
    }

    private static byte[]? ReadRawBytesFromOpenClipboard(uint formatId, int maxBytes)
    {
        nint handle = Win32Interop.GetClipboardData(formatId);
        if (handle == 0)
        {
            return null;
        }

        nuint size = Win32Interop.GlobalSize(handle);
        if (size == 0 || size > (nuint)maxBytes)
        {
            return null;
        }

        nint ptr = Win32Interop.GlobalLock(handle);
        if (ptr == 0)
        {
            return null;
        }

        try
        {
            byte[] buffer = new byte[(int)size];
            Marshal.Copy(ptr, buffer, 0, buffer.Length);
            return buffer;
        }
        finally
        {
            _ = Win32Interop.GlobalUnlock(handle);
        }
    }

    private static byte[]? TryReadWpfBitmapAsPngBytes()
    {
        try
        {
            if (!WpfClipboard.ContainsImage())
            {
                return null;
            }

            BitmapSource? image = WpfClipboard.GetImage();
            if (image is null ||
                image.PixelWidth <= 0 ||
                image.PixelHeight <= 0 ||
                image.PixelWidth > MaxImageDimension ||
                image.PixelHeight > MaxImageDimension ||
                (long)image.PixelWidth * image.PixelHeight > MaxImagePixels)
            {
                return null;
            }

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            return ms.Length > 0 && ms.Length <= MaxImageBytes ? ms.ToArray() : null;
        }
        catch (Exception ex) when (ex is COMException or ExternalException or InvalidOperationException or NotSupportedException or IOException or OutOfMemoryException)
        {
            return null;
        }
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (!_disposed && e.Reason == SessionSwitchReason.SessionLock)
        {
            _ = HandleSessionSwitchAsync(e.Reason, _lifeToken);
        }
    }

    private async Task<T> RunWithDbGateAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken)
    {
        if (_dbGate is null)
        {
            return await operation().ConfigureAwait(false);
        }

        bool acquired = false;
        try
        {
            await _dbGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            return await operation().ConfigureAwait(false);
        }
        catch (ObjectDisposedException ex)
        {
            throw new OperationCanceledException("Database gate has been disposed.", ex, cancellationToken);
        }
        finally
        {
            if (acquired)
            {
                try
                {
                    _dbGate.Release();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }
    }

    private void SafePushClipboardUpdated(IReadOnlyList<ClipboardEntry> items)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _pushToIsland("clipboard:updated", new { items });
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Clipboard push failed: {ex.Message}");
        }
    }

    public void Dispose() => Dispose(skipSystemEventsUnsubscribe: false, fastShutdown: false);

    public void Dispose(bool skipSystemEventsUnsubscribe, bool fastShutdown = false)
    {
        HwndSource? hwndSource;
        bool unsubSession;

        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            hwndSource = _messageHwndSource;
            _messageHwndSource = null;
            unsubSession = _sessionEventsSubscribed;
            _sessionEventsSubscribed = false;
        }

        _disposeCts.Cancel();

        // Unsubscribing Microsoft.Win32.SystemEvents inside WM_ENDSESSION can deadlock Windows shutdown.
        if (unsubSession && !skipSystemEventsUnsubscribe)
        {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
        }

        if (hwndSource is not null)
        {
            void CleanupHwnd()
            {
                if (hwndSource.Handle != 0)
                {
                    _ = Win32Interop.RemoveClipboardFormatListener(hwndSource.Handle);
                }

                hwndSource.RemoveHook(WndProc);
                hwndSource.Dispose();
            }

            if (_uiDispatcher is not null && !_uiDispatcher.HasShutdownFinished)
            {
                if (_uiDispatcher.CheckAccess())
                {
                    CleanupHwnd();
                }
                else
                {
                    _ = _uiDispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(CleanupHwnd));
                }
            }
            else
            {
                CleanupHwnd();
            }
        }

        if (!fastShutdown)
        {
            bool drained = SpinWait.SpinUntil(() => Volatile.Read(ref _inFlightCaptures) == 0, TimeSpan.FromMilliseconds(500));
            if (drained)
            {
                _disposeCts.Dispose();
                _captureGate.Dispose();
            }
        }
    }
}
