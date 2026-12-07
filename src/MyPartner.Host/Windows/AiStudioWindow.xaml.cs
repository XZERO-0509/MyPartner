using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using MyPartner.Core.Bridge;
using MyPartner.Host.Interop;
using MyPartner.Host.WebView;

namespace MyPartner.Host.Windows;

/// <summary>
/// Frameless hardware-accelerated glassmorphism AI Studio window hosting <c>studio.html</c>
/// with native Windows 11 DWM Acrylic/Mica/Clear backdrops (and Windows 10 AccentPolicy fallback).
/// </summary>
internal partial class AiStudioWindow : Window
{
    private WebViewBridgeHost? _bridgeHost;
    private string _backdropMode = "clear";
    private string _themeMode = "light";

    public AiStudioWindow()
    {
        InitializeComponent();
    }

    public nint WindowHandle { get; private set; }

    public async Task InitializeBridgeAsync(
        CoreWebView2Environment environment,
        string uiDistPath,
        Func<string, CancellationToken, Task<BridgeResponse>> handleWebMessageAsync,
        Func<Task> onInitialLoadCompletedAsync,
        CancellationToken shutdownToken = default)
    {
        _bridgeHost = new WebViewBridgeHost(
            StudioWebView,
            uiDistPath,
            "studio.html",
            transparentBackground: true,
            handleWebMessageAsync,
            onInitialLoadCompletedAsync,
            shutdownToken);

        await _bridgeHost.InitializeAsync(environment);
    }

    public void PostPushMessage(string type, object payload) =>
        _bridgeHost?.PostPushMessage(type, payload);

    public void ApplyBackdrop(string? mode)
    {
        _backdropMode = mode?.ToLowerInvariant() switch
        {
            "mica" => "mica",
            "acrylic" => "acrylic",
            _ => "clear",
        };

        if (WindowHandle == 0)
        {
            return;
        }

        // In floating "clear" mode, disable DWM rounded frame/border so no rectangular box frames the floating pills.
        int cornerPref = _backdropMode == "clear"
            ? Win32Interop.DWMWCP_DONOTROUND
            : Win32Interop.DWMWCP_ROUND;
        _ = Win32Interop.DwmSetWindowAttribute(
            WindowHandle,
            Win32Interop.DWMWA_WINDOW_CORNER_PREFERENCE,
            ref cornerPref,
            sizeof(int));

        uint borderColor = _backdropMode == "clear"
            ? Win32Interop.DWMWA_COLOR_NONE
            : Win32Interop.DWMWA_COLOR_DEFAULT;
        _ = Win32Interop.DwmSetWindowAttribute(
            WindowHandle,
            Win32Interop.DWMWA_BORDER_COLOR,
            ref borderColor,
            sizeof(uint));

        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
        {
            int backdropType = _backdropMode switch
            {
                "mica" => Win32Interop.DWMSBT_MAINWINDOW,
                "acrylic" => Win32Interop.DWMSBT_TRANSIENTWINDOW,
                _ => Win32Interop.DWMSBT_NONE,
            };
            _ = Win32Interop.DwmSetWindowAttribute(
                WindowHandle,
                Win32Interop.DWMWA_SYSTEMBACKDROP_TYPE,
                ref backdropType,
                sizeof(int));
        }
        else
        {
            ApplyWindows10BackdropFallback(WindowHandle, _backdropMode, _themeMode);
        }
    }

    public void ApplyTheme(string? theme)
    {
        _themeMode = string.Equals(theme, "dark", StringComparison.OrdinalIgnoreCase) ? "dark" : "light";
        if (WindowHandle == 0)
        {
            return;
        }

        int darkMode = _themeMode == "dark" ? 1 : 0;
        _ = Win32Interop.DwmSetWindowAttribute(
            WindowHandle,
            Win32Interop.DWMWA_USE_IMMERSIVE_DARK_MODE,
            ref darkMode,
            sizeof(int));

        ApplyBackdrop(_backdropMode);
    }

