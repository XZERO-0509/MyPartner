using System.Runtime.InteropServices;
using System.Windows.Threading;
using MyPartner.Host.Interop;
using WpfClipboard = System.Windows.Clipboard;
using WpfDataObject = System.Windows.DataObject;
using WpfIDataObject = System.Windows.IDataObject;

namespace MyPartner.Host.Services.Ai;

/// <summary>
/// Captures the currently highlighted text from the active foreground Windows app via suppressed Ctrl+C,
/// restores the previous clipboard contents cleanly, and prevents polluting Clipboard History.
/// </summary>
internal sealed class SelectToTranslateService
{
    private const int MaxSelectedChars = 8_000;

    private readonly Dispatcher _dispatcher;
    private readonly ClipboardWatcherService? _clipboardWatcher;

    public SelectToTranslateService(Dispatcher dispatcher, ClipboardWatcherService? clipboardWatcher)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _clipboardWatcher = clipboardWatcher;
    }

    public async Task<string?> CaptureSelectedTextAsync(CancellationToken cancellationToken = default)
    {
        object? backupText = null;
        bool hadText = false;

        _clipboardWatcher?.NotifyHostCopyStarting();
        uint finalSeq = Win32Interop.GetClipboardSequenceNumber();

        try
        {
            uint initialSeq = await _dispatcher.InvokeAsync(() =>
            {
                try
                {
                    if (WpfClipboard.ContainsText())
                    {
                        hadText = true;
                        backupText = WpfClipboard.GetText();
                    }

                    WpfClipboard.Clear();
                }
                catch
                {
                    // Ignore transient clipboard lock while reading backup.
                }

                return Win32Interop.GetClipboardSequenceNumber();
            }, DispatcherPriority.Normal, cancellationToken).Task.ConfigureAwait(false);

            // Allow physical modifier keys (Ctrl+Alt+T) to settle slightly and synthesize Ctrl+C.
            await Task.Delay(55, cancellationToken).ConfigureAwait(false);
            SendCtrlC();

            string? captured = null;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                await Task.Delay(25, cancellationToken).ConfigureAwait(false);
                uint currentSeq = Win32Interop.GetClipboardSequenceNumber();
                if (currentSeq == initialSeq)
                {
                    continue;
                }

                captured = await _dispatcher.InvokeAsync(() =>
                {
                    try
                    {
                        return WpfClipboard.ContainsText() ? WpfClipboard.GetText() : null;
                    }
                    catch
                    {
                        return null;
                    }
                }, DispatcherPriority.Normal, cancellationToken).Task.ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(captured))
                {
                    break;
                }
            }

            // Restore user's previous text clipboard synchronously inside suppressed window.
            finalSeq = await _dispatcher.InvokeAsync(() =>
            {
                try
                {
                    if (hadText && backupText is string prev)
                    {
                        WpfClipboard.SetDataObject(new WpfDataObject(System.Windows.DataFormats.UnicodeText, prev), copy: true);
                    }
                }
                catch
                {
                    // Best-effort clipboard restore.
                }

                return Win32Interop.GetClipboardSequenceNumber();
            }, DispatcherPriority.Normal, cancellationToken).Task.ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(captured))
            {
                return null;
            }

            string trimmed = captured.Trim();
            return trimmed.Length > MaxSelectedChars ? trimmed[..MaxSelectedChars] : trimmed;
        }
        finally
        {
            _clipboardWatcher?.NotifyHostCopyCompleted(finalSeq);
        }
    }

    private static void SendCtrlC()
    {
        var inputs = new Win32Interop.INPUT[]
        {
            KeyInput(Win32Interop.VK_CONTROL, keyUp: false),
            KeyInput(Win32Interop.VK_C, keyUp: false),
            KeyInput(Win32Interop.VK_C, keyUp: true),
            KeyInput(Win32Interop.VK_CONTROL, keyUp: true),
        };
        _ = Win32Interop.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Win32Interop.INPUT>());
    }

    private static Win32Interop.INPUT KeyInput(ushort vk, bool keyUp) =>
        new()
        {
            type = Win32Interop.INPUT_KEYBOARD,
            U = new Win32Interop.INPUT_UNION
            {
                ki = new Win32Interop.KEYBDINPUT
                {
                    wVk = vk,
                    wScan = 0,
                    dwFlags = keyUp ? Win32Interop.KEYEVENTF_KEYUP : 0,
                    time = 0,
                    dwExtraInfo = 0,
                },
            },
        };
}
