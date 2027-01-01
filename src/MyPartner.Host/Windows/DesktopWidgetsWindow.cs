using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using MyPartner.Core.Weather;
using MyPartner.Host.Interop;
using MyPartner.Host.Services;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfFontFamily = System.Windows.Media.FontFamily;
using WpfPoint = System.Windows.Point;
using WpfRectangle = System.Windows.Shapes.Rectangle;

namespace MyPartner.Host.Windows;

/// <summary>
/// Pure native WPF desktop widgets layer (zero WebView2/Chromium overhead).
/// Drapeo-inspired frosted glass cards (`CornerRadius=22`) with diagonal sheen,
/// greeting + digital time + live vector analog clock, rounded-square album art +
/// waveform bars music card, and custom pill-rounded system stat meters.
/// Anchored strictly at <c>HWND_BOTTOM</c> behind normal application windows, 100% click-through
/// while locked, and draggable inside the monitor work area when Edit Mode is enabled.
/// </summary>
internal sealed class DesktopWidgetsWindow : Window
{
    private readonly record struct WidgetPosition(double Left, double Top);

    private sealed record WidgetPalette(
        WpfColor CardFillTop,
        WpfColor CardFillBottom,
        WpfColor CardBorder,
        WpfColor TextPrimary,
        WpfColor TextSecondary,
        WpfColor Accent,
        WpfColor BarTrack,
        WpfFontFamily ClockFont);

    private sealed record PersistedLayout(
        WidgetPosition? Clock,
        WidgetPosition? Music,
        WidgetPosition? Stats);

    private sealed record PillMeter(Border Track, Border Fill, TextBlock ValueText);

    private const double MeterTrackWidth = 128.0;

    private readonly Canvas _canvas;
    private readonly Border _editBanner;
    private readonly Border _clockCard;
    private readonly Border _musicCard;
    private readonly Border _statsCard;

    // Clock & Analog Dial
    private readonly TextBlock _clockGreetingText;
    private readonly TextBlock _clockTimeText;
    private readonly TextBlock _clockDateText;
    private readonly Ellipse _analogDialRing;
    private readonly Line _hourHand;
    private readonly Line _minuteHand;
    private readonly Line _secondHand;
    private readonly RotateTransform _hourRotate;
    private readonly RotateTransform _minuteRotate;
    private readonly RotateTransform _secondRotate;
    private readonly Ellipse _analogCenterDot;
    private readonly WpfRectangle[] _dialTicks;

    // Music Card (rounded-square cover + 10-bar waveform visual)
    private readonly Border _musicArtFrame;
    private readonly System.Windows.Controls.Image _musicArtImage;
    private readonly TextBlock _musicArtFallbackText;
    private readonly TextBlock _musicTitleText;
    private readonly TextBlock _musicArtistText;
    private readonly TextBlock _musicStatusText;
    private readonly WpfRectangle[] _musicWaveformBars;

    // Weather & Pill-Rounded System Meters
    private readonly TextBlock _weatherTempText;
    private readonly TextBlock _weatherCondText;
    private readonly PillMeter _cpuMeter;
    private readonly PillMeter _ramMeter;
    private readonly PillMeter _batteryMeter;

    private readonly DispatcherTimer _clockTimer;
    private readonly Action<string> _onLayoutChanged;
    private readonly Action _onRequestLock;

    private nint _hwnd;
    private bool _locked = true;
    private bool _fullscreenPaused;
    private bool _isPlaying;
    private bool _isClosingFast;
    private double _workDipW = 1280;
    private double _workDipH = 720;
    private string _weatherUnit = "C";
    private string _lastAppliedLayoutJson = string.Empty;

    private FrameworkElement? _dragTarget;
    private WpfPoint _dragOffset;

