using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using MyPartner.Core.Island;
using MyPartner.Host.Interop;
using MyPartner.Host.Services;
using WpfColor = System.Windows.Media.Color;
using WpfGeometry = System.Windows.Media.Geometry;
using WpfPath = System.Windows.Shapes.Path;
using WpfPoint = System.Windows.Point;
using WpfSize = System.Windows.Size;

namespace MyPartner.Host.Windows;

/// <summary>
/// Permanently click-through (<c>WS_EX_TRANSPARENT | WS_EX_NOACTIVATE</c>) layered WPF window
/// positioned immediately behind <see cref="IslandWindow"/> to render a hollow outer-only Gaussian
/// backlit Gemini-palette RGB halo and beat-reactive album-art glow matching the Pill or Notch contour.
/// </summary>
internal sealed class IslandAuraWindow : Window
{
    private static readonly WpfColor[] GeminiStops =
    [
        WpfColor.FromRgb(0x42, 0x85, 0xF4), // Gemini Electric Blue
        WpfColor.FromRgb(0x38, 0xBD, 0xF8), // Luminous Sky Cyan
        WpfColor.FromRgb(0x63, 0x66, 0xF1), // Gemini Indigo
        WpfColor.FromRgb(0x8B, 0x5C, 0xF6), // Gemini Violet
        WpfColor.FromRgb(0xC0, 0x84, 0xFC), // Soft Orchid
        WpfColor.FromRgb(0xEC, 0x48, 0x99), // Soft Spark Pink
        WpfColor.FromRgb(0x3B, 0x82, 0xF6), // Royal Blue
    ];

    private readonly Canvas _rootCanvas;
    private readonly WpfPath _ambientHalo;
    private readonly WpfPath _silhouetteGlow;
    private readonly BlurEffect _ambientBlur;
    private readonly BlurEffect _glowBlur;
    private readonly LinearGradientBrush _ambientBrush;
    private readonly LinearGradientBrush _silhouetteBrush;
    private readonly RotateTransform _gradientRotate;
    private readonly DispatcherTimer _renderTimer;

    private nint _hwnd;
    private nint _islandHwnd;
    private Win32Interop.RECT _lastBoundsPx;
    private double _lastDpiScale = 1.0;
    private bool _isWin32Shown;

    private HitRectDip? _primaryRect;
    private bool _isHidden;
    private bool _isExpanded;
    private bool _isNotch;
    private bool _isIdle = true;
    private bool _idleFadeEnabled = true;
    private bool _isPointerHovered;
    private bool _isPlaying;
    private bool _hasMediaSession;
    private bool _musicAppDetected;
    private bool _musicBeatAuraEnabled = true;
    private bool _ambientGlow = true;
    private string _rgbHaloMode = "idleAndMusic";
    private double _targetOpacity = 1.0;
    private double _idleOpacity = 0.18;

    private WpfColor _primaryColor = WpfColor.FromRgb(66, 133, 244);
    private WpfColor _secondaryColor = WpfColor.FromRgb(139, 92, 246);

    private double _targetEnergy;
    private double _targetBass;
    private double _targetPulse;
    private double _smoothPulse;
    private double _smoothBass;
    private double _rgbPhase;
    private double _geminiCycle;
    private double _visualFade = 1.0;
    private long _transitionSuppressUntilMs;
    private long _lastTickMs;

    private HitRectDip? _cachedGeomRect;
    private bool _cachedGeomIsNotch;
    private double _cachedGeomExpand = double.NaN;
    private double _cachedAmbientExtra = 2.5;
    private WpfGeometry? _cachedAmbientGeometry;
    private WpfGeometry? _cachedPrimaryGeometry;
    private WpfGeometry? _cachedOuterClip;
    private HitRectDip? _cachedClipRect;
    private bool _cachedClipIsNotch;
    private double _cachedCanvasW;
    private double _cachedCanvasH;

