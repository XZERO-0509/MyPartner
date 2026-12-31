using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using MyPartner.Core.Bridge;
using MyPartner.Host.WebView;

namespace MyPartner.Host.Windows;

/// <summary>
/// Frameless per-pixel alpha transparent AI Studio window hosting <c>studio.html</c>
/// via <see cref="Microsoft.Web.WebView2.Wpf.WebView2CompositionControl"/> so floating glass capsules
/// render with genuine OS transparency independently of Windows DWM transparency settings.
/// </summary>
internal partial class AiStudioWindow : Window
{
    private WebViewBridgeHost? _bridgeHost;
    private string _backdropMode = "clear";
    private string _themeMode = "light";
    private bool _isCustomMaximized;
    private Rect _restoreBounds;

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
            "bubble" => "bubble",
            "mica" => "mica",
            "acrylic" => "acrylic",
            _ => "clear",
        };
    }

    public void ApplyTheme(string? theme)
    {
        _themeMode = string.Equals(theme, "dark", StringComparison.OrdinalIgnoreCase) ? "dark" : "light";
    }

    public void ApplyWindowControl(string action, string? stringValue = null, bool? boolValue = null)
    {
        switch (action)
        {
            case "dragMove":
                if (_isCustomMaximized)
                {
                    RestoreFromCustomMaximize(preserveHorizontalCursorAnchor: true);
                }

                try
                {
                    DragMove();
                }
                catch (InvalidOperationException)
                {
                    // Pointer already released before drag started.
                }

                break;

            case "minimize":
                WindowState = WindowState.Minimized;
                break;

            case "toggleMaximize":
                ToggleCustomMaximize();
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

        // Clear WPF composition target so WebView2CompositionControl composites true per-pixel alpha.
        if (HwndSource.FromHwnd(WindowHandle) is HwndSource hwndSource &&
            hwndSource.CompositionTarget is not null)
        {
            hwndSource.CompositionTarget.BackgroundColor = Colors.Transparent;
        }
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        _bridgeHost?.SetLowMemoryMode(WindowState == WindowState.Minimized);
    }

    private bool _fastShutdown;

    public void PrepareFastShutdown() => _fastShutdown = true;

    protected override void OnClosed(EventArgs e)
    {
        _bridgeHost?.Dispose(_fastShutdown);
        _bridgeHost = null;
        base.OnClosed(e);
    }

    private void ToggleCustomMaximize()
    {
        if (!_isCustomMaximized)
        {
            _restoreBounds = new Rect(Left, Top, Width, Height);
            Rect workArea = SystemParameters.WorkArea;
            Left = workArea.Left;
            Top = workArea.Top;
            Width = workArea.Width;
            Height = workArea.Height;
            _isCustomMaximized = true;
        }
        else
        {
            RestoreFromCustomMaximize(preserveHorizontalCursorAnchor: false);
        }
    }

    private void RestoreFromCustomMaximize(bool preserveHorizontalCursorAnchor)
    {
        if (_restoreBounds.Width < MinWidth || _restoreBounds.Height < MinHeight)
        {
            _restoreBounds = new Rect(Left + 40, Top + 40, 1000, 680);
        }

        if (preserveHorizontalCursorAnchor)
        {
            Point cursorPos = PointToScreen(System.Windows.Input.Mouse.GetPosition(this));
            PresentationSource? source = PresentationSource.FromVisual(this);
            double dpiX = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
            double dpiY = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;
            double cursorDipX = cursorPos.X * dpiX;
            double cursorDipY = cursorPos.Y * dpiY;

            Width = _restoreBounds.Width;
            Height = _restoreBounds.Height;
            Left = cursorDipX - (_restoreBounds.Width / 2.0);
            Top = Math.Max(0, cursorDipY - 24);
        }
        else
        {
            Left = _restoreBounds.Left;
            Top = _restoreBounds.Top;
            Width = _restoreBounds.Width;
            Height = _restoreBounds.Height;
        }

        _isCustomMaximized = false;
    }

    private void OnResizeLeft(object sender, DragDeltaEventArgs e)
    {
        if (_isCustomMaximized)
        {
            return;
        }

        double maxDelta = Width - MinWidth;
        double clamped = Math.Min(e.HorizontalChange, maxDelta);
        Left += clamped;
        Width = Math.Max(MinWidth, Width - clamped);
    }

    private void OnResizeRight(object sender, DragDeltaEventArgs e)
    {
        if (_isCustomMaximized)
        {
            return;
        }

        Width = Math.Max(MinWidth, Width + e.HorizontalChange);
    }

    private void OnResizeTop(object sender, DragDeltaEventArgs e)
    {
        if (_isCustomMaximized)
        {
            return;
        }

        double maxDelta = Height - MinHeight;
        double clamped = Math.Min(e.VerticalChange, maxDelta);
        Top += clamped;
        Height = Math.Max(MinHeight, Height - clamped);
    }

    private void OnResizeBottom(object sender, DragDeltaEventArgs e)
    {
        if (_isCustomMaximized)
        {
            return;
        }

        Height = Math.Max(MinHeight, Height + e.VerticalChange);
    }

    private void OnResizeTopLeft(object sender, DragDeltaEventArgs e)
    {
        OnResizeTop(sender, e);
        OnResizeLeft(sender, e);
    }

    private void OnResizeTopRight(object sender, DragDeltaEventArgs e)
    {
        OnResizeTop(sender, e);
        OnResizeRight(sender, e);
    }

    private void OnResizeBottomLeft(object sender, DragDeltaEventArgs e)
    {
        OnResizeBottom(sender, e);
        OnResizeLeft(sender, e);
    }

    private void OnResizeBottomRight(object sender, DragDeltaEventArgs e)
    {
        OnResizeBottom(sender, e);
        OnResizeRight(sender, e);
    }
}
