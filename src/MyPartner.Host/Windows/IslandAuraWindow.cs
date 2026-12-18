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
/// positioned immediately behind <see cref="IslandWindow"/> to render unclipped outer Gaussian
/// backlit RGB halos and beat-reactive album-art glows matching the Pill or Notch contour.
/// </summary>
internal sealed class IslandAuraWindow : Window
{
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

    private HitRectDip? _primaryRect;
    private bool _isHidden;
    private bool _isExpanded;
    private bool _isNotch;
    private bool _isIdle = true;
    private bool _isPlaying;
    private bool _musicAppDetected;
    private bool _musicBeatAuraEnabled = true;
    private bool _ambientGlow = true;
    private string _rgbHaloMode = "idleAndMusic";
    private double _targetOpacity = 1.0;

    private WpfColor _primaryColor = WpfColor.FromRgb(56, 189, 248);
    private WpfColor _secondaryColor = WpfColor.FromRgb(167, 139, 250);

    private double _targetEnergy;
    private double _targetBass;
    private double _targetPulse;
    private double _smoothPulse;
    private double _smoothBass;
    private double _rgbPhase;
    private double _rgbHueDeg = 195.0;
    private long _lastTickMs;

    private HitRectDip? _cachedGeomRect;
    private bool _cachedGeomIsNotch;
    private double _cachedGeomExpand = double.NaN;
    private WpfGeometry? _cachedAmbientGeometry;
    private WpfGeometry? _cachedPrimaryGeometry;

    public IslandAuraWindow()
    {
        Title = "MyPartner Island Aura";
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
            Radius = 26,
            KernelType = KernelType.Gaussian,
            RenderingBias = RenderingBias.Performance,
        };
        _glowBlur = new BlurEffect
        {
            Radius = 16,
            KernelType = KernelType.Gaussian,
            RenderingBias = RenderingBias.Performance,
        };

        _ambientHalo = new WpfPath
        {
            IsHitTestVisible = false,
            Fill = _ambientBrush,
            Effect = _ambientBlur,
            Opacity = 0,
        };
        _silhouetteGlow = new WpfPath
        {
            IsHitTestVisible = false,
            Fill = _silhouetteBrush,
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

        if (_lastBoundsPx.Width > 0 && _lastBoundsPx.Height > 0)
        {
            ApplyBoundsAndZOrder();
        }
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
        _islandHwnd = islandHwnd;
        if (double.IsFinite(dpiScale) && dpiScale > 0)
        {
            _lastDpiScale = dpiScale;
        }

        ApplyBoundsAndZOrder();
    }