    public IslandAuraWindow()
    {
        Title = "MyPartner Island Aura";
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000;
        Top = -32000;
        Width = IslandWindowLayout.BaseCanvasWidthDip;
        Height = IslandWindowLayout.BaseCanvasHeightDip;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        AllowsTransparency = true;
        IsHitTestVisible = false;
        Focusable = false;
        Background = System.Windows.Media.Brushes.Transparent;

        _rootCanvas = new Canvas
        {
            Background = System.Windows.Media.Brushes.Transparent,
            IsHitTestVisible = false,
            ClipToBounds = false,
            Opacity = 0,
        };

        _gradientRotate = new RotateTransform(0, 0.5, 0.5);
        _ambientBrush = CreateReusableGradientBrush(_gradientRotate);
        _silhouetteBrush = CreateReusableGradientBrush(_gradientRotate);

        _ambientBlur = new BlurEffect
        {
            Radius = 12,
            KernelType = KernelType.Gaussian,
            RenderingBias = RenderingBias.Performance,
        };
        _glowBlur = new BlurEffect
        {
            Radius = 7.5,
            KernelType = KernelType.Gaussian,
            RenderingBias = RenderingBias.Performance,
        };

        _ambientHalo = new WpfPath
        {
            IsHitTestVisible = false,
            Fill = null,
            Stroke = _ambientBrush,
            StrokeThickness = 5.5,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Effect = _ambientBlur,
            Opacity = 0,
        };
        _silhouetteGlow = new WpfPath
        {
            IsHitTestVisible = false,
            Fill = null,
            Stroke = _silhouetteBrush,
            StrokeThickness = 2.8,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Effect = _glowBlur,
            Opacity = 0,
        };

        _rootCanvas.Children.Add(_ambientHalo);
        _rootCanvas.Children.Add(_silhouetteGlow);
        Content = _rootCanvas;

        _renderTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33),
        };
        _renderTimer.Tick += OnRenderTick;
    }

    public nint WindowHandle => _hwnd;
    private bool IsIdleFaded => _isIdle && _idleFadeEnabled && !_isPointerHovered;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == 0)
        {
            return;
        }

        // Note: NEVER call DwmExtendFrameIntoClientArea on an AllowsTransparency=true (WS_EX_LAYERED)
        // WPF window — Windows stops compositing layered alpha pixels when DWM glass frames overlap it.
        int excludeFromPeek = 1;
        _ = Win32Interop.DwmSetWindowAttribute(_hwnd, Win32Interop.DWMWA_EXCLUDED_FROM_PEEK, ref excludeFromPeek, sizeof(int));
        _ = Win32Interop.DwmSetWindowAttribute(_hwnd, Win32Interop.DWMWA_DISALLOW_PEEK, ref excludeFromPeek, sizeof(int));

        uint exStyle = Win32Interop.GetWindowExStyle(_hwnd);
        exStyle |= Win32Interop.WS_EX_TOOLWINDOW
            | Win32Interop.WS_EX_NOACTIVATE
            | Win32Interop.WS_EX_TRANSPARENT
            | Win32Interop.WS_EX_TOPMOST;
        Win32Interop.SetWindowExStyle(_hwnd, exStyle);

        _isWin32Shown = true;
        SyncPositionAndZOrder(desiredVisible: IsEffectivelyVisible());
    }

    protected override void OnClosed(EventArgs e)
    {
        _renderTimer.Stop();
        _renderTimer.Tick -= OnRenderTick;
        base.OnClosed(e);
    }

    public void SyncMonitorBounds(Win32Interop.RECT boundsPx, nint islandHwnd, double dpiScale = 1.0)
    {
        _lastBoundsPx = boundsPx;
        if (islandHwnd != 0)
        {
            _islandHwnd = islandHwnd;
        }

        if (double.IsFinite(dpiScale) && dpiScale > 0)
        {
            _lastDpiScale = dpiScale;
        }

        SyncPositionAndZOrder();
    }

    public void EnsureBehindIsland(nint islandHwnd)
    {
        if (islandHwnd != 0)
        {
            _islandHwnd = islandHwnd;
        }

        SyncPositionAndZOrder();
    }

    public void SetPointerHovered(bool hovered)
    {
        if (_isPointerHovered == hovered)
        {
            return;
        }

        _isPointerHovered = hovered;
        RefreshAnimationLoopState();
    }

    public void UpdateHitRects(IReadOnlyList<HitRectDip>? rects)
    {
        HitRectDip? primary = null;
        if (rects is not null && rects.Count > 0)
        {
            for (int i = 0; i < rects.Count; i++)
            {
                if (rects[i].Width > 0 && rects[i].Height > 0)
                {
                    primary = rects[i];
                    break;
                }
            }
        }

        if (_primaryRect is { } prev && primary is { } next &&
            (Math.Abs(prev.Width - next.Width) > 14 || Math.Abs(prev.Height - next.Height) > 14))
        {
            // Briefly suppress aura during Framer Motion layout morphing so no double-layer ghost lags behind.
            _visualFade = 0.0;
            _transitionSuppressUntilMs = Environment.TickCount64 + 140;
        }

        _primaryRect = primary;
        _isExpanded = primary?.IsExpanded ?? (primary is not null && primary.Height >= 110);
        bool likelyIdle = primary is not null && !_isExpanded && primary.Width <= 240 && primary.Height <= 50;
        _isIdle = primary?.IsIdle ?? (likelyIdle && !_hasMediaSession);
        _isNotch = primary?.FlatTop ?? _isNotch;

        if (_primaryRect is { } activeRect)
        {
            double safeScale = double.IsFinite(_lastDpiScale) && _lastDpiScale > 0 ? _lastDpiScale : 1.0;
            double w = _lastBoundsPx.Width > 0
                ? Math.Max(IslandWindowLayout.BaseCanvasWidthDip, _lastBoundsPx.Width / safeScale)
                : Math.Max(Width, IslandWindowLayout.BaseCanvasWidthDip);
            double h = _lastBoundsPx.Height > 0
                ? Math.Max(IslandWindowLayout.BaseCanvasHeightDip, _lastBoundsPx.Height / safeScale)
                : Math.Max(Height, IslandWindowLayout.BaseCanvasHeightDip);
            EnsureOuterClip(w, h, activeRect, _isNotch);
        }
        else
        {
            _rootCanvas.Clip = null;
        }

        EnsureBehindIsland(_islandHwnd);
        RefreshAnimationLoopState();
    }

    public void UpdateSettings(HostSettingsSnapshot settings, bool isManuallyHidden, bool isFullscreenHidden)
    {
        ArgumentNullException.ThrowIfNull(settings);

        _isNotch = string.Equals(settings.Style, "notch", StringComparison.Ordinal);
        _musicBeatAuraEnabled = settings.MusicBeatAuraEnabled;
        _ambientGlow = settings.AmbientGlow;
        _rgbHaloMode = settings.RgbHaloMode;
        _idleFadeEnabled = settings.IdleFadeEnabled;
        _isHidden = isManuallyHidden || isFullscreenHidden;
        _targetOpacity = Math.Clamp(settings.ActiveOpacityPercent / 100.0, 0.2, 1.0);
        _idleOpacity = Math.Clamp(settings.IdleOpacityPercent / 100.0, 0.05, 1.0);

        RefreshAnimationLoopState();
    }

    public void SetHiddenState(bool isHidden)
    {
        if (_isHidden == isHidden)
        {
            return;
        }

        _isHidden = isHidden;
        RefreshAnimationLoopState();
    }

    public void UpdateMediaState(MediaStatePayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        _isPlaying = string.Equals(payload.Status, "playing", StringComparison.Ordinal);
        _hasMediaSession = !string.Equals(payload.Status, "stopped", StringComparison.Ordinal);
        if (_primaryRect is { } rect)
        {
            _isIdle = rect.IsIdle ?? (!_isExpanded && rect.Width <= 240 && rect.Height <= 50 && !_hasMediaSession);
        }
        _primaryColor = ParseHexColor(payload.AccentColor, GeminiStops[0]);
        _secondaryColor = ParseHexColor(payload.SecondaryAccentColor, GeminiStops[3]);

        if (!_isPlaying)
        {
            _targetEnergy = 0;
            _targetBass = 0;
            _targetPulse = 0;
        }

        RefreshAnimationLoopState();
    }

    public void UpdateMusicAppPresence(bool musicAppDetected)
    {
        if (_musicAppDetected == musicAppDetected)
        {
            return;
        }

        _musicAppDetected = musicAppDetected;
        RefreshAnimationLoopState();
    }

    public void PushBeat(double energy, double bass, double pulse)
    {
        _targetEnergy = Math.Clamp(double.IsFinite(energy) ? energy : 0, 0, 1);
        _targetBass = Math.Clamp(double.IsFinite(bass) ? bass : 0, 0, 1);
        _targetPulse = Math.Clamp(double.IsFinite(pulse) ? pulse : 0, 0, 1);
    }

    internal static bool ShouldRenderRgbHalo(
        string rgbHaloMode,
        bool isIdle,
        bool musicAppDetected,
        bool isExpanded = false,
        bool isIdleFaded = false)
    {
        if (isExpanded)
        {
            return false;
        }

        return rgbHaloMode switch
        {
            "always" => true,
            "idleAndMusic" => (!isIdleFaded || musicAppDetected) && (isIdle || musicAppDetected),
            "musicOnly" => musicAppDetected,
            _ => false,
        };
    }

    internal static (
        double ExpandDip,
        double AmbientExtraDip,
        double GlowBlurRadius,
        double AmbientBlurRadius,
        double SilhouetteStrokeThickness,
        double AmbientStrokeThickness) ComputeRgbHaloMetrics(bool musicAppDetected) =>
        musicAppDetected
            ? (1.0, 1.2, 9.0, 14.0, 3.0, 6.0)
            : (0.7, 1.2, 7.5, 12.0, 2.5, 5.0);

    internal static WpfColor SampleGeminiPalette(double phase01)
    {
        double wrapped = phase01 - Math.Floor(phase01);
        double scaled = wrapped * GeminiStops.Length;
        int idx0 = (int)Math.Floor(scaled) % GeminiStops.Length;
        int idx1 = (idx0 + 1) % GeminiStops.Length;
        double frac = scaled - Math.Floor(scaled);
        double smooth = 0.5 - (0.5 * Math.Cos(frac * Math.PI));

        WpfColor a = GeminiStops[idx0];
        WpfColor b = GeminiStops[idx1];
        return WpfColor.FromRgb(
            (byte)Math.Clamp((int)Math.Round(a.R + ((b.R - a.R) * smooth)), 0, 255),
            (byte)Math.Clamp((int)Math.Round(a.G + ((b.G - a.G) * smooth)), 0, 255),
            (byte)Math.Clamp((int)Math.Round(a.B + ((b.B - a.B) * smooth)), 0, 255));
    }

    internal static WpfGeometry BuildSilhouetteGeometry(HitRectDip rect, bool isNotch, double expandDip)
    {
        double expand = Math.Clamp(double.IsFinite(expandDip) ? expandDip : 0.0, 0.0, 24.0);
        if (!isNotch)
        {
            double x = rect.X - expand;
            double y = rect.Y - expand;
            double w = Math.Max(4.0, rect.Width + (expand * 2.0));
            double h = Math.Max(4.0, rect.Height + (expand * 2.0));
            double baseRadius = rect.CornerRadius > 0 ? rect.CornerRadius : Math.Min(rect.Width, rect.Height) * 0.5;
            double rx = Math.Clamp(baseRadius + expand, 0.0, Math.Min(w, h) * 0.5);
            var pill = new RectangleGeometry(new Rect(x, y, w, h), rx, rx);
            pill.Freeze();
            return pill;
        }

        double nx = rect.X - expand;
        double ny = Math.Max(0.0, rect.Y);
        double nw = Math.Max(20.0, rect.Width + (expand * 2.0));
        double nh = Math.Max(16.0, rect.Height + expand);
        double ear = Math.Clamp(rect.NotchEarDip > 0 ? rect.NotchEarDip : 12.0, 0.0, Math.Min(nw / 3.0, nh / 2.0));
        double nr = Math.Clamp((rect.CornerRadius > 0 ? rect.CornerRadius : 15.0) + (expand * 0.65), 4.0, Math.Min((nw - (2.0 * ear)) / 2.0, Math.Max(4.0, nh - ear)));

        var figure = new PathFigure
        {
            StartPoint = new WpfPoint(nx, ny),
            IsClosed = true,
            IsFilled = true,
        };
        figure.Segments.Add(new BezierSegment(
            new WpfPoint(nx + (ear * 0.58), ny),
            new WpfPoint(nx + ear, ny + (ear * 0.42)),
            new WpfPoint(nx + ear, ny + ear),
            isStroked: true));
        figure.Segments.Add(new LineSegment(new WpfPoint(nx + ear, ny + nh - nr), isStroked: true));
        figure.Segments.Add(new ArcSegment(
            new WpfPoint(nx + ear + nr, ny + nh),
            new WpfSize(nr, nr),
            0,
            isLargeArc: false,
            SweepDirection.Counterclockwise,
            isStroked: true));
        figure.Segments.Add(new LineSegment(new WpfPoint(nx + nw - ear - nr, ny + nh), isStroked: true));
        figure.Segments.Add(new ArcSegment(
            new WpfPoint(nx + nw - ear, ny + nh - nr),
            new WpfSize(nr, nr),
            0,
            isLargeArc: false,
            SweepDirection.Counterclockwise,
            isStroked: true));
        figure.Segments.Add(new LineSegment(new WpfPoint(nx + nw - ear, ny + ear), isStroked: true));
        figure.Segments.Add(new BezierSegment(
            new WpfPoint(nx + nw - ear, ny + (ear * 0.42)),
            new WpfPoint(nx + nw - (ear * 0.58), ny),
            new WpfPoint(nx + nw, ny),
            isStroked: true));

        var pathGeom = new PathGeometry();
        pathGeom.Figures.Add(figure);
        pathGeom.Freeze();
        return pathGeom;
    }

    internal static WpfGeometry BuildOuterOnlyClipGeometry(
        double canvasWidth,
        double canvasHeight,
        HitRectDip innerRect,
        bool isNotch)
    {
        var outer = new RectangleGeometry(new Rect(0, 0, Math.Max(100, canvasWidth), Math.Max(100, canvasHeight)));
        outer.Freeze();
        WpfGeometry innerHole = BuildSilhouetteGeometry(innerRect, isNotch, expandDip: 0.0);
        var combined = new CombinedGeometry(GeometryCombineMode.Exclude, outer, innerHole);
        combined.Freeze();
        return combined;
    }

    private bool IsEffectivelyVisible()
    {
        if (_isHidden || _primaryRect is null)
        {
            return false;
        }

        if (_isPlaying && (_musicBeatAuraEnabled || _ambientGlow))
        {
            return true;
        }

        return ShouldRenderRgbHalo(_rgbHaloMode, _isIdle, _musicAppDetected, _isExpanded, IsIdleFaded);
    }

    internal static bool TryResolveAnchorBoundsPx(
        Win32Interop.RECT? liveIslandRectPx,
        Win32Interop.RECT fallbackBoundsPx,
        out Win32Interop.RECT resolved)
    {
        if (liveIslandRectPx is { } live && live.Width > 0 && live.Height > 0)
        {
            resolved = live;
            return true;
        }

        if (fallbackBoundsPx.Width > 0 && fallbackBoundsPx.Height > 0)
        {
            resolved = fallbackBoundsPx;
            return true;
        }

        resolved = default;
        return false;
    }

    internal static bool HasBoundsDrift(Win32Interop.RECT currentPx, Win32Interop.RECT targetPx) =>
        currentPx.Left != targetPx.Left ||
        currentPx.Top != targetPx.Top ||
        currentPx.Right != targetPx.Right ||
        currentPx.Bottom != targetPx.Bottom;

    private void RefreshAnimationLoopState()
    {
        if (!IsEffectivelyVisible())
        {
            _renderTimer.Stop();
            _rootCanvas.Opacity = 0;
            _ambientHalo.Opacity = 0;
            _silhouetteGlow.Opacity = 0;
            if (_hwnd != 0 && _isWin32Shown)
            {
                // Hide purely via Win32 SWP_HIDEWINDOW so WPF never restores stale Left/Top on re-show.
                SyncPositionAndZOrder(desiredVisible: false);
            }

            return;
        }

        TimeSpan desiredInterval = _isPlaying
            ? TimeSpan.FromMilliseconds(33)
            : TimeSpan.FromMilliseconds(50);
        if (_renderTimer.Interval != desiredInterval)
        {
            _renderTimer.Interval = desiredInterval;
        }

        if (_hwnd != 0)
        {
            // Atomically lock position + size + Z-order behind IslandWindow before showing.
            SyncPositionAndZOrder(desiredVisible: true);
        }

        _lastTickMs = Environment.TickCount64;
        if (!_renderTimer.IsEnabled)
        {
            _renderTimer.Start();
        }

        RenderCurrentFrame(dtSec: 0.016);
    }

    private void OnRenderTick(object? sender, EventArgs e)
    {
        long now = Environment.TickCount64;
        double dt = Math.Clamp((now - _lastTickMs) / 1000.0, 0.008, 0.08);
        _lastTickMs = now;
        RenderCurrentFrame(dt);
    }

    private void RenderCurrentFrame(double dtSec)
    {
        if (!IsEffectivelyVisible() || _primaryRect is not { } rect)
        {
            _rootCanvas.Opacity = 0;
            return;
        }

        if (_isWin32Shown && _hwnd != 0 && _islandHwnd != 0 &&
            Win32Interop.GetWindowRect(_hwnd, out Win32Interop.RECT auraRect) &&
            Win32Interop.GetWindowRect(_islandHwnd, out Win32Interop.RECT islandRect) &&
            HasBoundsDrift(auraRect, islandRect))
        {
            SyncPositionAndZOrder();
        }

        long nowMs = Environment.TickCount64;
        if (nowMs < _transitionSuppressUntilMs)
        {
            _visualFade = 0.0;
        }
        else if (_visualFade < 1.0)
        {
            _visualFade = Math.Min(1.0, _visualFade + (dtSec * 5.0));
        }

        double attackRate = _targetPulse > _smoothPulse ? 18.0 : 9.0;
        _smoothPulse += (_targetPulse - _smoothPulse) * Math.Clamp(dtSec * attackRate, 0.08, 1.0);
        _smoothBass += (_targetBass - _smoothBass) * Math.Clamp(dtSec * 12.0, 0.08, 1.0);

        bool beatMode = _isPlaying && _musicBeatAuraEnabled;
        double spinSpeed = beatMode ? 65.0 : (_musicAppDetected ? 68.0 : 46.0);
        _rgbPhase = (_rgbPhase + dtSec * (beatMode ? 1.25 : 0.90)) % (Math.PI * 2.0);
        _geminiCycle = (_geminiCycle + dtSec * (_musicAppDetected ? 0.19 : 0.13)) % 1.0;
        _gradientRotate.Angle = (_gradientRotate.Angle + dtSec * spinSpeed) % 360.0;

        double expandDip;
        double ambientExtraDip = 2.5;
        if (beatMode)
        {
            double scaleBias = _isExpanded ? 0.65 : 1.0;
            expandDip = (1.5 + (_smoothPulse * 4.5) + (_smoothBass * 2.0)) * scaleBias;
            _glowBlur.Radius = 15.0 + (_smoothPulse * 18.0);
            _ambientBlur.Radius = 25.0 + (_smoothPulse * 22.0);
            _silhouetteGlow.StrokeThickness = 5.5 + (_smoothPulse * 3.5);
            _ambientHalo.StrokeThickness = 11.0 + (_smoothPulse * 6.0);

            UpdateBrushColors(_ambientBrush, _primaryColor, _secondaryColor, _primaryColor, _secondaryColor);
            UpdateBrushColors(_silhouetteBrush, _primaryColor, _secondaryColor, _primaryColor, _secondaryColor);

            double pulseOpacity = Math.Clamp((0.46 + (_smoothPulse * 0.48) + (_targetEnergy * 0.08)) * (_isExpanded ? 0.80 : 1.0), 0.30, 0.94);
            _silhouetteGlow.Opacity = pulseOpacity;
            _ambientHalo.Opacity = pulseOpacity * 0.56;
        }
        else if (_isPlaying && _ambientGlow)
        {
            expandDip = 1.5;
            _glowBlur.Radius = 16.0;
            _ambientBlur.Radius = 26.0;
            _silhouetteGlow.StrokeThickness = 5.5;
            _ambientHalo.StrokeThickness = 11.0;
            UpdateBrushColors(_ambientBrush, _primaryColor, _secondaryColor, _primaryColor, _secondaryColor);
            UpdateBrushColors(_silhouetteBrush, _primaryColor, _secondaryColor, _primaryColor, _secondaryColor);
            _silhouetteGlow.Opacity = 0.54;
            _ambientHalo.Opacity = 0.30;
        }
        else
        {
            // Hollow outer-only Gemini palette aura rotating smoothly when hovered or active.
            double breathe = 0.88 + (0.12 * Math.Sin(_rgbPhase * 1.4));
            var rgb = ComputeRgbHaloMetrics(_musicAppDetected);
            expandDip = rgb.ExpandDip;
            ambientExtraDip = rgb.AmbientExtraDip;
            _glowBlur.Radius = rgb.GlowBlurRadius;
            _ambientBlur.Radius = rgb.AmbientBlurRadius;
            _silhouetteGlow.StrokeThickness = rgb.SilhouetteStrokeThickness;
            _ambientHalo.StrokeThickness = rgb.AmbientStrokeThickness;

            WpfColor c0 = SampleGeminiPalette(_geminiCycle);
            WpfColor c1 = SampleGeminiPalette(_geminiCycle + 0.25);
            WpfColor c2 = SampleGeminiPalette(_geminiCycle + 0.50);
            WpfColor c3 = SampleGeminiPalette(_geminiCycle + 0.75);

            UpdateBrushColors(_ambientBrush, c0, c1, c2, c3);
            UpdateBrushColors(_silhouetteBrush, c0, c1, c2, c3);

            _silhouetteGlow.Opacity = (_musicAppDetected ? 0.84 : 0.66) * breathe;
            _ambientHalo.Opacity = (_musicAppDetected ? 0.42 : 0.30) * breathe;
        }

        EnsureGeometries(rect, _isNotch, Math.Round(expandDip, 1), Math.Round(ambientExtraDip, 1));
        double effectiveOpacity = IsIdleFaded
            ? Math.Max(_idleOpacity, _musicAppDetected ? 0.52 : 0.35)
            : _targetOpacity;
        _rootCanvas.Opacity = effectiveOpacity * _visualFade;
    }

    private void EnsureOuterClip(double canvasW, double canvasH, HitRectDip rect, bool isNotch)
    {
        if (_cachedClipRect == rect &&
            _cachedClipIsNotch == isNotch &&
            Math.Abs(_cachedCanvasW - canvasW) < 0.5 &&
            Math.Abs(_cachedCanvasH - canvasH) < 0.5 &&
            _cachedOuterClip is not null)
        {
            return;
        }

        _cachedClipRect = rect;
        _cachedClipIsNotch = isNotch;
        _cachedCanvasW = canvasW;
        _cachedCanvasH = canvasH;
        _cachedOuterClip = BuildOuterOnlyClipGeometry(canvasW, canvasH, rect, isNotch);
        _rootCanvas.Clip = _cachedOuterClip;
    }

    private void EnsureGeometries(HitRectDip rect, bool isNotch, double expandDip, double ambientExtraDip = 2.5)
    {
        if (_cachedGeomRect == rect &&
            _cachedGeomIsNotch == isNotch &&
            Math.Abs(_cachedGeomExpand - expandDip) < 0.05 &&
            Math.Abs(_cachedAmbientExtra - ambientExtraDip) < 0.05 &&
            _cachedPrimaryGeometry is not null &&
            _cachedAmbientGeometry is not null)
        {
            return;
        }

        _cachedGeomRect = rect;
        _cachedGeomIsNotch = isNotch;
        _cachedGeomExpand = expandDip;
        _cachedAmbientExtra = ambientExtraDip;
        _cachedPrimaryGeometry = BuildSilhouetteGeometry(rect, isNotch, expandDip);
        _cachedAmbientGeometry = BuildSilhouetteGeometry(rect, isNotch, expandDip + ambientExtraDip);

        _silhouetteGlow.Data = _cachedPrimaryGeometry;
        _ambientHalo.Data = _cachedAmbientGeometry;
    }

    private static LinearGradientBrush CreateReusableGradientBrush(RotateTransform rotate)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new WpfPoint(0, 0),
            EndPoint = new WpfPoint(1, 1),
            RelativeTransform = rotate,
        };
        brush.GradientStops.Add(new GradientStop(Colors.Transparent, 0.0));
        brush.GradientStops.Add(new GradientStop(Colors.Transparent, 0.33));
        brush.GradientStops.Add(new GradientStop(Colors.Transparent, 0.66));
        brush.GradientStops.Add(new GradientStop(Colors.Transparent, 1.0));
        return brush;
    }

    private static void UpdateBrushColors(LinearGradientBrush brush, WpfColor c0, WpfColor c1, WpfColor c2, WpfColor c3)
    {
        brush.GradientStops[0].Color = c0;
        brush.GradientStops[1].Color = c1;
        brush.GradientStops[2].Color = c2;
        brush.GradientStops[3].Color = c3;
    }

    private void SyncPositionAndZOrder(bool? desiredVisible = null)
    {
        if (_hwnd == 0)
        {
            return;
        }

        if (desiredVisible == false)
        {
            _ = Win32Interop.SetWindowPos(
                _hwnd,
                0,
                0,
                0,
                0,
                0,
                Win32Interop.SWP_NOMOVE |
                Win32Interop.SWP_NOSIZE |
                Win32Interop.SWP_NOZORDER |
                Win32Interop.SWP_NOACTIVATE |
                Win32Interop.SWP_HIDEWINDOW);
            _isWin32Shown = false;
            return;
        }

        Win32Interop.RECT? liveRect = _islandHwnd != 0 && Win32Interop.GetWindowRect(_islandHwnd, out Win32Interop.RECT r)
            ? r
            : null;
        if (!TryResolveAnchorBoundsPx(liveRect, _lastBoundsPx, out Win32Interop.RECT bounds))
        {
            return;
        }

        _lastBoundsPx = bounds;

        uint flags = Win32Interop.SWP_NOACTIVATE;
        if (desiredVisible == true)
        {
            flags |= Win32Interop.SWP_SHOWWINDOW;
            _isWin32Shown = true;
        }

        nint insertAfter = _islandHwnd != 0 ? _islandHwnd : Win32Interop.HWND_TOPMOST;
        _ = Win32Interop.SetWindowPos(
            _hwnd,
            insertAfter,
            bounds.Left,
            bounds.Top,
            bounds.Width,
            bounds.Height,
            flags);
    }

    private static WpfColor ParseHexColor(string? hex, WpfColor fallback)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return fallback;
        }

        string s = hex.Trim();
        if (s.StartsWith('#') && s.Length == 7 &&
            byte.TryParse(s.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) &&
            byte.TryParse(s.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) &&
            byte.TryParse(s.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
        {
            return WpfColor.FromRgb(r, g, b);
        }

        return fallback;
    }
}