    public DesktopWidgetsWindow(Action<string> onLayoutChanged, Action onRequestLock)
    {
        _onLayoutChanged = onLayoutChanged ?? throw new ArgumentNullException(nameof(onLayoutChanged));
        _onRequestLock = onRequestLock ?? throw new ArgumentNullException(nameof(onRequestLock));

        Title = "MyPartner Desktop Widgets";
        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = false;
        Focusable = false;
        Background = WpfBrushes.Transparent;
        Left = -32000;
        Top = -32000;
        Width = 640;
        Height = 400;

        _canvas = new Canvas
        {
            Background = WpfBrushes.Transparent,
            ClipToBounds = true,
        };

        // Edit Mode banner (visible only while unlocked)
        var lockButton = new System.Windows.Controls.Button
        {
            Content = "Lock Widgets",
            Padding = new Thickness(12, 4, 12, 4),
            Margin = new Thickness(12, 0, 0, 0),
            Cursor = System.Windows.Input.Cursors.Hand,
            Background = new SolidColorBrush(WpfColor.FromRgb(0x0A, 0x84, 0xFF)),
            Foreground = WpfBrushes.White,
            BorderThickness = new Thickness(0),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
        };
        lockButton.Click += (_, _) => _onRequestLock();

        var bannerPanel = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        bannerPanel.Children.Add(new TextBlock
        {
            Text = "Edit Mode — Drag widgets to reposition",
            Foreground = WpfBrushes.White,
            FontSize = 12,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center,
        });
        bannerPanel.Children.Add(lockButton);

        _editBanner = new Border
        {
            Child = bannerPanel,
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(16, 8, 10, 8),
            Background = new SolidColorBrush(WpfColor.FromArgb(220, 18, 22, 32)),
            BorderBrush = new SolidColorBrush(WpfColor.FromArgb(120, 56, 189, 248)),
            BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed,
        };
        _canvas.Children.Add(_editBanner);

        // 1. Drapeo Greeting + Digital Time + Vector Analog Clock Widget
        _clockGreetingText = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(1, 0, 0, 2),
        };
        _clockTimeText = new TextBlock
        {
            FontSize = 44,
            FontWeight = FontWeights.Light,
            LineHeight = 46,
        };
        _clockDateText = new TextBlock
        {
            FontSize = 11.5,
            Margin = new Thickness(2, 3, 0, 0),
        };

        var clockTextStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        clockTextStack.Children.Add(_clockGreetingText);
        clockTextStack.Children.Add(_clockTimeText);
        clockTextStack.Children.Add(_clockDateText);

        // Vector Analog Clock Dial (66×66)
        const double dialSize = 66.0;
        const double center = dialSize / 2.0;
        var dialCanvas = new Canvas { Width = dialSize, Height = dialSize };

        _analogDialRing = new Ellipse
        {
            Width = dialSize,
            Height = dialSize,
            StrokeThickness = 1,
            Fill = new SolidColorBrush(WpfColor.FromArgb(30, 255, 255, 255)),
        };
        dialCanvas.Children.Add(_analogDialRing);

        _dialTicks = new WpfRectangle[12];
        for (int i = 0; i < 12; i++)
        {
            bool major = i % 3 == 0;
            var tick = new WpfRectangle
            {
                Width = major ? 1.8 : 1.0,
                Height = major ? 5.5 : 3.2,
                RadiusX = 0.6,
                RadiusY = 0.6,
                Fill = new SolidColorBrush(WpfColor.FromArgb(major ? (byte)185 : (byte)90, 255, 255, 255)),
                RenderTransformOrigin = new WpfPoint(0.5, 0.5),
            };
            double angleRad = (i * 30.0 - 90.0) * Math.PI / 180.0;
            double r = center - 5.5;
            Canvas.SetLeft(tick, center + (Math.Cos(angleRad) * r) - (tick.Width / 2.0));
            Canvas.SetTop(tick, center + (Math.Sin(angleRad) * r) - (tick.Height / 2.0));
            tick.RenderTransform = new RotateTransform(i * 30.0);
            dialCanvas.Children.Add(tick);
            _dialTicks[i] = tick;
        }

        _hourRotate = new RotateTransform(0, center, center);
        _hourHand = new Line
        {
            X1 = center,
            Y1 = center + 3,
            X2 = center,
            Y2 = center - 16,
            StrokeThickness = 2.4,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            RenderTransform = _hourRotate,
        };
        dialCanvas.Children.Add(_hourHand);

        _minuteRotate = new RotateTransform(0, center, center);
        _minuteHand = new Line
        {
            X1 = center,
            Y1 = center + 3,
            X2 = center,
            Y2 = center - 22,
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            RenderTransform = _minuteRotate,
        };
        dialCanvas.Children.Add(_minuteHand);

