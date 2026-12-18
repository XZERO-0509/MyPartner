using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using MyPartner.Core.Island;
using MyPartner.Host.Interop;
using MyPartner.Host.Services;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfEllipse = System.Windows.Shapes.Ellipse;

namespace MyPartner.Host.Windows;

/// <summary>
/// Permanently click-through (<c>WS_EX_TRANSPARENT | WS_EX_NOACTIVATE</c>) transparent WPF window
/// positioned immediately behind <see cref="IslandWindow"/> to render unclipped outer beat-reactive
/// album-art auras and subtle RGB halos around the Dynamic Island without interrupting hit-testing.
/// </summary>
internal sealed class IslandAuraWindow : Window
{
    private readonly Canvas _rootCanvas;
    private readonly WpfEllipse _leftLobe;
    private readonly WpfEllipse _rightLobe;
    private readonly WpfEllipse _centerBloom;
    private readonly RadialGradientBrush _leftBrush;
    private readonly RadialGradientBrush _rightBrush;
    private readonly RadialGradientBrush _centerBrush;
    private readonly DispatcherTimer _renderTimer;

    private nint _hwnd;
    private nint _islandHwnd;
    private Win32Interop.RECT _lastBoundsPx;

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
            ClipToBounds = true,
            Opacity = 0,
        };

        _leftLobe = new WpfEllipse { IsHitTestVisible = false };
        _rightLobe = new WpfEllipse { IsHitTestVisible = false };
        _centerBloom = new WpfEllipse { IsHitTestVisible = false };

        _leftBrush = CreateReusableRadialBrush();
        _rightBrush = CreateReusableRadialBrush();
        _centerBrush = CreateReusableRadialBrush();
        _leftLobe.Fill = _leftBrush;
        _rightLobe.Fill = _rightBrush;
        _centerBloom.Fill = _centerBrush;

        _rootCanvas.Children.Add(_centerBloom);
        _rootCanvas.Children.Add(_leftLobe);
        _rootCanvas.Children.Add(_rightLobe);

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

        if (HwndSource.FromHwnd(_hwnd)?.CompositionTarget is { } target)
        {
            target.BackgroundColor = Colors.Transparent;
        }

        var margins = new Win32Interop.MARGINS(-1);
        _ = Win32Interop.DwmExtendFrameIntoClientArea(_hwnd, ref margins);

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

    public void SyncMonitorBounds(Win32Interop.RECT boundsPx, nint islandHwnd)
    {
        _lastBoundsPx = boundsPx;
        _islandHwnd = islandHwnd;
        ApplyBoundsAndZOrder();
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
            ? Math.Max(idleOpacity, 0.32)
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

        // Smooth envelope interpolation for liquid beat motion.
        double attackRate = _targetPulse > _smoothPulse ? 18.0 : 9.0;
        _smoothPulse += (_targetPulse - _smoothPulse) * Math.Clamp(dtSec * attackRate, 0.08, 1.0);
        _smoothBass += (_targetBass - _smoothBass) * Math.Clamp(dtSec * 12.0, 0.08, 1.0);

        bool beatMode = _isPlaying && _musicBeatAuraEnabled;
        double spinSpeed = beatMode ? 1.15 : (_musicAppDetected ? 0.92 : 0.62);
        _rgbPhase = (_rgbPhase + dtSec * spinSpeed) % (Math.PI * 2.0);
        _rgbHueDeg = (_rgbHueDeg + dtSec * (_musicAppDetected ? 48.0 : 34.0)) % 360.0;

        double earPad = _isNotch ? Math.Max(0, rect.NotchEarDip * 0.4) : 0;
        double cx = rect.X + (rect.Width * 0.5);
        double cy = rect.Y + (rect.Height * (_isNotch ? 0.58 : 0.5));

        if (beatMode)
        {
            double scaleBias = _isExpanded ? 0.72 : 1.0;
            double spread = (24.0 + (_smoothPulse * 24.0) + (_smoothBass * 10.0)) * scaleBias;
            double verticalSpread = (16.0 + (_smoothPulse * 18.0)) * scaleBias;
            double totalW = rect.Width + (spread * 2.0) + earPad;
            double totalH = rect.Height + (verticalSpread * 2.0);

            double c1Alpha = Math.Clamp((0.26 + (_smoothPulse * 0.44) + (_targetEnergy * 0.12)) * (_isExpanded ? 0.85 : 1.0), 0.16, 0.80);
            double c2Alpha = Math.Clamp((0.22 + (_smoothBass * 0.36) + (_smoothPulse * 0.18)) * (_isExpanded ? 0.85 : 1.0), 0.12, 0.70);
            double driftX = Math.Cos(_rgbPhase) * Math.Min(36.0, rect.Width * 0.22);

            PositionRadialEllipse(_leftLobe, _leftBrush, cx - (rect.Width * 0.22) + driftX, cy, totalW * 0.74, totalH * 1.18, _primaryColor, c1Alpha);
            PositionRadialEllipse(_rightLobe, _rightBrush, cx + (rect.Width * 0.22) - driftX, cy, totalW * 0.74, totalH * 1.18, _secondaryColor, c2Alpha);
            PositionRadialEllipse(_centerBloom, _centerBrush, cx, cy, totalW * 0.98, totalH * 1.06, BlendColors(_primaryColor, _secondaryColor, 0.5), c1Alpha * 0.52);
        }
        else if (_isPlaying && _ambientGlow)
        {
            double totalW = rect.Width + 40.0 + earPad;
            double totalH = rect.Height + 28.0;
            PositionRadialEllipse(_leftLobe, _leftBrush, cx - (rect.Width * 0.16), cy, totalW * 0.68, totalH, _primaryColor, 0.26);
            PositionRadialEllipse(_rightLobe, _rightBrush, cx + (rect.Width * 0.16), cy, totalW * 0.68, totalH, _secondaryColor, 0.20);
            PositionRadialEllipse(_centerBloom, _centerBrush, cx, cy, totalW * 0.85, totalH * 0.9, _primaryColor, 0.16);
        }
        else
        {
            // Soft, luminous diffused RGB glow continuously rotating and fading through colors.
            double breathe = 0.90 + 0.10 * Math.Sin(_rgbPhase * 1.3);
            double baseStrength = (_musicAppDetected ? 0.56 : 0.38) * breathe;
            double spread = _musicAppDetected ? 34.0 : 26.0;
            double totalW = rect.Width + (spread * 2.0) + earPad;
            double totalH = rect.Height + (spread * 1.5);

            double orbX = Math.Cos(_rgbPhase) * Math.Max(24.0, rect.Width * 0.26);
            double orbY = Math.Sin(_rgbPhase) * 4.5;

            WpfColor orb1 = HslToRgb(_rgbHueDeg, 0.88, 0.72);
            WpfColor orb2 = HslToRgb((_rgbHueDeg + 115.0) % 360.0, 0.86, 0.70);
            WpfColor orb3 = HslToRgb((_rgbHueDeg + 230.0) % 360.0, 0.84, 0.72);

            PositionRadialEllipse(_leftLobe, _leftBrush, cx - orbX, cy + orbY, totalW * 0.68, totalH * 1.05, orb1, baseStrength);
            PositionRadialEllipse(_rightLobe, _rightBrush, cx + orbX, cy - orbY, totalW * 0.68, totalH * 1.05, orb2, baseStrength * 0.95);
            PositionRadialEllipse(_centerBloom, _centerBrush, cx, cy, totalW * 0.94, totalH * 0.96, orb3, baseStrength * 0.52);
        }

        _rootCanvas.Opacity = _targetOpacity;
    }

    private static RadialGradientBrush CreateReusableRadialBrush()
    {
        var brush = new RadialGradientBrush
        {
            GradientOrigin = new System.Windows.Point(0.5, 0.5),
            Center = new System.Windows.Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5,
        };
        brush.GradientStops.Add(new GradientStop(Colors.Transparent, 0.0));
        brush.GradientStops.Add(new GradientStop(Colors.Transparent, 0.28));
        brush.GradientStops.Add(new GradientStop(Colors.Transparent, 0.60));
        brush.GradientStops.Add(new GradientStop(Colors.Transparent, 1.0));
        return brush;
    }

    private static void PositionRadialEllipse(
        WpfEllipse ellipse,
        RadialGradientBrush brush,
        double centerX,
        double centerY,
        double width,
        double height,
        WpfColor color,
        double peakAlpha)
    {
        double w = Math.Max(8, width);
        double h = Math.Max(8, height);
        ellipse.Width = w;
        ellipse.Height = h;
        Canvas.SetLeft(ellipse, centerX - (w * 0.5));
        Canvas.SetTop(ellipse, Math.Max(-h * 0.42, centerY - (h * 0.5)));

        byte a0 = (byte)Math.Clamp((int)Math.Round(peakAlpha * 255), 0, 255);
        byte a1 = (byte)Math.Clamp((int)Math.Round(peakAlpha * 158), 0, 255);
        byte a2 = (byte)Math.Clamp((int)Math.Round(peakAlpha * 51), 0, 255);

        brush.GradientStops[0].Color = WpfColor.FromArgb(a0, color.R, color.G, color.B);
        brush.GradientStops[1].Color = WpfColor.FromArgb(a1, color.R, color.G, color.B);
        brush.GradientStops[2].Color = WpfColor.FromArgb(a2, color.R, color.G, color.B);
        brush.GradientStops[3].Color = WpfColor.FromArgb(0, color.R, color.G, color.B);
    }

    private void ApplyBoundsAndZOrder()
    {
        if (_hwnd == 0 || _lastBoundsPx.Width <= 0 || _lastBoundsPx.Height <= 0)
        {
            return;
        }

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

    private static WpfColor BlendColors(WpfColor a, WpfColor b, double t)
    {
        double k = Math.Clamp(t, 0.0, 1.0);
        return WpfColor.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * k),
            (byte)Math.Round(a.G + (b.G - a.G) * k),
            (byte)Math.Round(a.B + (b.B - a.B) * k));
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
