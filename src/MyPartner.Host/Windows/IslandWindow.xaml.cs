using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using MyPartner.Core.Bridge;
using MyPartner.Core.Island;
using MyPartner.Host.Interop;
using MyPartner.Host.WebView;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfDragEventArgs = System.Windows.DragEventArgs;

namespace MyPartner.Host.Windows;

/// <summary>
/// Borderless transparent topmost Dynamic Island host window with precision click-through,
/// zero-focus-stealing activation control, and pill-scoped OS file drag-and-drop.
/// </summary>
internal partial class IslandWindow : Window
{
    private static readonly TimeSpan ActiveHitTestInterval = TimeSpan.FromMilliseconds(25);
    private static readonly TimeSpan IdleHitTestInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan HiddenHitTestInterval = TimeSpan.FromMilliseconds(250);

    private readonly DispatcherTimer _hitTestTimer;
    private readonly PillDropOverlayWindow _dropOverlay;
    private IReadOnlyList<HitRectDip> _hitRects = [];

    private WebViewBridgeHost? _bridgeHost;
    private DisplayMonitorInfo? _targetMonitor;
    private int _scalePercent = 100;
    private double _currentDpiScale = 1.0;

    private nint _hwnd;
    private HwndSource? _hwndSource;
    private nint _previousForegroundHwnd;

    private bool _isClickThrough = true;
    private bool _isNoActivate = true;
    private bool _isExpandedCard;
    private bool _isFullscreenHidden;
    private bool _isDraggingOverFiles;
    private bool _shelfModuleEnabled = true;
    private bool _fastShutdown;

    internal void PrepareFastShutdown() => _fastShutdown = true;

    private bool _wasMouseButtonDown;
    private bool _pointerDownStartedInside;
    private bool _externalDragCandidate;
    private bool _lastPointerOverPill;
    private long _dropGraceDeadlineTick;
    private Win32Interop.RECT _lastDropOverlayBoundsPx;
    private string _lastRegionKey = string.Empty;

    private Func<IEnumerable<string>, Task>? _onFilesDroppedAsync;

    public IslandWindow()
    {
        InitializeComponent();

        _dropOverlay = new PillDropOverlayWindow(
            onDragEnterOrOver: HandleExternalFileDragOver,
            onDragLeave: () => SetDragOverState(false),
            onFilesDroppedAsync: HandleDropFilesAsync);

        _hitTestTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = IdleHitTestInterval,
        };
        _hitTestTimer.Tick += (_, _) => UpdateCursorHitTest();