        _secondRotate = new RotateTransform(0, center, center);
        _secondHand = new Line
        {
            X1 = center,
            Y1 = center + 5,
            X2 = center,
            Y2 = center - 24,
            StrokeThickness = 1.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            RenderTransform = _secondRotate,
        };
        dialCanvas.Children.Add(_secondHand);

        _analogCenterDot = new Ellipse
        {
            Width = 4.6,
            Height = 4.6,
        };
        Canvas.SetLeft(_analogCenterDot, center - 2.3);
        Canvas.SetTop(_analogCenterDot, center - 2.3);
        dialCanvas.Children.Add(_analogCenterDot);

        var clockGrid = new Grid();
        clockGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        clockGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(clockTextStack, 0);
        Grid.SetColumn(dialCanvas, 1);
        dialCanvas.VerticalAlignment = VerticalAlignment.Center;
        dialCanvas.Margin = new Thickness(12, 0, 0, 0);
        clockGrid.Children.Add(clockTextStack);
        clockGrid.Children.Add(dialCanvas);

        _clockCard = CreateWidgetBorder(clockGrid, width: 274, padding: new Thickness(18, 14, 16, 14));
        AttachDragHandlers(_clockCard);
        _canvas.Children.Add(_clockCard);

        // 2. Drapeo Rounded-Square Art + Waveform Music Widget
        _musicArtImage = new System.Windows.Controls.Image { Stretch = Stretch.UniformToFill };
        _musicArtFallbackText = new TextBlock
        {
            Text = "♪",
            FontSize = 22,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(WpfColor.FromArgb(170, 255, 255, 255)),
        };
        var artHost = new Grid();
        artHost.Children.Add(_musicArtFallbackText);
        artHost.Children.Add(_musicArtImage);

