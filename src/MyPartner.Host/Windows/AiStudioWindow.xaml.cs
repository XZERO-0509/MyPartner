using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using MyPartner.Core.Bridge;
using MyPartner.Host.Interop;
using MyPartner.Host.WebView;

namespace MyPartner.Host.Windows;

/// <summary>
/// Frameless hardware-accelerated glassmorphism AI Studio window hosting <c>studio.html</c>
/// with native Windows 11 DWM Acrylic/Mica backdrops (and Windows 10 AccentPolicy fallback).
/// </summary>
internal partial class AiStudioWindow : Window
{
    private WebViewBridgeHost? _bridgeHost;
    private string _backdropMode = "acrylic";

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
        _backdropMode = string.Equals(mode, "mica", StringComparison.OrdinalIgnoreCase) ? "mica" : "acrylic";
        if (WindowHandle == 0)
        {
            return;
        }

        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
        {
            int backdropType = _backdropMode == "mica"
                ? Win32Interop.DWMSBT_MAINWINDOW
                : Win32Interop.DWMSBT_TRANSIENTWINDOW;
            _ = Win32Interop.DwmSetWindowAttribute(
                WindowHandle,
                Win32Interop.DWMWA_SYSTEMBACKDROP_TYPE,
                ref backdropType,
                sizeof(int));
        }
        else
        {
            ApplyWindows10AcrylicFallback(WindowHandle);
        }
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
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowHandle = new WindowInteropHelper(this).Handle;

        var margins = new Win32Interop.MARGINS(-1);
        _ = Win32Interop.DwmExtendFrameIntoClientArea(WindowHandle, ref margins);

        int darkMode = 1;
        _ = Win32Interop.DwmSetWindowAttribute(WindowHandle, Win32Interop.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

        int roundCorner = Win32Interop.DWMWCP_ROUND;
        _ = Win32Interop.DwmSetWindowAttribute(WindowHandle, Win32Interop.DWMWA_WINDOW_CORNER_PREFERENCE, ref roundCorner, sizeof(int));

        ApplyBackdrop(_backdropMode);
    }

    protected override void OnClosed(EventArgs e)
    {
        _bridgeHost?.Dispose();
        _bridgeHost = null;
        base.OnClosed(e);
    }

    private static void ApplyWindows10AcrylicFallback(nint hwnd)
    {
        var accent = new Win32Interop.AccentPolicy
        {
            AccentState = Win32Interop.AccentState.ACCENT_ENABLE_ACRYLICBLURBEHIND,
            AccentFlags = 2,
            // ABGR dark obsidian tint (alpha ~0xB8)
            GradientColor = 0xB8101218,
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