        Deactivated += (_, _) =>
        {
            if (!_isExpandedCard)
            {
                RestoreNoActivate();
            }

            PostPushMessage("island:command", new { command = "hostFocusLost" });
        };
        DragEnter += OnWindowDragEnterOrOver;
        DragOver += OnWindowDragEnterOrOver;
        DragLeave += (_, _) => SetDragOverState(false);
        Drop += OnWindowDrop;
    }

    public nint WindowHandle => _hwnd;
    public nint DropOverlayHandle => _dropOverlay.WindowHandle;

    public event Action<IReadOnlyList<HitRectDip>>? HitRectsUpdated;
    public event Action<Win32Interop.RECT, double>? MonitorPlacementUpdated;
    public event Action? TopmostRestored;
    public event Action<bool>? PointerHoverChanged;
    public event Action<bool>? ExpandedStateChanged;

    public async Task InitializeBridgeAsync(
        CoreWebView2Environment environment,
        string uiDistPath,
        Func<string, CancellationToken, Task<BridgeResponse>> handleWebMessageAsync,
        Func<Task> onInitialLoadCompletedAsync,
        Func<IEnumerable<string>, Task> onFilesDroppedAsync,
        CancellationToken shutdownToken = default)
    {
        _onFilesDroppedAsync = onFilesDroppedAsync;
        _bridgeHost = new WebViewBridgeHost(
            IslandWebView,
            uiDistPath,
            "island.html",
            transparentBackground: true,
            handleWebMessageAsync,
            onInitialLoadCompletedAsync,
            shutdownToken);

        _bridgeHost.SetLowMemoryMode(!_isExpandedCard);
        await _bridgeHost.InitializeAsync(environment);
    }

    public void SetLowMemoryMode(bool lowMemory) =>
        _bridgeHost?.SetLowMemoryMode(lowMemory);

    public void SetShelfModuleEnabled(bool enabled)
    {
        if (_shelfModuleEnabled == enabled)
        {
            return;
        }

        _shelfModuleEnabled = enabled;
        if (!enabled)
        {
            _dropGraceDeadlineTick = 0;
            SetDragOverState(false);
            HideDropOverlay();
        }
    }

    public void PostPushMessage(string type, object payload) =>
        _bridgeHost?.PostPushMessage(type, payload);

    public void UpdateHitRects(IReadOnlyList<HitRectDip> rects)
    {
        bool hadRects = _hitRects.Count > 0;
        _hitRects = rects ?? [];
        if (!hadRects && _hitRects.Count > 0 && !_isFullscreenHidden && _hitTestTimer.Interval != ActiveHitTestInterval)
        {
            _hitTestTimer.Interval = ActiveHitTestInterval;
        }

        ApplyWindowHitRegion();
        UpdateCursorHitTest();
        HitRectsUpdated?.Invoke(_hitRects);

        bool expandedNow = !_isFullscreenHidden && _hitRects.Any(static r => r.Height >= 110);
        if (expandedNow != _isExpandedCard)
        {
            _isExpandedCard = expandedNow;
            _bridgeHost?.SetLowMemoryMode(!expandedNow);
            ExpandedStateChanged?.Invoke(expandedNow);
            if (expandedNow)
            {
                // Save current foreground app and clear WS_EX_NOACTIVATE (without stealing focus)
                // so a real click into any tab input activates IslandWindow natively on the first click.
                nint currentFg = Win32Interop.GetForegroundWindow();
                if (currentFg != 0 && currentFg != _hwnd && currentFg != _dropOverlay.WindowHandle)
                {
                    _previousForegroundHwnd = currentFg;
                }

                SetNoActivate(false);
            }
            else
            {
                RestoreNoActivate();
                RestorePreviousForegroundIfFocused();
            }
        }
    }

    public void SetFullscreenHidden(bool hidden)
    {
        if (_isFullscreenHidden == hidden)
        {
            return;
        }

        _isFullscreenHidden = hidden;
        if (hidden)
        {
            if (_lastPointerOverPill)
            {
                _lastPointerOverPill = false;
                PointerHoverChanged?.Invoke(false);
                PostPushMessage("island:command", new { command = "pointerLeave" });
            }

            _dropGraceDeadlineTick = 0;
            SetDragOverState(false);
            HideDropOverlay();
            RestoreNoActivate();
            _bridgeHost?.SetLowMemoryMode(true);
        }
        else if (_hitRects.Count > 0 && _hitTestTimer.Interval != ActiveHitTestInterval)
        {
            _hitTestTimer.Interval = ActiveHitTestInterval;
        }

        ApplyWindowHitRegion();
        UpdateCursorHitTest();
    }

    public void ApplyMonitorPlacement(DisplayMonitorInfo? monitor, int scalePercent)
    {
        _targetMonitor = monitor;
        _scalePercent = Math.Clamp(scalePercent, 85, 130);
        if (monitor is not null)
        {
            _currentDpiScale = monitor.DpiScale;
        }

        if (_hwnd == 0 || _targetMonitor is null)
        {
            return;
        }

        Win32Interop.RECT bounds = IslandWindowLayout.ComputeWindowBoundsPx(_targetMonitor, _scalePercent);
        _ = Win32Interop.SetWindowPos(
            _hwnd,
            Win32Interop.HWND_TOPMOST,
            bounds.Left,
            bounds.Top,
            bounds.Width,
            bounds.Height,
            Win32Interop.SWP_NOACTIVATE);

        ApplyWindowHitRegion();
        MonitorPlacementUpdated?.Invoke(bounds, _currentDpiScale);
    }

    public void RequestFocus()
    {
        if (_hwnd == 0)
        {
            return;
        }

        nint currentFg = Win32Interop.GetForegroundWindow();
        if (currentFg != 0 && currentFg != _hwnd && currentFg != _dropOverlay.WindowHandle)
        {
            _previousForegroundHwnd = currentFg;
        }

        SetNoActivate(false);
        SetClickThrough(false);

        // If the window was already natively activated by the user's click into an input/textarea,
        // do not re-focus or call SetFocus(WebView) — preserve Chromium's active DOM caret untouched.
        if (currentFg == _hwnd)
        {
            return;
        }

        uint fgThread = currentFg != 0 ? Win32Interop.GetWindowThreadProcessId(currentFg, out _) : 0;
        uint myThread = Win32Interop.GetCurrentThreadId();
        bool attached = fgThread != 0 &&
                        fgThread != myThread &&
                        Win32Interop.AttachThreadInput(myThread, fgThread, true);
        try
        {
            _ = Win32Interop.BringWindowToTop(_hwnd);
            _ = Win32Interop.SetForegroundWindow(_hwnd);
            _ = Activate();

            if (!IslandWebView.IsKeyboardFocusWithin)
            {
                _ = IslandWebView.Focus();
            }
        }
        finally
        {
            if (attached)
            {
                _ = Win32Interop.AttachThreadInput(myThread, fgThread, false);
            }
        }
    }

    public void ReleaseFocus()
    {
        // Keep IslandWindow interactive (no WS_EX_NOACTIVATE, no kickback to Chrome) while ExpandedCard is open.
        if (_isExpandedCard)
        {
            return;
        }

        RestoreNoActivate();
        RestorePreviousForegroundIfFocused();
    }

    private void RestorePreviousForegroundIfFocused()
    {
        if (_hwnd != 0 &&
            Win32Interop.GetForegroundWindow() == _hwnd &&
            _previousForegroundHwnd != 0 &&
            _previousForegroundHwnd != _hwnd &&
            Win32Interop.IsWindow(_previousForegroundHwnd) &&
            Win32Interop.IsWindowVisible(_previousForegroundHwnd))
        {
            _ = Win32Interop.SetForegroundWindow(_previousForegroundHwnd);
        }

        _previousForegroundHwnd = 0;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;
        _hwndSource = HwndSource.FromHwnd(_hwnd);
        if (_hwndSource?.CompositionTarget is not null)
        {
            _hwndSource.CompositionTarget.BackgroundColor = Colors.Transparent;
        }

        var margins = new Win32Interop.MARGINS(-1);
        _ = Win32Interop.DwmExtendFrameIntoClientArea(_hwnd, ref margins);

        // Best-effort Windows 11 DWM square corners & border removal (no-op on Windows 10 19041+).
        int cornerPref = Win32Interop.DWMWCP_DONOTROUND;
        _ = Win32Interop.DwmSetWindowAttribute(_hwnd, Win32Interop.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));
        uint borderNone = Win32Interop.DWMWA_COLOR_NONE;
        _ = Win32Interop.DwmSetWindowAttribute(_hwnd, Win32Interop.DWMWA_BORDER_COLOR, ref borderNone, sizeof(uint));
        int excludeFromPeek = 1;
        _ = Win32Interop.DwmSetWindowAttribute(_hwnd, Win32Interop.DWMWA_EXCLUDED_FROM_PEEK, ref excludeFromPeek, sizeof(int));
        _ = Win32Interop.DwmSetWindowAttribute(_hwnd, Win32Interop.DWMWA_DISALLOW_PEEK, ref excludeFromPeek, sizeof(int));

        uint exStyle = Win32Interop.GetWindowExStyle(_hwnd);
        exStyle |= Win32Interop.WS_EX_TOOLWINDOW
            | Win32Interop.WS_EX_NOACTIVATE
            | Win32Interop.WS_EX_TOPMOST;
        exStyle &= ~(Win32Interop.WS_EX_LAYERED | Win32Interop.WS_EX_TRANSPARENT);
        Win32Interop.SetWindowExStyle(_hwnd, exStyle);
        _isNoActivate = true;
        _isClickThrough = false;

        _hwndSource?.AddHook(WndProc);

        if (_targetMonitor is not null)
        {
            ApplyMonitorPlacement(_targetMonitor, _scalePercent);
        }

        ApplyWindowHitRegion();
        _hitTestTimer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        _hitTestTimer.Stop();
        HideDropOverlay();
        _dropOverlay.Close();

        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }

        _bridgeHost?.Dispose(_fastShutdown);
        _bridgeHost = null;
        base.OnClosed(e);
    }

    private void UpdateCursorHitTest()
    {
        if (_hwnd == 0)
        {
            return;
        }

        if (!Win32Interop.GetCursorPos(out Win32Interop.POINT cursor) ||
            !Win32Interop.GetWindowRect(_hwnd, out Win32Interop.RECT winRect))
        {
            return;
        }

        bool isHidden = _isFullscreenHidden || _hitRects.Count == 0;
        bool isOverPill = IslandWindowLayout.ShouldInterceptCursor(
            cursor.X,
            cursor.Y,
            winRect.Left,
            winRect.Top,
            _currentDpiScale,
            _hitRects,
            isHidden);

        if (isOverPill != _lastPointerOverPill)
        {
            _lastPointerOverPill = isOverPill;
            PointerHoverChanged?.Invoke(isOverPill);
            if (!isOverPill)
            {
                PostPushMessage("island:command", new { command = "pointerLeave" });
            }
        }

        bool anyButtonDown =
            (Win32Interop.GetAsyncKeyState(Win32Interop.VK_LBUTTON) & 0x8000) != 0 ||
            (Win32Interop.GetAsyncKeyState(Win32Interop.VK_RBUTTON) & 0x8000) != 0;

        if (anyButtonDown && !_wasMouseButtonDown)
        {
            _dropGraceDeadlineTick = 0;
            if (isOverPill && !_isClickThrough)
            {
                _pointerDownStartedInside = true;
                _externalDragCandidate = false;
            }
            else
            {
                _pointerDownStartedInside = false;
                _externalDragCandidate = true;
            }
        }
        else if (!anyButtonDown)
        {
            _pointerDownStartedInside = false;
            _externalDragCandidate = false;
        }

        _wasMouseButtonDown = anyButtonDown;

        // Preserve capture if user initiated a slider or drag-out gesture inside the pill.
        bool keepInteractiveForInternalDrag = _pointerDownStartedInside && anyButtonDown && !isHidden;
        SetClickThrough(!(isOverPill || keepInteractiveForInternalDrag));
        UpdateAdaptiveHitTestInterval(
            isHidden,
            isOverPill || keepInteractiveForInternalDrag || _lastPointerOverPill || anyButtonDown || _isDraggingOverFiles,
            cursor,
            winRect);

        if (!anyButtonDown)
        {
            if (_isDraggingOverFiles && !isHidden)
            {
                if (_dropGraceDeadlineTick == 0)
                {
                    _dropGraceDeadlineTick = Environment.TickCount64 + 250;
                }

                // Allow Explorer's cross-process OLE IDropTarget::Drop to arrive before hiding overlay.
                if (Environment.TickCount64 < _dropGraceDeadlineTick)
                {
                    return;
                }
            }

            _dropGraceDeadlineTick = 0;
            HideDropOverlay();
            SetDragOverState(false);
            return;
        }

        _dropGraceDeadlineTick = 0;
        if (_shelfModuleEnabled &&
            _externalDragCandidate &&
            isOverPill &&
            !isHidden &&
            IslandWindowLayout.TryComputeBoundingRectPx(winRect.Left, winRect.Top, _currentDpiScale, _hitRects, out Win32Interop.RECT pillBoundsPx))
        {
            ShowOrMoveDropOverlay(pillBoundsPx);
        }
        else
        {
            HideDropOverlay();
            SetDragOverState(false);
        }
    }

    private void UpdateAdaptiveHitTestInterval(
        bool isHidden,
        bool isActiveInteraction,
        Win32Interop.POINT cursor,
        Win32Interop.RECT winRect)
    {
        TimeSpan desired;
        if (isHidden)
        {
            desired = HiddenHitTestInterval;
        }
        else if (isActiveInteraction ||
                 (cursor.Y <= winRect.Bottom + 120 &&
                  cursor.X >= winRect.Left - 80 &&
                  cursor.X <= winRect.Right + 80))
        {
            desired = ActiveHitTestInterval;
        }
        else
        {
            desired = IdleHitTestInterval;
        }

        if (_hitTestTimer.Interval != desired)
        {
            _hitTestTimer.Interval = desired;
        }
    }

    private void ShowOrMoveDropOverlay(Win32Interop.RECT boundsPx)
    {
        bool justShown = false;
        if (!_dropOverlay.IsVisible)
        {
            _dropOverlay.Owner = this;
            _dropOverlay.Show();
            justShown = true;
        }

        nint overlayHwnd = _dropOverlay.WindowHandle;
        if (overlayHwnd == 0)
        {
            return;
        }

        _dropOverlay.SetClickThrough(false);
        if (justShown || boundsPx != _lastDropOverlayBoundsPx)
        {
            _lastDropOverlayBoundsPx = boundsPx;
            _ = Win32Interop.SetWindowPos(
                overlayHwnd,
                Win32Interop.HWND_TOPMOST,
                boundsPx.Left,
                boundsPx.Top,
                boundsPx.Width,
                boundsPx.Height,
                Win32Interop.SWP_NOACTIVATE | Win32Interop.SWP_SHOWWINDOW);
        }
    }

    private void HideDropOverlay()
    {
        _lastDropOverlayBoundsPx = default;
        if (_dropOverlay.IsVisible)
        {
            _dropOverlay.SetClickThrough(true);
            _dropOverlay.Hide();
        }
    }

    private void ApplyWindowHitRegion()
    {
        if (_hwnd == 0)
        {
            return;
        }

        if (_isFullscreenHidden || _hitRects.Count == 0 || !double.IsFinite(_currentDpiScale) || _currentDpiScale <= 0)
        {
            if (string.Equals(_lastRegionKey, "EMPTY", StringComparison.Ordinal))
            {
                return;
            }

            nint emptyRgn = Win32Interop.CreateRectRgn(0, 0, 0, 0);
            if (emptyRgn != 0)
            {
                if (Win32Interop.SetWindowRgn(_hwnd, emptyRgn, false) == 0)
                {
                    _ = Win32Interop.DeleteObject(emptyRgn);
                }
                else
                {
                    _lastRegionKey = "EMPTY";
                }
            }

            return;
        }

        var keyBuilder = new System.Text.StringBuilder(_hitRects.Count * 32);
        var pxRects = new List<(int Left, int Top, int Right, int Bottom, int Ellipse, bool FlatTop, int EarPx)>(_hitRects.Count);
        const int padPx = 2;
        for (int i = 0; i < _hitRects.Count; i++)
        {
            HitRectDip rect = _hitRects[i];
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                continue;
            }

            int left = rect.FlatTop
                ? Math.Max(0, (int)Math.Floor(rect.X * _currentDpiScale))
                : Math.Max(0, (int)Math.Floor(rect.X * _currentDpiScale) - padPx);
            int top = rect.FlatTop
                ? Math.Max(0, (int)Math.Floor(rect.Y * _currentDpiScale))
                : Math.Max(0, (int)Math.Floor(rect.Y * _currentDpiScale) - padPx);
            int right = rect.FlatTop
                ? (int)Math.Ceiling((rect.X + rect.Width) * _currentDpiScale)
                : (int)Math.Ceiling((rect.X + rect.Width) * _currentDpiScale) + padPx;
            int bottom = rect.FlatTop
                ? (int)Math.Ceiling((rect.Y + rect.Height) * _currentDpiScale) + 1
                : (int)Math.Ceiling((rect.Y + rect.Height) * _currentDpiScale) + padPx;
            if (right <= left || bottom <= top)
            {
                continue;
            }

            int ellipse = Math.Max(0, (int)Math.Round(rect.CornerRadius * _currentDpiScale * 2));
            int earPx = rect.FlatTop && rect.NotchEarDip > 0
                ? Math.Max(2, (int)Math.Ceiling(rect.NotchEarDip * _currentDpiScale))
                : 0;
            pxRects.Add((left, top, right, bottom, ellipse, rect.FlatTop, earPx));
            keyBuilder
                .Append(left).Append(',')
                .Append(top).Append(',')
                .Append(right).Append(',')
                .Append(bottom).Append(',')
                .Append(ellipse).Append(',')
                .Append(rect.FlatTop ? '1' : '0').Append(',')
                .Append(earPx).Append(';');
        }

        string nextKey = pxRects.Count == 0 ? "EMPTY" : keyBuilder.ToString();
        if (string.Equals(_lastRegionKey, nextKey, StringComparison.Ordinal))
        {
            return;
        }

        nint combined = 0;
        foreach ((int left, int top, int right, int bottom, int ellipse, bool flatTop, int earPx) in pxRects)
        {
            nint part = CreateSingleHitRegion(left, top, right, bottom, ellipse, flatTop, earPx);
            if (part == 0)
            {
                continue;
            }

            if (combined == 0)
            {
                combined = part;
            }
            else
            {
                _ = Win32Interop.CombineRgn(combined, combined, part, Win32Interop.RGN_OR);
                _ = Win32Interop.DeleteObject(part);
            }
        }

        if (combined == 0)
        {
            combined = Win32Interop.CreateRectRgn(0, 0, 0, 0);
        }

        if (combined != 0)
        {
            if (Win32Interop.SetWindowRgn(_hwnd, combined, false) == 0)
            {
                _ = Win32Interop.DeleteObject(combined);
            }
            else
            {
                _lastRegionKey = nextKey;
            }
        }
    }

    private static nint CreateSingleHitRegion(
        int left,
        int top,
        int right,
        int bottom,
        int ellipse,
        bool flatTop,
        int earPx)
    {
        if (!flatTop)
        {
            return ellipse > 0
                ? Win32Interop.CreateRoundRectRgn(left, top, right, bottom, ellipse, ellipse)
                : Win32Interop.CreateRectRgn(left, top, right, bottom);
        }

        int clampedEar = earPx > 0
            ? Math.Min(earPx, Math.Max(0, Math.Min((right - left) / 3, bottom - top)))
            : 0;
        int bodyLeft = left + clampedEar;
        int bodyRight = right - clampedEar;
        if (bodyRight <= bodyLeft)
        {
            bodyLeft = left;
            bodyRight = right;
            clampedEar = 0;
        }

        nint part = ellipse > 0
            ? Win32Interop.CreateRoundRectRgn(bodyLeft, top, bodyRight, bottom + 1, ellipse, ellipse)
            : Win32Interop.CreateRectRgn(bodyLeft, top, bodyRight, bottom + 1);
        if (part == 0)
        {
            return 0;
        }

        // Square off top-left and top-right corners of the notch body so it sits flush at y=0.
        if (ellipse > 0)
        {
            int capHeight = Math.Max(1, Math.Min(bottom - top, (ellipse / 2) + 2));
            nint topCap = Win32Interop.CreateRectRgn(bodyLeft, top, bodyRight, top + capHeight);
            if (topCap != 0)
            {
                _ = Win32Interop.CombineRgn(part, part, topCap, Win32Interop.RGN_OR);
                _ = Win32Interop.DeleteObject(topCap);
            }
        }

        if (clampedEar > 0)
        {
            int earBottom = Math.Min(bottom, top + clampedEar) + 1;

            // Left unified concave shoulder ear (carved inside [left, bodyLeft]).
            nint leftEarBox = Win32Interop.CreateRectRgn(left, top, bodyLeft + 2, earBottom);
            if (leftEarBox != 0)
            {
                nint cutout = Win32Interop.CreateEllipticRgn(left - clampedEar, top, left + clampedEar, top + (clampedEar * 2));
                if (cutout != 0)
                {
                    _ = Win32Interop.CombineRgn(leftEarBox, leftEarBox, cutout, Win32Interop.RGN_DIFF);
                    _ = Win32Interop.DeleteObject(cutout);
                }

                _ = Win32Interop.CombineRgn(part, part, leftEarBox, Win32Interop.RGN_OR);
                _ = Win32Interop.DeleteObject(leftEarBox);
            }

            // Right unified concave shoulder ear (carved inside [bodyRight, right]).
            nint rightEarBox = Win32Interop.CreateRectRgn(bodyRight - 2, top, right, earBottom);
            if (rightEarBox != 0)
            {
                nint cutout = Win32Interop.CreateEllipticRgn(right - clampedEar, top, right + clampedEar, top + (clampedEar * 2));
                if (cutout != 0)
                {
                    _ = Win32Interop.CombineRgn(rightEarBox, rightEarBox, cutout, Win32Interop.RGN_DIFF);
                    _ = Win32Interop.DeleteObject(cutout);
                }

                _ = Win32Interop.CombineRgn(part, part, rightEarBox, Win32Interop.RGN_OR);
                _ = Win32Interop.DeleteObject(rightEarBox);
            }
        }

        return part;
    }

    private void SetClickThrough(bool clickThrough)
    {
        // Window hit-testing is physically clipped to active pill/card pixels via ApplyWindowHitRegion (SetWindowRgn),
        // avoiding WS_EX_LAYERED / SWP_FRAMECHANGED toggles that cause WebView2 DWM redraw flicker on app/tab switches.
        _isClickThrough = clickThrough;
    }

    private void RestoreNoActivate()
    {
        SetNoActivate(true);
        if (_hwnd != 0)
        {
            _ = Win32Interop.SetWindowPos(
                _hwnd,
                Win32Interop.HWND_TOPMOST,
                0,
                0,
                0,
                0,
                Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE);
            TopmostRestored?.Invoke();
        }
    }

    private void SetNoActivate(bool noActivate)
    {
        if (_isNoActivate == noActivate || _hwnd == 0)
        {
            return;
        }

        _isNoActivate = noActivate;
        uint exStyle = Win32Interop.GetWindowExStyle(_hwnd);
        if (noActivate)
        {
            exStyle |= Win32Interop.WS_EX_NOACTIVATE;
        }
        else
        {
            exStyle &= ~Win32Interop.WS_EX_NOACTIVATE;
        }

        Win32Interop.SetWindowExStyle(_hwnd, exStyle);
    }

    private void OnWindowDragEnterOrOver(object sender, WpfDragEventArgs e)
    {
        if (!_shelfModuleEnabled || _isFullscreenHidden || _hitRects.Count == 0)
        {
            e.Effects = System.Windows.DragDropEffects.None;
            e.Handled = true;
            SetDragOverState(false);
            return;
        }

        HandleExternalFileDragOver(e);
    }

    private async void OnWindowDrop(object sender, WpfDragEventArgs e)
    {
        try
        {
            _dropGraceDeadlineTick = 0;
            SetDragOverState(false);
            if (!_shelfModuleEnabled || _isFullscreenHidden || _hitRects.Count == 0)
            {
                return;
            }

            if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
                e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files)
            {
                e.Handled = true;
                await HandleDropFilesAsync(files);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"IslandWindow drop failed: {ex.Message}");
        }
    }

    private void HandleExternalFileDragOver(WpfDragEventArgs e)
    {
        if (!_shelfModuleEnabled)
        {
            e.Effects = System.Windows.DragDropEffects.None;
            SetDragOverState(false);
            e.Handled = true;
            return;
        }

        try
        {
            if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
            {
                e.Effects = System.Windows.DragDropEffects.Copy;
                SetDragOverState(true);
            }
            else
            {
                e.Effects = System.Windows.DragDropEffects.None;
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or System.Runtime.InteropServices.ExternalException)
        {
            e.Effects = System.Windows.DragDropEffects.None;
        }

        e.Handled = true;
    }

    private async Task HandleDropFilesAsync(IEnumerable<string> files)
    {
        _dropGraceDeadlineTick = 0;
        SetDragOverState(false);
        HideDropOverlay();

        if (_onFilesDroppedAsync is not null)
        {
            await _onFilesDroppedAsync(files);
        }
    }

    private void SetDragOverState(bool isDraggingOver)
    {
        if (_isDraggingOverFiles == isDraggingOver)
        {
            return;
        }

        _isDraggingOverFiles = isDraggingOver;
        PostPushMessage("shelf:dragState", new { isDraggingOverDesktopTop = isDraggingOver });
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == Win32Interop.WM_NCHITTEST && _isClickThrough)
        {
            handled = true;
            return new nint(Win32Interop.HTTRANSPARENT);
        }

        if (msg == Win32Interop.WM_DPICHANGED)
        {
            uint dpiX = unchecked((uint)(wParam.ToInt64() & 0xFFFF));
            uint dpiY = unchecked((uint)((wParam.ToInt64() >> 16) & 0xFFFF));
            if (dpiX > 0)
            {
                _currentDpiScale = dpiX / 96.0;
            }

            _ = Dispatcher.BeginInvoke(() =>
            {
                if (_hwnd == 0)
                {
                    return;
                }

                string? targetMonitorId = _targetMonitor?.Id;
                IReadOnlyList<DisplayMonitorInfo> freshMonitors = MonitorHelper.EnumerateMonitors();
                DisplayMonitorInfo? updatedMonitor = MonitorHelper.SelectTargetMonitor(freshMonitors, targetMonitorId);
                if (updatedMonitor is not null && dpiX > 0)
                {
                    updatedMonitor = updatedMonitor with
                    {
                        DpiX = dpiX,
                        DpiY = dpiY > 0 ? dpiY : dpiX,
                    };
                }

                if (updatedMonitor is not null)
                {
                    ApplyMonitorPlacement(updatedMonitor, _scalePercent);
                }
            });
        }

        return nint.Zero;
    }

    /// <summary>
    /// Thin pill-scoped drop target window active strictly while an external file drag enters non-hidden pill bounds,
    /// bypassing WebView2's child HWND <c>IDropTarget</c> isolation without touching wide screen edges.
    /// </summary>
    private sealed class PillDropOverlayWindow : Window
    {
        private readonly Action<WpfDragEventArgs> _onDragEnterOrOver;
        private readonly Action _onDragLeave;
        private readonly Func<IEnumerable<string>, Task> _onFilesDroppedAsync;
        private nint _hwnd;
        private bool _isClickThrough = true;

        public PillDropOverlayWindow(
            Action<WpfDragEventArgs> onDragEnterOrOver,
            Action onDragLeave,
            Func<IEnumerable<string>, Task> onFilesDroppedAsync)
        {
            _onDragEnterOrOver = onDragEnterOrOver;
            _onDragLeave = onDragLeave;
            _onFilesDroppedAsync = onFilesDroppedAsync;

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            AllowsTransparency = true;
            AllowDrop = true;
            Background = new SolidColorBrush(WpfColor.FromArgb(1, 0, 0, 0));
            Width = 1;
            Height = 1;

            DragEnter += (_, e) => _onDragEnterOrOver(e);
            DragOver += (_, e) => _onDragEnterOrOver(e);
            DragLeave += (_, _) => _onDragLeave();
            Drop += async (_, e) =>
            {
                try
                {
                    if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
                        e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files)
                    {
                        e.Handled = true;
                        await _onFilesDroppedAsync(files);
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Drop overlay drop failed: {ex.Message}");
                }
            };
        }

        public nint WindowHandle => _hwnd;

        public void SetClickThrough(bool clickThrough)
        {
            if (_hwnd == 0 || _isClickThrough == clickThrough)
            {
                return;
            }

            _isClickThrough = clickThrough;
            uint exStyle = Win32Interop.GetWindowExStyle(_hwnd);
            if (clickThrough)
            {
                exStyle |= Win32Interop.WS_EX_TRANSPARENT;
            }
            else
            {
                exStyle &= ~Win32Interop.WS_EX_TRANSPARENT;
            }

            Win32Interop.SetWindowExStyle(_hwnd, exStyle);
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _hwnd = new WindowInteropHelper(this).Handle;
            int excludeFromPeek = 1;
            _ = Win32Interop.DwmSetWindowAttribute(_hwnd, Win32Interop.DWMWA_EXCLUDED_FROM_PEEK, ref excludeFromPeek, sizeof(int));
            _ = Win32Interop.DwmSetWindowAttribute(_hwnd, Win32Interop.DWMWA_DISALLOW_PEEK, ref excludeFromPeek, sizeof(int));
            uint exStyle = Win32Interop.GetWindowExStyle(_hwnd);
            exStyle |= Win32Interop.WS_EX_TOOLWINDOW | Win32Interop.WS_EX_NOACTIVATE | Win32Interop.WS_EX_TRANSPARENT | Win32Interop.WS_EX_TOPMOST;
            Win32Interop.SetWindowExStyle(_hwnd, exStyle);
            _isClickThrough = true;
        }
    }
}