        _musicArtFrame = new Border
        {
            Width = 54,
            Height = 54,
            CornerRadius = new CornerRadius(12),
            ClipToBounds = true,
            Background = new SolidColorBrush(WpfColor.FromArgb(80, 32, 36, 48)),
            BorderBrush = new SolidColorBrush(WpfColor.FromArgb(55, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = artHost,
        };

        _musicTitleText = new TextBlock
        {
            Text = "No music playing",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _musicArtistText = new TextBlock
        {
            Text = "Start Spotify or any media app",
            FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 1.5, 0, 0),
        };
        _musicStatusText = new TextBlock
        {
            Text = "IDLE",
            FontSize = 9,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        // Subtle 10-bar horizontal waveform accent visual
        double[] wfHeights = [6, 11, 8, 14, 10, 13, 7, 11, 8, 5];
        _musicWaveformBars = new WpfRectangle[wfHeights.Length];
        var wfRow = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        for (int i = 0; i < wfHeights.Length; i++)
        {
            var bar = new WpfRectangle
            {
                Width = 2.4,
                Height = wfHeights[i],
                RadiusX = 1.2,
                RadiusY = 1.2,
                Margin = new Thickness(1.2, 0, 1.2, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.25,
            };
            _musicWaveformBars[i] = bar;
            wfRow.Children.Add(bar);
        }

        var statusRow = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            Margin = new Thickness(0, 5, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        statusRow.Children.Add(_musicStatusText);
        statusRow.Children.Add(wfRow);

        var musicTextStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        musicTextStack.Children.Add(_musicTitleText);
        musicTextStack.Children.Add(_musicArtistText);
        musicTextStack.Children.Add(statusRow);

        var musicGrid = new Grid();
        musicGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        musicGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_musicArtFrame, 0);
        Grid.SetColumn(musicTextStack, 1);
        musicGrid.Children.Add(_musicArtFrame);
        musicGrid.Children.Add(musicTextStack);

        _musicCard = CreateWidgetBorder(musicGrid, width: 274, padding: new Thickness(13, 12, 15, 12));
        AttachDragHandlers(_musicCard);
        _canvas.Children.Add(_musicCard);

        // 3. Weather & Pill-Rounded System Monitor Widget
        _weatherTempText = new TextBlock
        {
            Text = "--°",
            FontSize = 26,
            FontWeight = FontWeights.SemiBold,
        };
        _weatherCondText = new TextBlock
        {
            Text = "Weather pending",
            FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(8, 0, 0, 2),
            VerticalAlignment = VerticalAlignment.Bottom,
        };

        var weatherRow = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 10),
        };
        weatherRow.Children.Add(_weatherTempText);
        weatherRow.Children.Add(_weatherCondText);

        (_cpuMeter, StackPanel cpuRow) = CreatePillStatRow("CPU");
        (_ramMeter, StackPanel ramRow) = CreatePillStatRow("RAM");
        (_batteryMeter, StackPanel batRow) = CreatePillStatRow("BAT");

        var statsStack = new StackPanel();
        statsStack.Children.Add(weatherRow);
        statsStack.Children.Add(cpuRow);
        statsStack.Children.Add(ramRow);
        statsStack.Children.Add(batRow);

        _statsCard = CreateWidgetBorder(statsStack, width: 256, padding: new Thickness(16, 13, 16, 13));
        AttachDragHandlers(_statsCard);
        _canvas.Children.Add(_statsCard);

        Content = _canvas;

        _clockTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _clockTimer.Tick += (_, _) => UpdateClockText();

        UpdateClockText();
        ApplyThemePalette("minimalGlass", 88);

        SourceInitialized += OnSourceInitialized;
        Closed += OnWindowClosed;
    }

    public nint WindowHandle => _hwnd;

    public void PrepareFastShutdown()
    {
        _isClosingFast = true;
        _clockTimer.Stop();
    }

    public void ApplySettings(HostSettingsSnapshot settings, DisplayMonitorInfo? monitor)
    {
        ArgumentNullException.ThrowIfNull(settings);

        _weatherUnit = settings.WeatherUnit;
        _clockCard.Visibility = settings.DesktopWidgetClockEnabled ? Visibility.Visible : Visibility.Collapsed;
        _musicCard.Visibility = settings.DesktopWidgetMusicEnabled ? Visibility.Visible : Visibility.Collapsed;
        _statsCard.Visibility = settings.DesktopWidgetStatsEnabled ? Visibility.Visible : Visibility.Collapsed;

        bool prevLocked = _locked;
        _locked = settings.DesktopWidgetsLocked;
        _editBanner.Visibility = _locked ? Visibility.Collapsed : Visibility.Visible;

        if (monitor is not null)
        {
            PlaceOnMonitorWorkArea(monitor);
        }

        ApplyThemePalette(settings.DesktopWidgetTheme, settings.DesktopWidgetsOpacityPercent);

        if (!string.Equals(_lastAppliedLayoutJson, settings.DesktopWidgetsLayoutJson, StringComparison.Ordinal) ||
            double.IsNaN(Canvas.GetLeft(_clockCard)))
        {
            _lastAppliedLayoutJson = settings.DesktopWidgetsLayoutJson;
            ApplyLayoutJson(settings.DesktopWidgetsLayoutJson);
        }

        if (_hwnd != 0 && prevLocked != _locked)
        {
            ApplyWindowStyles();
            if (_locked)
            {
                SendToBottom();
            }
        }
        else if (_hwnd != 0)
        {
            ApplyWindowStyles();
        }

        UpdateClockText();
        UpdateActiveAnimationsState();
    }

    public void SetFullscreenPaused(bool paused)
    {
        _fullscreenPaused = paused;
        if (paused)
        {
            Visibility = Visibility.Hidden;
        }
        else if (!_isClosingFast)
        {
            Visibility = Visibility.Visible;
            if (_locked)
            {
                SendToBottom();
            }
        }

        UpdateActiveAnimationsState();
    }

    public void UpdateMedia(MediaStatePayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        bool stopped = string.Equals(payload.Status, "stopped", StringComparison.OrdinalIgnoreCase);
        _isPlaying = string.Equals(payload.Status, "playing", StringComparison.OrdinalIgnoreCase);

        if (stopped)
        {
            _musicTitleText.Text = "No music playing";
            _musicArtistText.Text = "Start Spotify or any media app";
            _musicStatusText.Text = "IDLE";
            _musicArtImage.Source = null;
            _musicArtFallbackText.Visibility = Visibility.Visible;
        }
        else
        {
            _musicTitleText.Text = string.IsNullOrWhiteSpace(payload.Title) ? "Unknown Track" : payload.Title;
            _musicArtistText.Text = string.IsNullOrWhiteSpace(payload.Artist) ? "Unknown Artist" : payload.Artist;
            _musicStatusText.Text = _isPlaying ? "PLAYING" : "PAUSED";
            TryApplyAlbumArt(payload.AlbumArtDataUrl);
        }

        UpdateWaveformBarsVisual();
    }

    public void UpdateWeather(WeatherSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        double temp = string.Equals(_weatherUnit, "F", StringComparison.OrdinalIgnoreCase)
            ? (snapshot.TemperatureC * 9.0 / 5.0) + 32.0
            : snapshot.TemperatureC;
        _weatherTempText.Text = $"{Math.Round(temp):0}°{_weatherUnit}";
        string city = string.IsNullOrWhiteSpace(snapshot.Location.City) ? string.Empty : $"{snapshot.Location.City} · ";
        _weatherCondText.Text = $"{city}{snapshot.ConditionLabel}";
    }

    public void UpdateSystemPulse(SystemPulsePayload pulse)
    {
        ArgumentNullException.ThrowIfNull(pulse);
        int cpu = (int)Math.Clamp(Math.Round(pulse.CpuPercent), 0, 100);
        int ram = pulse.RamTotalGb > 0
            ? (int)Math.Clamp(Math.Round((pulse.RamUsedGb / pulse.RamTotalGb) * 100.0), 0, 100)
            : 0;
        int bat = Math.Clamp(pulse.BatteryPercent, 0, 100);

        SetPillMeter(_cpuMeter, cpu, $"{cpu}%");
        SetPillMeter(_ramMeter, ram, $"{ram}%");
        SetPillMeter(_batteryMeter, bat, pulse.IsCharging ? $"{bat}% ⚡" : $"{bat}%");
    }

    private static void SetPillMeter(PillMeter meter, int percent, string label)
    {
        double clamped = Math.Clamp(percent, 0, 100) / 100.0;
        meter.Fill.Width = Math.Max(clamped > 0 ? 5.0 : 0.0, MeterTrackWidth * clamped);
        meter.ValueText.Text = label;
    }

    private void UpdateWaveformBarsVisual()
    {
        for (int i = 0; i < _musicWaveformBars.Length; i++)
        {
            bool active = _isPlaying && i < 6;
            _musicWaveformBars[i].Opacity = _isPlaying
                ? (active ? 0.92 : 0.34)
                : 0.22;
        }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (HwndSource.FromHwnd(_hwnd) is HwndSource source)
        {
            source.AddHook(WndProc);
        }

        ApplyWindowStyles();
        if (_locked)
        {
            SendToBottom();
        }
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == Win32Interop.WM_WINDOWPOSCHANGING && _locked && lParam != 0)
        {
            Win32Interop.WINDOWPOS wp = Marshal.PtrToStructure<Win32Interop.WINDOWPOS>(lParam);
            wp.hwndInsertAfter = Win32Interop.HWND_BOTTOM;
            Marshal.StructureToPtr(wp, lParam, fDeleteOld: false);
        }

        return 0;
    }