    public void EnsureBehindIsland(nint islandHwnd)
    {
        if (islandHwnd != 0)
        {
            _islandHwnd = islandHwnd;
        }

        if (_hwnd == 0 || _islandHwnd == 0)
        {
            return;
        }

        _ = Win32Interop.SetWindowPos(
            _hwnd,
            _islandHwnd,
            0,
            0,
            0,
            0,
            Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE);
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

        _primaryRect = primary;
        _isExpanded = primary is not null && primary.Height >= 110;
        bool likelyIdle = primary is not null && !_isExpanded && primary.Width <= 240 && primary.Height <= 50;
        _isIdle = likelyIdle && !_isPlaying;
        _isNotch = primary?.FlatTop ?? _isNotch;

        if (_isNotch)
        {
            _rootCanvas.Clip = new RectangleGeometry(new Rect(0, 0, Math.Max(Width, 540), Math.Max(Height, 520)));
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
        _isHidden = isManuallyHidden || isFullscreenHidden;

        double activeOpacity = Math.Clamp(settings.ActiveOpacityPercent / 100.0, 0.2, 1.0);
        double idleOpacity = Math.Clamp(settings.IdleOpacityPercent / 100.0, 0.05, 1.0);
        _targetOpacity = _isIdle && !_musicAppDetected && settings.IdleFadeEnabled
            ? Math.Max(idleOpacity, 0.40)
            : activeOpacity;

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
        _primaryColor = ParseHexColor(payload.AccentColor, WpfColor.FromRgb(56, 189, 248));
        _secondaryColor = ParseHexColor(payload.SecondaryAccentColor, ShiftHue(_primaryColor, 38));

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
        bool isExpanded = false)
    {
        if (isExpanded)
        {
            return false;
        }

        return rgbHaloMode switch
        {
            "always" => true,
            "idleAndMusic" => isIdle || musicAppDetected,
            "musicOnly" => musicAppDetected,
            _ => false,
        };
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

        return ShouldRenderRgbHalo(_rgbHaloMode, _isIdle, _musicAppDetected, _isExpanded);
    }

    private void RefreshAnimationLoopState()
    {
        if (!IsEffectivelyVisible())
        {
            _renderTimer.Stop();
            _rootCanvas.Opacity = 0;
            _ambientHalo.Opacity = 0;
            _silhouetteGlow.Opacity = 0;
            return;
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

        double attackRate = _targetPulse > _smoothPulse ? 18.0 : 9.0;
        _smoothPulse += (_targetPulse - _smoothPulse) * Math.Clamp(dtSec * attackRate, 0.08, 1.0);
        _smoothBass += (_targetBass - _smoothBass) * Math.Clamp(dtSec * 12.0, 0.08, 1.0);

        bool beatMode = _isPlaying && _musicBeatAuraEnabled;
        double spinSpeed = beatMode ? 65.0 : (_musicAppDetected ? 64.0 : 42.0);
        _rgbPhase = (_rgbPhase + dtSec * (beatMode ? 1.25 : 0.85)) % (Math.PI * 2.0);
        _rgbHueDeg = (_rgbHueDeg + dtSec * (_musicAppDetected ? 54.0 : 38.0)) % 360.0;
        _gradientRotate.Angle = (_gradientRotate.Angle + dtSec * spinSpeed) % 360.0;

        double expandDip;
        if (beatMode)
        {
            double scaleBias = _isExpanded ? 0.65 : 1.0;
            expandDip = (2.5 + (_smoothPulse * 5.5) + (_smoothBass * 2.5)) * scaleBias;
            _glowBlur.Radius = 15.0 + (_smoothPulse * 18.0);
            _ambientBlur.Radius = 26.0 + (_smoothPulse * 24.0);

            UpdateBrushColors(_ambientBrush, _primaryColor, _secondaryColor, _primaryColor, _secondaryColor);
            UpdateBrushColors(_silhouetteBrush, _primaryColor, _secondaryColor, _primaryColor, _secondaryColor);

            double pulseOpacity = Math.Clamp((0.46 + (_smoothPulse * 0.48) + (_targetEnergy * 0.08)) * (_isExpanded ? 0.82 : 1.0), 0.32, 0.94);
            _silhouetteGlow.Opacity = pulseOpacity;
            _ambientHalo.Opacity = pulseOpacity * 0.56;
        }
        else if (_isPlaying && _ambientGlow)
        {
            expandDip = 3.0;
            _glowBlur.Radius = 18.0;
            _ambientBlur.Radius = 28.0;
            UpdateBrushColors(_ambientBrush, _primaryColor, _secondaryColor, _primaryColor, _secondaryColor);
            UpdateBrushColors(_silhouetteBrush, _primaryColor, _secondaryColor, _primaryColor, _secondaryColor);
            _silhouetteGlow.Opacity = 0.56;
            _ambientHalo.Opacity = 0.32;
        }
        else
        {
            // Soft Gaussian backlit RGB glow cycling continuously through colors around the Island.
            double breathe = 0.88 + 0.12 * Math.Sin(_rgbPhase * 1.4);
            expandDip = _musicAppDetected ? 3.5 : 2.5;
            _glowBlur.Radius = _musicAppDetected ? 20.0 : 16.0;
            _ambientBlur.Radius = _musicAppDetected ? 30.0 : 24.0;

            WpfColor c0 = HslToRgb(_rgbHueDeg, 0.92, 0.68);
            WpfColor c1 = HslToRgb((_rgbHueDeg + 90.0) % 360.0, 0.90, 0.68);
            WpfColor c2 = HslToRgb((_rgbHueDeg + 180.0) % 360.0, 0.90, 0.68);
            WpfColor c3 = HslToRgb((_rgbHueDeg + 270.0) % 360.0, 0.92, 0.68);

            UpdateBrushColors(_ambientBrush, c0, c1, c2, c3);
            UpdateBrushColors(_silhouetteBrush, c0, c1, c2, c3);

            _silhouetteGlow.Opacity = (_musicAppDetected ? 0.82 : 0.62) * breathe;
            _ambientHalo.Opacity = (_musicAppDetected ? 0.45 : 0.30) * breathe;
        }

        EnsureGeometries(rect, _isNotch, Math.Round(expandDip, 1));
        _rootCanvas.Opacity = _targetOpacity;
    }

    private void EnsureGeometries(HitRectDip rect, bool isNotch, double expandDip)
    {
        if (_cachedGeomRect == rect &&
            _cachedGeomIsNotch == isNotch &&
            Math.Abs(_cachedGeomExpand - expandDip) < 0.05 &&
            _cachedPrimaryGeometry is not null &&
            _cachedAmbientGeometry is not null)
        {
            return;
        }

        _cachedGeomRect = rect;
        _cachedGeomIsNotch = isNotch;
        _cachedGeomExpand = expandDip;
        _cachedPrimaryGeometry = BuildSilhouetteGeometry(rect, isNotch, expandDip);
        _cachedAmbientGeometry = BuildSilhouetteGeometry(rect, isNotch, expandDip + 4.5);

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

    private void ApplyBoundsAndZOrder()
    {
        if (_hwnd == 0 || _lastBoundsPx.Width <= 0 || _lastBoundsPx.Height <= 0)
        {
            return;
        }

        double safeScale = double.IsFinite(_lastDpiScale) && _lastDpiScale > 0 ? _lastDpiScale : 1.0;
        Left = _lastBoundsPx.Left / safeScale;
        Top = _lastBoundsPx.Top / safeScale;
        Width = _lastBoundsPx.Width / safeScale;
        Height = _lastBoundsPx.Height / safeScale;

        nint insertAfter = _islandHwnd != 0 ? _islandHwnd : Win32Interop.HWND_TOPMOST;
        _ = Win32Interop.SetWindowPos(
            _hwnd,
            insertAfter,
            _lastBoundsPx.Left,
            _lastBoundsPx.Top,
            _lastBoundsPx.Width,
            _lastBoundsPx.Height,
            Win32Interop.SWP_NOACTIVATE);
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

    private static WpfColor ShiftHue(WpfColor c, double degrees)
    {
        double r = c.R / 255.0;
        double g = c.G / 255.0;
        double b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;
        double l = (max + min) / 2.0;
        double s = delta == 0 ? 0.65 : delta / (1 - Math.Abs(2 * l - 1));
        double h = 0;
        if (delta > 0)
        {
            if (max == r) h = 60 * (((g - b) / delta) % 6);
            else if (max == g) h = 60 * (((b - r) / delta) + 2);
            else h = 60 * (((r - g) / delta) + 4);
        }

        h = ((h + degrees) % 360 + 360) % 360;
        return HslToRgb(h, Math.Clamp(s, 0.45, 0.92), Math.Clamp(l, 0.35, 0.68));
    }

    private static WpfColor HslToRgb(double hueDeg, double sat, double light)
    {
        double h = ((hueDeg % 360.0) + 360.0) % 360.0;
        double s = Math.Clamp(sat, 0.0, 1.0);
        double l = Math.Clamp(light, 0.0, 1.0);
        double cVal = (1.0 - Math.Abs((2.0 * l) - 1.0)) * s;
        double x = cVal * (1.0 - Math.Abs(((h / 60.0) % 2.0) - 1.0));
        double m = l - (cVal / 2.0);

        (double rp, double gp, double bp) = h switch
        {
            < 60 => (cVal, x, 0.0),
            < 120 => (x, cVal, 0.0),
            < 180 => (0.0, cVal, x),
            < 240 => (0.0, x, cVal),
            < 300 => (x, 0.0, cVal),
            _ => (cVal, 0.0, x),
        };

        return WpfColor.FromRgb(
            (byte)Math.Clamp((int)Math.Round((rp + m) * 255), 0, 255),
            (byte)Math.Clamp((int)Math.Round((gp + m) * 255), 0, 255),
            (byte)Math.Clamp((int)Math.Round((bp + m) * 255), 0, 255));
    }
}