    public void ApplyWindowControl(string action, string? stringValue = null, bool? boolValue = null)
    {
        switch (action)
        {
            case "dragMove":
                if (WindowHandle != 0)
                {
                    _ = Win32Interop.ReleaseCapture();
                    _ = Win32Interop.SendMessageW(WindowHandle, Win32Interop.WM_NCLBUTTONDOWN, new nint(Win32Interop.HTCAPTION), 0);
                }

                break;

            case "minimize":
                WindowState = WindowState.Minimized;
                break;

            case "toggleMaximize":
                WindowState = WindowState == WindowState.Maximized
                    ? WindowState.Normal
                    : WindowState.Maximized;
                break;

            case "close":
                Close();
                break;

            case "setTopmost":
                Topmost = boolValue ?? !Topmost;
                break;

            case "setBackdrop":
                ApplyBackdrop(stringValue);
                break;

            case "setTheme":
                ApplyTheme(stringValue);
                break;
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowHandle = new WindowInteropHelper(this).Handle;

        // Clear WPF composition target so WebView2 DefaultBackgroundColor = Transparent composites directly over DWM glass.
        if (HwndSource.FromHwnd(WindowHandle) is HwndSource hwndSource &&
            hwndSource.CompositionTarget is not null)
        {
            hwndSource.CompositionTarget.BackgroundColor = Colors.Transparent;
        }

        // Strip WS_CAPTION and WS_SYSMENU while keeping resize frame + min/max box styles so native caption buttons never paint behind React chrome.
        uint style = Win32Interop.GetWindowStyle(WindowHandle);
        style &= ~(Win32Interop.WS_CAPTION | Win32Interop.WS_SYSMENU);
        style |= Win32Interop.WS_THICKFRAME | Win32Interop.WS_MINIMIZEBOX | Win32Interop.WS_MAXIMIZEBOX;
        _ = Win32Interop.SetWindowLongPtr(WindowHandle, Win32Interop.GWL_STYLE, new nint(unchecked((int)style)));
        _ = Win32Interop.SetWindowPos(
            WindowHandle,
            0,
            0,
            0,
            0,
            0,
            Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOZORDER | Win32Interop.SWP_FRAMECHANGED);

        var margins = new Win32Interop.MARGINS(-1);
        _ = Win32Interop.DwmExtendFrameIntoClientArea(WindowHandle, ref margins);

        int darkMode = _themeMode == "dark" ? 1 : 0;
        _ = Win32Interop.DwmSetWindowAttribute(WindowHandle, Win32Interop.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

        ApplyBackdrop(_backdropMode);
    }

    protected override void OnClosed(EventArgs e)
    {
        _bridgeHost?.Dispose();
        _bridgeHost = null;
        base.OnClosed(e);
    }

    private static void ApplyWindows10BackdropFallback(nint hwnd, string mode, string theme)
    {
        bool isClear = mode == "clear";
        bool isLight = theme == "light";
        uint tintColor = isLight ? 0x55EEF2F7u : 0x66101218u;

        var accent = new Win32Interop.AccentPolicy
        {
            AccentState = isClear
                ? Win32Interop.AccentState.ACCENT_DISABLED
                : Win32Interop.AccentState.ACCENT_ENABLE_ACRYLICBLURBEHIND,
            AccentFlags = isClear ? 0u : 2u,
            // Pure zero tint when clear so desktop/apps show through behind floating capsules with zero outer box.
            GradientColor = isClear ? 0u : tintColor,
            AnimationId = 0,
        };

        int size = Marshal.SizeOf<Win32Interop.AccentPolicy>();
        nint ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new Win32Interop.WindowCompositionAttributeData
            {
                Attribute = Win32Interop.WCA_ACCENT_POLICY,
                Data = ptr,
                SizeOfData = size,
            };
            _ = Win32Interop.SetWindowCompositionAttribute(hwnd, ref data);
        }
        catch
        {
            // Ignore on builds where SetWindowCompositionAttribute is unavailable.
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }
}