    private void ApplyWindowStyles()
    {
        if (_hwnd == 0)
        {
            return;
        }

        uint exStyle = (uint)Win32Interop.GetWindowLongPtr(_hwnd, Win32Interop.GWL_EXSTYLE).ToInt64();
        exStyle |= Win32Interop.WS_EX_TOOLWINDOW | Win32Interop.WS_EX_NOACTIVATE | Win32Interop.WS_EX_LAYERED;
        if (_locked)
        {
            exStyle |= Win32Interop.WS_EX_TRANSPARENT;
        }
        else
        {
            exStyle &= ~Win32Interop.WS_EX_TRANSPARENT;
        }

        _ = Win32Interop.SetWindowLongPtr(_hwnd, Win32Interop.GWL_EXSTYLE, new nint(exStyle));
        _ = Win32Interop.SetWindowPos(
            _hwnd,
            _locked ? Win32Interop.HWND_BOTTOM : Win32Interop.HWND_TOPMOST,
            0, 0, 0, 0,
            Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE | Win32Interop.SWP_FRAMECHANGED);
    }

    private void SendToBottom()
    {
        if (_hwnd == 0)
        {
            return;
        }

        _ = Win32Interop.SetWindowPos(
            _hwnd,
            Win32Interop.HWND_BOTTOM,
            0, 0, 0, 0,
            Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE);
    }

