using System.Windows.Interop;

namespace MyPartner.Host.Interop;

/// <summary>
/// Semantic action identifiers for MyPartner global hotkeys.
/// </summary>
internal enum HotkeyAction
{
    ToggleExpand = 1,
    ToggleHide = 2,
    ToggleFocus = 3,
    QuickNote = 4,
    PrivacyMode = 5,
    Calculator = 6,
    AiQuickOverlay = 7,
    SelectTranslate = 8,
    ScreenSnip = 9,
}

/// <summary>
/// Parses shortcut strings and manages Win32 <c>RegisterHotKey</c>/<c>UnregisterHotKey</c> hooks.
/// </summary>
internal sealed class GlobalHotkeyManager : IDisposable
{
    private static readonly Dictionary<string, uint> ModifierMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = Win32Interop.MOD_CONTROL,
        ["control"] = Win32Interop.MOD_CONTROL,
        ["alt"] = Win32Interop.MOD_ALT,
        ["option"] = Win32Interop.MOD_ALT,
        ["shift"] = Win32Interop.MOD_SHIFT,
        ["win"] = Win32Interop.MOD_WIN,
        ["windows"] = Win32Interop.MOD_WIN,
        ["meta"] = Win32Interop.MOD_WIN,
        ["super"] = Win32Interop.MOD_WIN,
    };

    private static readonly Dictionary<string, uint> NamedKeyMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["space"] = 0x20,
        ["spacebar"] = 0x20,
        ["tab"] = 0x09,
        ["enter"] = 0x0D,
        ["return"] = 0x0D,
        ["esc"] = 0x1B,
        ["escape"] = 0x1B,
        ["backspace"] = 0x08,
        ["delete"] = 0x2E,
        ["del"] = 0x2E,
        ["insert"] = 0x2D,
        ["ins"] = 0x2D,
        ["home"] = 0x24,
        ["end"] = 0x23,
        ["pageup"] = 0x21,
        ["pgup"] = 0x21,
        ["pagedown"] = 0x22,
        ["pgdn"] = 0x22,
        ["up"] = 0x26,
        ["arrowup"] = 0x26,
        ["down"] = 0x28,
        ["arrowdown"] = 0x28,
        ["left"] = 0x25,
        ["arrowleft"] = 0x25,
        ["right"] = 0x27,
        ["arrowright"] = 0x27,
        ["`"] = 0xC0,
        ["-"] = 0xBD,
        ["="] = 0xBB,
        ["["] = 0xDB,
        ["]"] = 0xDD,
        ["\\"] = 0xDC,
        [";"] = 0xBA,
        ["'"] = 0xDE,
        [","] = 0xBC,
        ["."] = 0xBE,
        ["/"] = 0xBF,
    };

    private readonly HashSet<int> _registeredIds = [];
    private HwndSource? _hwndSource;
    private nint _hwnd;
    private bool _disposed;

    public event EventHandler<HotkeyAction>? HotkeyPressed;

    /// <summary>
    /// Attaches the manager to a WPF window's <see cref="HwndSource"/> to receive <c>WM_HOTKEY</c>.
    /// </summary>
    public void Attach(HwndSource hwndSource)
    {
        ArgumentNullException.ThrowIfNull(hwndSource);
        Detach();
        _hwndSource = hwndSource;
        _hwnd = hwndSource.Handle;
        _hwndSource.AddHook(WndProc);
    }

    /// <summary>
    /// Unregisters previous hotkeys and registers the configured shortcuts for all 5 actions.
    /// Returns the actions whose shortcut could not be registered (e.g. invalid format or OS conflict).
    /// </summary>
    public IReadOnlyList<HotkeyAction> RegisterBindings(IReadOnlyDictionary<HotkeyAction, string> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        UnregisterAll();

        if (_disposed || _hwnd == 0)
        {
            return [];
        }

        List<HotkeyAction> failed = [];
        foreach ((HotkeyAction action, string shortcut) in bindings)
        {
            if (!TryParseHotkey(shortcut, out uint modifiers, out uint vk))
            {
                failed.Add(action);
                continue;
            }

            int id = (int)action;
            if (Win32Interop.RegisterHotKey(_hwnd, id, modifiers | Win32Interop.MOD_NOREPEAT, vk))
            {
                _registeredIds.Add(id);
            }
            else
            {
                failed.Add(action);
            }
        }

        return failed;
    }

    /// <summary>
    /// Parses a UI-normalized shortcut string (e.g. <c>"Ctrl+Alt+Space"</c>) into Win32 modifiers and VK code.
    /// Requires at least one modifier and exactly one non-modifier key.
    /// </summary>
    public static bool TryParseHotkey(string? hotkeyText, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;

        if (string.IsNullOrWhiteSpace(hotkeyText))
        {
            return false;
        }

        string[] parts = hotkeyText
            .Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (parts.Length < 2)
        {
            return false;
        }

        uint parsedMods = 0;
        uint parsedVk = 0;
        bool foundKey = false;

        foreach (string part in parts)
        {
            if (ModifierMap.TryGetValue(part, out uint mod))
            {
                parsedMods |= mod;
                continue;
            }

            if (foundKey || !TryParseVirtualKey(part, out uint vk))
            {
                return false;
            }

            parsedVk = vk;
            foundKey = true;
        }

        if (parsedMods == 0 || !foundKey)
        {
            return false;
        }

        modifiers = parsedMods;
        virtualKey = parsedVk;
        return true;
    }

    private static bool TryParseVirtualKey(string token, out uint vk)
    {
        vk = 0;
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        if (NamedKeyMap.TryGetValue(token, out vk))
        {
            return true;
        }

        if (token.Length == 1)
        {
            char upper = char.ToUpperInvariant(token[0]);
            if (upper is >= 'A' and <= 'Z' || upper is >= '0' and <= '9')
            {
                vk = upper;
                return true;
            }
        }

        if ((token[0] == 'F' || token[0] == 'f') &&
            int.TryParse(token.AsSpan(1), out int fNum) &&
            fNum is >= 1 and <= 12)
        {
            vk = (uint)(0x70 + (fNum - 1));
            return true;
        }

        return false;
    }

    private void UnregisterAll()
    {
        if (_hwnd == 0)
        {
            _registeredIds.Clear();
            return;
        }

        foreach (int id in _registeredIds)
        {
            _ = Win32Interop.UnregisterHotKey(_hwnd, id);
        }

        _registeredIds.Clear();
    }

    private void Detach()
    {
        UnregisterAll();
        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }

        _hwnd = 0;
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == Win32Interop.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (Enum.IsDefined(typeof(HotkeyAction), id))
            {
                handled = true;
                HotkeyPressed?.Invoke(this, (HotkeyAction)id);
            }
        }

        return nint.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Detach();
    }
}
