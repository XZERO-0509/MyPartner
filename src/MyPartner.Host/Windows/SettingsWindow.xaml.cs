using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using MyPartner.Core.Bridge;
using MyPartner.Host.Interop;
using MyPartner.Host.WebView;

namespace MyPartner.Host.Windows;

/// <summary>
/// Dedicated Settings window hosting <c>settings.html</c> inside hardened WebView2.
/// </summary>
internal partial class SettingsWindow : Window
{
    private const int DwmwaUseImmersiveDarkMode = 20;

    private WebViewBridgeHost? _bridgeHost;

    public SettingsWindow()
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
            SettingsWebView,
            uiDistPath,
            "settings.html",
            transparentBackground: false,
            handleWebMessageAsync,
            onInitialLoadCompletedAsync,
            shutdownToken);

        await _bridgeHost.InitializeAsync(environment);
    }

    private bool _fastShutdown;

    public void PrepareFastShutdown() => _fastShutdown = true;

    public void PostPushMessage(string type, object payload) =>
        _bridgeHost?.PostPushMessage(type, payload);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowHandle = new WindowInteropHelper(this).Handle;
        int darkMode = 1;
        _ = Win32Interop.DwmSetWindowAttribute(WindowHandle, DwmwaUseImmersiveDarkMode, ref darkMode, sizeof(int));
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        _bridgeHost?.SetLowMemoryMode(WindowState == WindowState.Minimized);
    }

    protected override void OnClosed(EventArgs e)
    {
        _bridgeHost?.Dispose(_fastShutdown);
        _bridgeHost = null;
        base.OnClosed(e);
    }
}