    private void PlaceOnMonitorWorkArea(DisplayMonitorInfo monitor)
    {
        double scale = monitor.DpiScale > 0 ? monitor.DpiScale : 1.0;
        Win32Interop.RECT work = monitor.PhysicalWorkArea;
        _workDipW = Math.Max(320, work.Width / scale);
        _workDipH = Math.Max(240, work.Height / scale);

        Left = work.Left / scale;
        Top = work.Top / scale;
        Width = _workDipW;
        Height = _workDipH;

        Canvas.SetLeft(_editBanner, Math.Max(16, (_workDipW - 320) / 2.0));
        Canvas.SetTop(_editBanner, 20);

        if (_hwnd != 0)
        {
            _ = Win32Interop.SetWindowPos(
                _hwnd,
                _locked ? Win32Interop.HWND_BOTTOM : Win32Interop.HWND_TOPMOST,
                work.Left,
                work.Top,
                work.Width,
                work.Height,
                Win32Interop.SWP_NOACTIVATE);
        }
    }

    private void ApplyLayoutJson(string? json)
    {
        double rightX = Math.Max(24, _workDipW - 304);
        WidgetPosition defClock = new(44, 68);
        WidgetPosition defMusic = new(rightX, 68);
        WidgetPosition defStats = new(rightX + 18, 178);

        PersistedLayout? parsed = null;
        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                parsed = JsonSerializer.Deserialize<PersistedLayout>(json);
            }
            catch
            {
                parsed = null;
            }
        }

        SetCardPosition(_clockCard, parsed?.Clock ?? defClock);
        SetCardPosition(_musicCard, parsed?.Music ?? defMusic);
        SetCardPosition(_statsCard, parsed?.Stats ?? defStats);
    }

    private void SetCardPosition(FrameworkElement card, WidgetPosition pos)
    {
        double maxX = Math.Max(16, _workDipW - Math.Max(160, card.Width) - 16);
        double maxY = Math.Max(16, _workDipH - 120);
        Canvas.SetLeft(card, Math.Clamp(double.IsFinite(pos.Left) ? pos.Left : 32, 12, maxX));
        Canvas.SetTop(card, Math.Clamp(double.IsFinite(pos.Top) ? pos.Top : 48, 12, maxY));
    }

    private void PersistCurrentLayout()
    {
        var layout = new PersistedLayout(
            Clock: new WidgetPosition(Math.Round(Canvas.GetLeft(_clockCard)), Math.Round(Canvas.GetTop(_clockCard))),
            Music: new WidgetPosition(Math.Round(Canvas.GetLeft(_musicCard)), Math.Round(Canvas.GetTop(_musicCard))),
            Stats: new WidgetPosition(Math.Round(Canvas.GetLeft(_statsCard)), Math.Round(Canvas.GetTop(_statsCard))));

        string json = JsonSerializer.Serialize(layout);
        _lastAppliedLayoutJson = json;
        _onLayoutChanged(json);
    }

    private void AttachDragHandlers(Border card)
    {
        card.MouseLeftButtonDown += (_, e) =>
        {
            if (_locked)
            {
                return;
            }

            _dragTarget = card;
            WpfPoint mouse = e.GetPosition(_canvas);
            _dragOffset = new WpfPoint(mouse.X - Canvas.GetLeft(card), mouse.Y - Canvas.GetTop(card));
            _ = card.CaptureMouse();
            e.Handled = true;
        };

        card.MouseMove += (_, e) =>
        {
            if (_locked || _dragTarget != card || e.LeftButton != MouseButtonState.Pressed)
            {
                return;
            }

            WpfPoint mouse = e.GetPosition(_canvas);
            SetCardPosition(card, new WidgetPosition(mouse.X - _dragOffset.X, mouse.Y - _dragOffset.Y));
        };

        card.MouseLeftButtonUp += (_, e) =>
        {
            if (_dragTarget != card)
            {
                return;
            }

            _dragTarget = null;
            card.ReleaseMouseCapture();
            PersistCurrentLayout();
            e.Handled = true;
        };
    }

    private void ApplyThemePalette(string theme, int opacityPercent)
    {
        double opacity = Math.Clamp(opacityPercent, 30, 100) / 100.0;
        WidgetPalette p = theme switch
        {
            "midnightCyber" => new(
                WpfColor.FromArgb(192, 16, 22, 44),
                WpfColor.FromArgb(172, 8, 11, 24),
                WpfColor.FromArgb(120, 56, 189, 248),
                WpfColor.FromRgb(236, 248, 255),
                WpfColor.FromRgb(148, 197, 255),
                WpfColor.FromRgb(56, 189, 248),
                WpfColor.FromArgb(70, 56, 189, 248),
                new WpfFontFamily("Segoe UI Variable Display, Segoe UI")),
            "cozyLofi" => new(
                WpfColor.FromArgb(196, 44, 32, 24),
                WpfColor.FromArgb(176, 24, 18, 14),
                WpfColor.FromArgb(110, 245, 158, 11),
                WpfColor.FromRgb(255, 244, 224),
                WpfColor.FromRgb(220, 188, 145),
                WpfColor.FromRgb(245, 158, 11),
                WpfColor.FromArgb(65, 245, 158, 11),
                new WpfFontFamily("Georgia, Segoe UI")),
            "pixelRetro" => new(
                WpfColor.FromArgb(208, 24, 20, 38),
                WpfColor.FromArgb(196, 12, 12, 20),
                WpfColor.FromArgb(145, 192, 132, 252),
                WpfColor.FromRgb(244, 240, 255),
                WpfColor.FromRgb(192, 132, 252),
                WpfColor.FromRgb(52, 211, 153),
                WpfColor.FromArgb(75, 192, 132, 252),
                new WpfFontFamily("Cascadia Mono, Consolas, Courier New")),
            "cleanLight" => new(
                WpfColor.FromArgb(222, 255, 255, 255),
                WpfColor.FromArgb(200, 236, 242, 250),
                WpfColor.FromArgb(110, 15, 23, 42),
                WpfColor.FromRgb(15, 23, 42),
                WpfColor.FromRgb(71, 85, 105),
                WpfColor.FromRgb(14, 165, 233),
                WpfColor.FromArgb(55, 15, 23, 42),
                new WpfFontFamily("Segoe UI Variable Display, Segoe UI")),
            _ => new(
                WpfColor.FromArgb(172, 26, 29, 40),
                WpfColor.FromArgb(156, 12, 14, 20),
                WpfColor.FromArgb(72, 255, 255, 255),
                WpfColor.FromRgb(255, 255, 255),
                WpfColor.FromRgb(195, 205, 220),
                WpfColor.FromRgb(100, 210, 255),
                WpfColor.FromArgb(58, 255, 255, 255),
                new WpfFontFamily("Segoe UI Variable Display, Segoe UI")),
        };

        var glassFill = new LinearGradientBrush
        {
            StartPoint = new WpfPoint(0, 0),
            EndPoint = new WpfPoint(1, 1),
            GradientStops =
            [
                new GradientStop(p.CardFillTop, 0.0),
                new GradientStop(p.CardFillBottom, 1.0),
            ],
        };

        var border = new SolidColorBrush(_locked ? p.CardBorder : WpfColor.FromRgb(56, 189, 248));
        var primary = new SolidColorBrush(p.TextPrimary);
        var secondary = new SolidColorBrush(p.TextSecondary);
        var accent = new SolidColorBrush(p.Accent);
        var track = new SolidColorBrush(p.BarTrack);

        foreach (Border card in new[] { _clockCard, _musicCard, _statsCard })
        {
            card.Background = glassFill;
            card.BorderBrush = border;
            card.BorderThickness = new Thickness(_locked ? 1 : 1.75);
            card.Opacity = opacity;
            card.Cursor = _locked ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.SizeAll;
        }

        _clockGreetingText.FontFamily = p.ClockFont;
        _clockTimeText.FontFamily = p.ClockFont;
        _clockGreetingText.Foreground = accent;
        _clockTimeText.Foreground = primary;
        _clockDateText.Foreground = secondary;

        _analogDialRing.Stroke = border;
        _analogDialRing.Fill = new SolidColorBrush(WpfColor.FromArgb(theme == "cleanLight" ? (byte)28 : (byte)24, p.TextPrimary.R, p.TextPrimary.G, p.TextPrimary.B));
        _hourHand.Stroke = primary;
        _minuteHand.Stroke = primary;
        _secondHand.Stroke = accent;
        _analogCenterDot.Fill = accent;
        foreach (WpfRectangle tick in _dialTicks)
        {
            tick.Fill = new SolidColorBrush(WpfColor.FromArgb(tick.Width > 1.2 ? (byte)180 : (byte)85, p.TextPrimary.R, p.TextPrimary.G, p.TextPrimary.B));
        }

        _musicTitleText.Foreground = primary;
        _musicArtistText.Foreground = secondary;
        _musicStatusText.Foreground = accent;
        foreach (WpfRectangle bar in _musicWaveformBars)
        {
            bar.Fill = primary;
        }
        UpdateWaveformBarsVisual();

        _weatherTempText.Foreground = primary;
        _weatherCondText.Foreground = secondary;

        foreach (PillMeter meter in new[] { _cpuMeter, _ramMeter, _batteryMeter })
        {
            meter.Track.Background = track;
            meter.Fill.Background = accent;
            meter.ValueText.Foreground = primary;
        }
    }

    private void TryApplyAlbumArt(string? dataUrl)
    {
        if (string.IsNullOrWhiteSpace(dataUrl) ||
            !dataUrl.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
        {
            _musicArtImage.Source = null;
            _musicArtFallbackText.Visibility = Visibility.Visible;
            return;
        }

        int comma = dataUrl.IndexOf(',');
        if (comma < 0)
        {
            return;
        }

        try
        {
            byte[] bytes = Convert.FromBase64String(dataUrl[(comma + 1)..]);
            using var ms = new MemoryStream(bytes, writable: false);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 108;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            _musicArtImage.Source = bmp;
            _musicArtFallbackText.Visibility = Visibility.Collapsed;
        }
        catch
        {
            _musicArtImage.Source = null;
            _musicArtFallbackText.Visibility = Visibility.Visible;
        }
    }

    private void UpdateClockText()
    {
        DateTime now = DateTime.Now;
        string greeting = now.Hour switch
        {
            >= 5 and < 12 => "Good morning",
            >= 12 and < 17 => "Good afternoon",
            >= 17 and < 21 => "Good evening",
            _ => "Good night",
        };
        _clockGreetingText.Text = greeting;
        _clockTimeText.Text = now.ToString("HH:mm", CultureInfo.InvariantCulture);
        _clockDateText.Text = now.ToString("dddd, MMM d", CultureInfo.CurrentCulture);

        // Live vector analog clock angles
        double secAngle = now.Second * 6.0;
        double minAngle = (now.Minute * 6.0) + (now.Second * 0.1);
        double hourAngle = ((now.Hour % 12) * 30.0) + (now.Minute * 0.5);
        _secondRotate.Angle = secAngle;
        _minuteRotate.Angle = minAngle;
        _hourRotate.Angle = hourAngle;
    }

    private void UpdateActiveAnimationsState()
    {
        bool shouldTickClock = !_isClosingFast && !_fullscreenPaused && _clockCard.Visibility == Visibility.Visible;
        if (shouldTickClock && !_clockTimer.IsEnabled)
        {
            UpdateClockText();
            _clockTimer.Start();
        }
        else if (!shouldTickClock && _clockTimer.IsEnabled)
        {
            _clockTimer.Stop();
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosingFast = true;
        _clockTimer.Stop();
    }

    private static Border CreateWidgetBorder(UIElement child, double width, Thickness padding) => new()
    {
        Width = width,
        Padding = padding,
        CornerRadius = new CornerRadius(22),
        BorderThickness = new Thickness(1),
        Child = child,
    };

    private static (PillMeter Meter, StackPanel Row) CreatePillStatRow(string label)
    {
        var labelText = new TextBlock
        {
            Text = label,
            Width = 30,
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(WpfColor.FromArgb(180, 200, 210, 225)),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var fill = new Border
        {
            Height = 5,
            Width = 0,
            CornerRadius = new CornerRadius(999),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var track = new Border
        {
            Height = 5,
            Width = MeterTrackWidth,
            CornerRadius = new CornerRadius(999),
            Margin = new Thickness(6, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ClipToBounds = true,
            Child = fill,
        };

        var valText = new TextBlock
        {
            Text = "--%",
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Width = 48,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var row = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            Margin = new Thickness(0, 4, 0, 0),
        };
        row.Children.Add(labelText);
        row.Children.Add(track);
        row.Children.Add(valText);
        return (new PillMeter(track, fill, valText), row);
    }
}
