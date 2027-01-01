using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using MyPartner.Host.Interop;
using MyPartner.Host.Services;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfFontFamily = System.Windows.Media.FontFamily;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfPath = System.Windows.Shapes.Path;
using WpfPoint = System.Windows.Point;
using WpfRectangle = System.Windows.Shapes.Rectangle;

namespace MyPartner.Host.Windows;

/// <summary>
/// On-demand, pure native WPF full-screen Kinetic Lyrics Stage (Drapeo inspired,
/// zero WebView2 overhead, 0 MB RAM when closed).
/// Driven by <see cref="CompositionTarget.Rendering"/> with frame-rate-independent
/// exponential damping for silky 60–144 fps motion, dual parallax ghost watermarks,
/// alternating Hero Monument / Stacked Tower poster typography, and an interactive
/// 40-bar vertical audio waveform scrubber pill.
/// </summary>
internal sealed class KineticLyricsWindow : Window
{
    private sealed class AnimatedPosterToken
    {
        public required TextBlock Block { get; init; }
        public required ScaleTransform Scale { get; init; }
        public required TranslateTransform Lift { get; init; }
        public required DropShadowEffect Glow { get; init; }
        public required bool IsHero { get; init; }
        public required double StartRatio { get; init; }
        public required double EndRatio { get; init; }
        public double CurOpacity { get; set; }
        public double CurScale { get; set; } = 0.96;
        public double CurLiftY { get; set; } = 14.0;
        public double CurGlow { get; set; }
    }

    private sealed class AnimatedWordToken
    {
        public required TextBlock Block { get; init; }
        public required ScaleTransform Scale { get; init; }
        public required TranslateTransform Lift { get; init; }
        public required double StartRatio { get; init; }
        public required double EndRatio { get; init; }
        public double CurOpacity { get; set; } = 0.25;
        public double CurScale { get; set; } = 0.92;
        public double CurLiftY { get; set; } = 12.0;
        public double CurGlow { get; set; }
    }

    private sealed record AmbientParticle(
        Ellipse Visual,
        double BaseXNorm,
        double YNorm,
        double Speed,
        double DriftAmp,
        double PhaseOffset,
        double BaseOpacity);

    private static readonly string[] LayoutOrder =
        ["kineticPoster", "appleSing", "minimalStudio", "vinylAmbient"];

    private static readonly string[] AnimationOrder =
        ["kineticPop", "wordGlow", "typewriter", "cinematicFade"];

    private static readonly WpfFontFamily StageFont = new("Segoe UI Variable Display, Segoe UI");
    private static readonly WpfFontFamily EditorialFont = new("Georgia, Segoe UI Variable Display, Segoe UI");

    private const int WaveformBarCount = 40;
    private const string CloseIconPath = "M4,4 L12,12 M12,4 L4,12";
    private const string PrevIconPath = "M3,3 L5,3 L5,13 L3,13 Z M13,3 L6,8 L13,13 Z";
    private const string NextIconPath = "M11,3 L13,3 L13,13 L11,13 Z M3,3 L10,8 L3,13 Z";
    private const string PlayIconPath = "M5,2.5 L13.5,8 L5,13.5 Z";
    private const string PauseIconPath = "M4,3 L7,3 L7,13 L4,13 Z M9.5,3 L12.5,3 L12.5,13 L9.5,13 Z";

    // Backdrop layers
    private readonly System.Windows.Controls.Image _backdropArtImage;
    private readonly ScaleTransform _backdropScale;
    private readonly TranslateTransform _backdropDrift;
    private readonly Ellipse _orbPrimary;
    private readonly Ellipse _orbSecondary;
    private readonly RadialGradientBrush _orbPrimaryBrush;
    private readonly RadialGradientBrush _orbSecondaryBrush;
    private readonly TranslateTransform _orbPrimaryMove;
    private readonly TranslateTransform _orbSecondaryMove;
    private readonly Canvas _particleCanvas;
    private readonly AmbientParticle[] _particles;

    // Dual parallax ghost watermarks (Drapeo signature depth)
    private readonly Grid _watermarkLayer;
    private readonly TextBlock _ghostWatermarkOutgoing;
    private readonly TranslateTransform _ghostOutMove;
    private readonly TextBlock _ghostWatermarkCurrent;
    private readonly TranslateTransform _ghostCurMove;

    // Auto-dimming chrome containers
    private readonly Grid _topBar;
    private readonly TextBlock _lookPillLabel;
    private readonly TextBlock _animPillLabel;
    private readonly Border _bottomPill;
    private readonly WpfRectangle[] _visualizerBars;

    // Stage layout grid (switches between 1-col centered/poster and 2-col split)
    private readonly Grid _stageContentGrid;
    private readonly ColumnDefinition _leftColDef;
    private readonly ColumnDefinition _rightColDef;
    private readonly StackPanel _leftArtColumn;
    private readonly Border _splitArtCard;
    private readonly System.Windows.Controls.Image _splitArtImage;
    private readonly DropShadowEffect _splitArtShadow;
    private readonly Grid _vinylDiscHost;
    private readonly RotateTransform _vinylSpin;
    private readonly ImageBrush _vinylLabelBrush;
    private readonly TextBlock _splitTrackTitle;
    private readonly TextBlock _splitTrackArtist;

    // Drapeo Poster Stage host
    private readonly Grid _posterStageHost;
    private readonly TranslateTransform _posterEnterMove;
    private readonly StackPanel _posterContainer;

    // Standard Lyric stream stack (appleSing, minimalStudio, vinylAmbient, or unsynced fallback)
    private readonly StackPanel _lyricsStack;
    private readonly TranslateTransform _lyricsGlide;
    private readonly Border _heroArtCard;
    private readonly System.Windows.Controls.Image _heroArtImage;
    private readonly DropShadowEffect _heroArtShadow;
    private readonly TextBlock _prevLineText;
    private readonly Grid _activeLineHost;
    private readonly ScaleTransform _activeLineScale;
    private readonly BlurEffect _activeLineBlur;
    private readonly WrapPanel _activeWordPanel;
    private readonly TextBlock _activeTypewriterText;
    private readonly Run _typedTextRun;
    private readonly Run _typedCursorRun;
    private readonly TextBlock _activeFallbackText;
    private readonly DropShadowEffect _activeFallbackGlow;
    private readonly TextBlock _nextLine1Text;
    private readonly TextBlock _nextLine2Text;
    private readonly TextBlock _nextLine3Text;

    // Drapeo ultra-sleek unified bottom mini waveform pill
    private readonly System.Windows.Controls.Image _miniArtImage;
    private readonly TextBlock _trackTitleText;
    private readonly TextBlock _trackArtistText;
    private readonly Grid _waveformHost;
    private readonly WpfRectangle[] _waveformBars;
    private readonly double[] _waveformProfile;
    private readonly TextBlock _elapsedText;
    private readonly WpfPath _playPauseGlyph;

    private readonly Stopwatch _frameWatch = new();
    private readonly Action<string> _onMediaAction;
    private readonly Action<double> _onSeek;
    private readonly Action _onCloseRequested;
    private readonly Action<string, object>? _onSettingChanged;

    private bool _renderingHooked;
    private bool _isScrubbingWaveform;
    private double _lastFrameElapsedSec;

    // Active appearance settings
    private string _layout = "kineticPoster";
    private string _animation = "kineticPop";
    private bool _visualizerEnabled = true;
    private bool _uppercase = true;
    private double _fontScale = 1.0;

    // Playback / animation state
    private MediaStatePayload? _media;
    private MediaLyricsPayload? _lyrics;
    private WpfColor _primaryAccent = WpfColor.FromRgb(120, 145, 255);
    private WpfColor _secondaryAccent = WpfColor.FromRgb(168, 85, 247);

    private double _basePositionSec;
    private long _positionUpdatedTickMs;
    private double _targetEnergy;
    private double _targetBass;
    private double _smoothEnergy;
    private double _smoothBass;
    private double _phase;
    private double _vinylAngleDeg;
    private long _lastPointerMoveTickMs;
    private double _topChromeOpacity = 1.0;
    private double _bottomChromeOpacity = 1.0;

    // Smooth transition state
    private double _ghostCurX;
    private double _ghostCurOpacity;
    private double _ghostOutX;
    private double _ghostOutOpacity;
    private double _posterEnterX;
    private double _posterEnterY;
    private double _posterEnterOpacity = 1.0;
    private double _lyricsGlideY;
    private double _cinematicBlurRadius;
    private double _cinematicOpacity = 1.0;
    private string _currentHeroWord = string.Empty;

    private int _lastActiveLineIdx = -2;
    private string _currentRawLineText = string.Empty;
    private double _activeLineStartSec;
    private double _activeLineEndSec;
    private int _prevSeekIdx = -1;
    private int _next1SeekIdx = -1;
    private int _next2SeekIdx = -1;
    private int _next3SeekIdx = -1;
    private List<AnimatedPosterToken> _posterTokens = [];
    private List<AnimatedWordToken> _wordTokens = [];
    private bool _isClosingFast;

    public KineticLyricsWindow(
        Action<string> onMediaAction,
        Action<double> onSeek,
        Action onCloseRequested,
        Action<string, object>? onSettingChanged = null)
    {
        _onMediaAction = onMediaAction ?? throw new ArgumentNullException(nameof(onMediaAction));
        _onSeek = onSeek ?? throw new ArgumentNullException(nameof(onSeek));
        _onCloseRequested = onCloseRequested ?? throw new ArgumentNullException(nameof(onCloseRequested));
        _onSettingChanged = onSettingChanged;

        Title = "MyPartner Kinetic Lyrics Stage";
        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(WpfColor.FromRgb(9, 10, 14));

        var rootGrid = new Grid
        {
            ClipToBounds = true,
            Background = new LinearGradientBrush
            {
                StartPoint = new WpfPoint(0, 0),
                EndPoint = new WpfPoint(1, 1),
                GradientStops =
                [
                    new GradientStop(WpfColor.FromRgb(9, 10, 14), 0.0),
                    new GradientStop(WpfColor.FromRgb(14, 16, 23), 0.52),
                    new GradientStop(WpfColor.FromRgb(10, 11, 16), 1.0),
                ],
            },
        };

        // 1. Subtle blurred album-art atmospheric wash
        _backdropScale = new ScaleTransform(1.38, 1.38);
        _backdropDrift = new TranslateTransform(0, 0);
        var backdropGroup = new TransformGroup();
        backdropGroup.Children.Add(_backdropScale);
        backdropGroup.Children.Add(_backdropDrift);

        _backdropArtImage = new System.Windows.Controls.Image
        {
            Stretch = Stretch.UniformToFill,
            Opacity = 0.24,
            RenderTransformOrigin = new WpfPoint(0.5, 0.5),
            RenderTransform = backdropGroup,
            Effect = new BlurEffect
            {
                Radius = 84,
                KernelType = KernelType.Gaussian,
                RenderingBias = RenderingBias.Performance,
            },
            IsHitTestVisible = false,
        };
        rootGrid.Children.Add(_backdropArtImage);

        // 2. Soft drifting beat-reactive aurora orbs
        _orbPrimaryBrush = BuildOrbBrush(_primaryAccent, 110);
        _orbPrimaryMove = new TranslateTransform(-260, -140);
        _orbPrimary = new Ellipse
        {
            Width = 860,
            Height = 860,
            Fill = _orbPrimaryBrush,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransform = _orbPrimaryMove,
            IsHitTestVisible = false,
        };
        rootGrid.Children.Add(_orbPrimary);

        _orbSecondaryBrush = BuildOrbBrush(_secondaryAccent, 92);
        _orbSecondaryMove = new TranslateTransform(280, 160);
        _orbSecondary = new Ellipse
        {
            Width = 780,
            Height = 780,
            Fill = _orbSecondaryBrush,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransform = _orbSecondaryMove,
            IsHitTestVisible = false,
        };
        rootGrid.Children.Add(_orbSecondary);

        // 3. Giant parallax ghost watermark layer (Drapeo background signature)
        _ghostOutMove = new TranslateTransform(0, 24);
        _ghostWatermarkOutgoing = new TextBlock
        {
            FontFamily = StageFont,
            FontSize = 270,
            FontWeight = FontWeights.SemiBold,
            Foreground = WpfBrushes.White,
            Opacity = 0.0,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransform = _ghostOutMove,
            IsHitTestVisible = false,
            Effect = new BlurEffect
            {
                Radius = 3.5,
                KernelType = KernelType.Gaussian,
                RenderingBias = RenderingBias.Performance,
            },
        };

        _ghostCurMove = new TranslateTransform(0, 24);
        _ghostWatermarkCurrent = new TextBlock
        {
            FontFamily = StageFont,
            FontSize = 270,
            FontWeight = FontWeights.SemiBold,
            Foreground = WpfBrushes.White,
            Opacity = 0.0,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransform = _ghostCurMove,
            IsHitTestVisible = false,
            Effect = new BlurEffect
            {
                Radius = 3.5,
                KernelType = KernelType.Gaussian,
                RenderingBias = RenderingBias.Performance,
            },
        };

        _watermarkLayer = new Grid { IsHitTestVisible = false, ClipToBounds = true };
        _watermarkLayer.Children.Add(_ghostWatermarkOutgoing);
        _watermarkLayer.Children.Add(_ghostWatermarkCurrent);
        rootGrid.Children.Add(_watermarkLayer);

        // 4. Subtle ambient ember particles (shown gently when visualizer enabled on kineticPoster)
        _particleCanvas = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
        _particles = BuildAmbientParticles(_particleCanvas, _primaryAccent);
        rootGrid.Children.Add(_particleCanvas);

        // 5. Refined dark studio vignette for razor-sharp typography contrast
        var vignette = new WpfRectangle
        {
            IsHitTestVisible = false,
            Fill = new RadialGradientBrush
            {
                Center = new WpfPoint(0.5, 0.48),
                GradientOrigin = new WpfPoint(0.5, 0.48),
                RadiusX = 0.80,
                RadiusY = 0.80,
                GradientStops =
                [
                    new GradientStop(WpfColor.FromArgb(30, 8, 9, 13), 0.0),
                    new GradientStop(WpfColor.FromArgb(145, 7, 8, 12), 0.72),
                    new GradientStop(WpfColor.FromArgb(232, 5, 6, 10), 1.0),
                ],
            },
        };
        rootGrid.Children.Add(vignette);

        // Main layout shell
        var stageLayout = new Grid();
        stageLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        stageLayout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        stageLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rootGrid.Children.Add(stageLayout);

        // 6. Top bar (minimal Live badge | quick-switch Look & Anim pills + ESC)
        _topBar = new Grid { Margin = new Thickness(34, 24, 34, 0) };
        _topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var vizRow = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _visualizerBars = new WpfRectangle[5];
        for (int i = 0; i < _visualizerBars.Length; i++)
        {
            var bar = new WpfRectangle
            {
                Width = 2.5,
                Height = 6,
                RadiusX = 1.25,
                RadiusY = 1.25,
                Margin = new Thickness(1.5, 0, 1.5, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Fill = new SolidColorBrush(WpfColor.FromArgb(220, 255, 255, 255)),
            };
            _visualizerBars[i] = bar;
            vizRow.Children.Add(bar);
        }

        vizRow.Children.Add(new TextBlock
        {
            Text = "LIVE STAGE",
            FontFamily = StageFont,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(WpfColor.FromArgb(200, 255, 255, 255)),
            Margin = new Thickness(9, 0, 2, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });

        var liveBadge = new Border
        {
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(11, 6, 13, 6),
            Background = new SolidColorBrush(WpfColor.FromArgb(115, 16, 18, 26)),
            BorderBrush = new SolidColorBrush(WpfColor.FromArgb(34, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Child = vizRow,
        };
        Grid.SetColumn(liveBadge, 0);
        _topBar.Children.Add(liveBadge);

        var rightControls = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _lookPillLabel = new TextBlock
        {
            Text = FormatLookBadge(_layout),
            FontFamily = StageFont,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(WpfColor.FromArgb(225, 255, 255, 255)),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var lookBtn = CreateStyledButton(
            content: _lookPillLabel,
            cornerRadius: 16,
            padding: new Thickness(12, 6, 12, 6),
            normalFill: WpfColor.FromArgb(115, 16, 18, 26),
            hoverFill: WpfColor.FromArgb(185, 38, 42, 58),
            borderColor: WpfColor.FromArgb(36, 255, 255, 255),
            onClick: CycleLayout);
        lookBtn.ToolTip = "Switch Stage Look (L)";
        lookBtn.Margin = new Thickness(0, 0, 7, 0);
        rightControls.Children.Add(lookBtn);

        _animPillLabel = new TextBlock
        {
            Text = FormatAnimBadge(_animation),
            FontFamily = StageFont,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(WpfColor.FromArgb(225, 255, 255, 255)),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var animBtn = CreateStyledButton(
            content: _animPillLabel,
            cornerRadius: 16,
            padding: new Thickness(12, 6, 12, 6),
            normalFill: WpfColor.FromArgb(115, 16, 18, 26),
            hoverFill: WpfColor.FromArgb(185, 38, 42, 58),
            borderColor: WpfColor.FromArgb(36, 255, 255, 255),
            onClick: CycleAnimation);
        animBtn.ToolTip = "Switch Lyric Animation (A)";
        animBtn.Margin = new Thickness(0, 0, 8, 0);
        rightControls.Children.Add(animBtn);

        var closeContent = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        closeContent.Children.Add(new TextBlock
        {
            Text = "ESC",
            FontFamily = StageFont,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(WpfColor.FromArgb(185, 255, 255, 255)),
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        closeContent.Children.Add(CreateVectorIcon(CloseIconPath, 10, strokeOnly: true, WpfColor.FromArgb(230, 255, 255, 255)));

        var closeBtn = CreateStyledButton(
            content: closeContent,
            cornerRadius: 16,
            padding: new Thickness(12, 6, 11, 6),
            normalFill: WpfColor.FromArgb(115, 16, 18, 26),
            hoverFill: WpfColor.FromArgb(185, 38, 42, 58),
            borderColor: WpfColor.FromArgb(36, 255, 255, 255),
            onClick: () => _onCloseRequested());
        rightControls.Children.Add(closeBtn);

        Grid.SetColumn(rightControls, 2);
        _topBar.Children.Add(rightControls);

        Grid.SetRow(_topBar, 0);
        stageLayout.Children.Add(_topBar);

        // 7. Center Stage Grid
        _stageContentGrid = new Grid { Margin = new Thickness(64, 8, 64, 8) };
        _leftColDef = new ColumnDefinition { Width = new GridLength(0) };
        _rightColDef = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
        _stageContentGrid.ColumnDefinitions.Add(_leftColDef);
        _stageContentGrid.ColumnDefinitions.Add(_rightColDef);

        // Left art column (for appleSing and vinylAmbient)
        _splitArtImage = new System.Windows.Controls.Image { Stretch = Stretch.UniformToFill };
        _splitArtShadow = new DropShadowEffect
        {
            Color = _primaryAccent,
            BlurRadius = 56,
            ShadowDepth = 0,
            Opacity = 0.45,
        };
        _splitArtCard = new Border
        {
            Width = 290,
            Height = 290,
            CornerRadius = new CornerRadius(24),
            ClipToBounds = true,
            Background = new SolidColorBrush(WpfColor.FromArgb(50, 20, 22, 34)),
            BorderBrush = new SolidColorBrush(WpfColor.FromArgb(72, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Child = _splitArtImage,
            Effect = _splitArtShadow,
            Visibility = Visibility.Collapsed,
        };

        _vinylSpin = new RotateTransform(0);
        _vinylLabelBrush = new ImageBrush { Stretch = Stretch.UniformToFill };
        _vinylDiscHost = BuildVinylDisc(_vinylLabelBrush, _vinylSpin, _primaryAccent);
        _vinylDiscHost.Visibility = Visibility.Collapsed;

        _splitTrackTitle = new TextBlock
        {
            Text = "Not playing",
            FontFamily = StageFont,
            FontSize = 22,
            FontWeight = FontWeights.Bold,
            Foreground = WpfBrushes.White,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 340,
            Margin = new Thickness(0, 24, 0, 0),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
        };
        _splitTrackArtist = new TextBlock
        {
            Text = "Open a music app to begin",
            FontFamily = StageFont,
            FontSize = 14.5,
            FontWeight = FontWeights.Medium,
            Foreground = new SolidColorBrush(WpfColor.FromArgb(172, 255, 255, 255)),
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 340,
            Margin = new Thickness(0, 6, 0, 0),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
        };

        _leftArtColumn = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 48, 0),
            Visibility = Visibility.Collapsed,
        };
        _leftArtColumn.Children.Add(_splitArtCard);
        _leftArtColumn.Children.Add(_vinylDiscHost);
        _leftArtColumn.Children.Add(_splitTrackTitle);
        _leftArtColumn.Children.Add(_splitTrackArtist);
        Grid.SetColumn(_leftArtColumn, 0);
        _stageContentGrid.Children.Add(_leftArtColumn);

        // Drapeo Kinetic Poster Stage Host
        _posterEnterMove = new TranslateTransform(0, 0);
        _posterContainer = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
        };
        _posterStageHost = new Grid
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
            RenderTransform = _posterEnterMove,
            Visibility = Visibility.Visible,
        };
        _posterStageHost.Children.Add(_posterContainer);
        Grid.SetColumn(_posterStageHost, 1);
        _stageContentGrid.Children.Add(_posterStageHost);

        // Standard Lyrics Stream Stack (appleSing, minimalStudio, vinylAmbient, or unsynced/typewriter/cinematic)
        _heroArtImage = new System.Windows.Controls.Image { Stretch = Stretch.UniformToFill };
        _heroArtShadow = new DropShadowEffect
        {
            Color = _primaryAccent,
            BlurRadius = 48,
            ShadowDepth = 0,
            Opacity = 0.48,
        };
        _heroArtCard = new Border
        {
            Width = 240,
            Height = 240,
            CornerRadius = new CornerRadius(24),
            ClipToBounds = true,
            Margin = new Thickness(0, 0, 0, 26),
            BorderBrush = new SolidColorBrush(WpfColor.FromArgb(72, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Child = _heroArtImage,
            Effect = _heroArtShadow,
            Visibility = Visibility.Collapsed,
        };

        _prevLineText = CreateSecondaryLyricLine(fontSize: 24, opacity: 0.40, blurRadius: 1.6, bottomMargin: 22);
        _prevLineText.MouseLeftButtonUp += (_, _) => SeekToLineIndex(_prevSeekIdx);

        _activeWordPanel = new WrapPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            MaxWidth = 1140,
        };

        _typedTextRun = new Run(string.Empty);
        _typedCursorRun = new Run("▌")
        {
            Foreground = new SolidColorBrush(WpfColor.FromRgb(248, 250, 252)),
        };
        _activeTypewriterText = new TextBlock
        {
            FontFamily = StageFont,
            FontSize = 60,
            FontWeight = FontWeights.Bold,
            Foreground = WpfBrushes.White,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 1140,
            Visibility = Visibility.Collapsed,
            Effect = new DropShadowEffect
            {
                Color = WpfColors.White,
                BlurRadius = 22,
                ShadowDepth = 0,
                Opacity = 0.38,
                RenderingBias = RenderingBias.Performance,
            },
        };
        _activeTypewriterText.Inlines.Add(_typedTextRun);
        _activeTypewriterText.Inlines.Add(_typedCursorRun);

        _activeFallbackGlow = new DropShadowEffect
        {
            Color = WpfColors.White,
            BlurRadius = 24,
            ShadowDepth = 0,
            Opacity = 0.35,
            RenderingBias = RenderingBias.Performance,
        };
        _activeFallbackText = new TextBlock
        {
            FontFamily = StageFont,
            FontSize = 56,
            FontWeight = FontWeights.Bold,
            Foreground = WpfBrushes.White,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 1140,
            Visibility = Visibility.Collapsed,
            Effect = _activeFallbackGlow,
        };

        _activeLineScale = new ScaleTransform(1.0, 1.0);
        _activeLineBlur = new BlurEffect
        {
            Radius = 0,
            KernelType = KernelType.Gaussian,
            RenderingBias = RenderingBias.Performance,
        };
        _activeLineHost = new Grid
        {
            Margin = new Thickness(0, 4, 0, 22),
            RenderTransformOrigin = new WpfPoint(0.5, 0.5),
            RenderTransform = _activeLineScale,
        };
        _activeLineHost.Children.Add(_activeWordPanel);
        _activeLineHost.Children.Add(_activeTypewriterText);
        _activeLineHost.Children.Add(_activeFallbackText);

        _nextLine1Text = CreateSecondaryLyricLine(fontSize: 26, opacity: 0.52, blurRadius: 0.9, bottomMargin: 14);
        _nextLine1Text.MouseLeftButtonUp += (_, _) => SeekToLineIndex(_next1SeekIdx);

        _nextLine2Text = CreateSecondaryLyricLine(fontSize: 21, opacity: 0.28, blurRadius: 2.0, bottomMargin: 12);
        _nextLine2Text.MouseLeftButtonUp += (_, _) => SeekToLineIndex(_next2SeekIdx);

        _nextLine3Text = CreateSecondaryLyricLine(fontSize: 18, opacity: 0.18, blurRadius: 2.8, bottomMargin: 0);
        _nextLine3Text.MouseLeftButtonUp += (_, _) => SeekToLineIndex(_next3SeekIdx);
        _nextLine3Text.Visibility = Visibility.Collapsed;

        _lyricsGlide = new TranslateTransform(0, 0);
        _lyricsStack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            RenderTransform = _lyricsGlide,
            Visibility = Visibility.Collapsed,
        };
        _lyricsStack.Children.Add(_heroArtCard);
        _lyricsStack.Children.Add(_prevLineText);
        _lyricsStack.Children.Add(_activeLineHost);
        _lyricsStack.Children.Add(_nextLine1Text);
        _lyricsStack.Children.Add(_nextLine2Text);
        _lyricsStack.Children.Add(_nextLine3Text);

        Grid.SetColumn(_lyricsStack, 1);
        _stageContentGrid.Children.Add(_lyricsStack);

        Grid.SetRow(_stageContentGrid, 1);
        stageLayout.Children.Add(_stageContentGrid);

        // 8. Drapeo Ultra-Sleek Unified Bottom Mini Waveform Pill (Height=48, CornerRadius=24)
        _miniArtImage = new System.Windows.Controls.Image { Stretch = Stretch.UniformToFill };
        var miniArtFrame = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(7),
            ClipToBounds = true,
            Background = new SolidColorBrush(WpfColor.FromArgb(45, 255, 255, 255)),
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _miniArtImage,
        };

        _trackTitleText = new TextBlock
        {
            Text = "Not playing",
            FontFamily = StageFont,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = WpfBrushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 148,
        };
        _trackArtistText = new TextBlock
        {
            Text = "Open a music app",
            FontFamily = StageFont,
            FontSize = 9.5,
            Foreground = new SolidColorBrush(WpfColor.FromArgb(145, 255, 255, 255)),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 148,
            Margin = new Thickness(0, 0.5, 0, 0),
        };
        var metaStack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 16, 0),
        };
        metaStack.Children.Add(_trackTitleText);
        metaStack.Children.Add(_trackArtistText);

        // Interactive 40-bar Vertical Audio Waveform Scrubber
        _waveformProfile = BuildWaveformProfile(WaveformBarCount);
        _waveformBars = new WpfRectangle[WaveformBarCount];
        var waveformRow = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Height = 24,
        };
        for (int i = 0; i < WaveformBarCount; i++)
        {
            var bar = new WpfRectangle
            {
                Width = 2.6,
                Height = 4 + (18 * _waveformProfile[i]),
                RadiusX = 1.3,
                RadiusY = 1.3,
                Margin = new Thickness(1.5, 0, 1.5, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Fill = new SolidColorBrush(WpfColor.FromArgb(56, 255, 255, 255)),
            };
            _waveformBars[i] = bar;
            waveformRow.Children.Add(bar);
        }

        _waveformHost = new Grid
        {
            Width = 228,
            Height = 28,
            Background = WpfBrushes.Transparent,
            Cursor = System.Windows.Input.Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _waveformHost.Children.Add(waveformRow);
        _waveformHost.MouseLeftButtonDown += OnWaveformMouseDown;
        _waveformHost.MouseMove += OnWaveformMouseMove;
        _waveformHost.MouseLeftButtonUp += OnWaveformMouseUp;

        _elapsedText = new TextBlock
        {
            Text = "0:00",
            FontFamily = StageFont,
            FontSize = 10,
            Foreground = new SolidColorBrush(WpfColor.FromArgb(148, 255, 255, 255)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14, 0, 10, 0),
        };

        var prevBtn = CreateStyledButton(
            content: CreateVectorIcon(PrevIconPath, 10.5, strokeOnly: false, WpfColor.FromArgb(205, 255, 255, 255)),
            cornerRadius: 14,
            padding: new Thickness(7),
            normalFill: WpfColor.FromArgb(0, 255, 255, 255),
            hoverFill: WpfColor.FromArgb(34, 255, 255, 255),
            borderColor: WpfColor.FromArgb(0, 255, 255, 255),
            onClick: () => _onMediaAction("previous"));

        _playPauseGlyph = CreateVectorIcon(PlayIconPath, 11.5, strokeOnly: false, WpfColor.FromArgb(242, 255, 255, 255));
        var playPauseBtn = CreateStyledButton(
            content: _playPauseGlyph,
            cornerRadius: 14,
            padding: new Thickness(7.5),
            normalFill: WpfColor.FromArgb(22, 255, 255, 255),
            hoverFill: WpfColor.FromArgb(52, 255, 255, 255),
            borderColor: WpfColor.FromArgb(28, 255, 255, 255),
            onClick: () => _onMediaAction("playPause"));
        playPauseBtn.Margin = new Thickness(3, 0, 3, 0);

        var nextBtn = CreateStyledButton(
            content: CreateVectorIcon(NextIconPath, 10.5, strokeOnly: false, WpfColor.FromArgb(205, 255, 255, 255)),
            cornerRadius: 14,
            padding: new Thickness(7),
            normalFill: WpfColor.FromArgb(0, 255, 255, 255),
            hoverFill: WpfColor.FromArgb(34, 255, 255, 255),
            borderColor: WpfColor.FromArgb(0, 255, 255, 255),
            onClick: () => _onMediaAction("next"));

        var pillRow = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        pillRow.Children.Add(miniArtFrame);
        pillRow.Children.Add(metaStack);
        pillRow.Children.Add(_waveformHost);
        pillRow.Children.Add(_elapsedText);
        pillRow.Children.Add(prevBtn);
        pillRow.Children.Add(playPauseBtn);
        pillRow.Children.Add(nextBtn);

        _bottomPill = new Border
        {
            Height = 48,
            CornerRadius = new CornerRadius(24),
            Padding = new Thickness(9, 0, 10, 0),
            Margin = new Thickness(0, 0, 0, 26),
            Background = new SolidColorBrush(WpfColor.FromArgb(199, 15, 17, 23)),
            BorderBrush = new SolidColorBrush(WpfColor.FromArgb(32, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Child = pillRow,
            Effect = new DropShadowEffect
            {
                Color = WpfColors.Black,
                BlurRadius = 28,
                ShadowDepth = 6,
                Opacity = 0.55,
            },
        };
        Grid.SetRow(_bottomPill, 2);
        stageLayout.Children.Add(_bottomPill);

        Content = rootGrid;

        _lastPointerMoveTickMs = Environment.TickCount64;
        MouseMove += (_, _) => _lastPointerMoveTickMs = Environment.TickCount64;
        PreviewKeyDown += OnPreviewKeyDown;

        ApplyLayoutVisuals();

        Loaded += (_, _) => StartRenderingLoop();
        Closed += (_, _) => StopRenderingLoop();
    }

    public void PrepareFastShutdown()
    {
        _isClosingFast = true;
        StopRenderingLoop();
    }

    private void StartRenderingLoop()
    {
        if (_isClosingFast || _renderingHooked)
        {
            return;
        }

        _frameWatch.Restart();
        _lastFrameElapsedSec = 0;
        CompositionTarget.Rendering += OnCompositionRendering;
        _renderingHooked = true;
    }

    private void StopRenderingLoop()
    {
        if (!_renderingHooked)
        {
            return;
        }

        CompositionTarget.Rendering -= OnCompositionRendering;
        _renderingHooked = false;
        _frameWatch.Stop();
    }

    public void ApplySettings(HostSettingsSnapshot settings)
    {
        _layout = Array.IndexOf(LayoutOrder, settings.LyricsStageLayout) >= 0
            ? settings.LyricsStageLayout
            : "kineticPoster";
        _animation = Array.IndexOf(AnimationOrder, settings.LyricsStageAnimation) >= 0
            ? settings.LyricsStageAnimation
            : "kineticPop";
        _visualizerEnabled = settings.LyricsStageVisualizerEnabled;
        _uppercase = settings.LyricsStageUppercase;
        _fontScale = Math.Clamp(settings.LyricsStageFontScalePercent, 80, 130) / 100.0;

        ApplyLayoutVisuals();
        _lastActiveLineIdx = -2;
        RefreshLyricsLines(GetInterpolatedPositionSec(), animateTransition: false);
    }

    public void PlaceOnMonitor(DisplayMonitorInfo? monitor)
    {
        if (monitor is null)
        {
            Left = 0;
            Top = 0;
            Width = SystemParameters.PrimaryScreenWidth;
            Height = SystemParameters.PrimaryScreenHeight;
            return;
        }

        double scale = monitor.DpiScale > 0 ? monitor.DpiScale : 1.0;
        Left = monitor.PhysicalBounds.Left / scale;
        Top = monitor.PhysicalBounds.Top / scale;
        Width = Math.Max(640, monitor.PhysicalBounds.Width / scale);
        Height = Math.Max(480, monitor.PhysicalBounds.Height / scale);
    }

    public void UpdateMedia(MediaStatePayload payload)
    {
        _media = payload;
        _basePositionSec = Math.Max(0, payload.PositionSec);
        _positionUpdatedTickMs = Environment.TickCount64;

        bool stopped = string.Equals(payload.Status, "stopped", StringComparison.OrdinalIgnoreCase);
        bool playing = string.Equals(payload.Status, "playing", StringComparison.OrdinalIgnoreCase);

        string titleText = stopped || string.IsNullOrWhiteSpace(payload.Title) ? "Not playing" : payload.Title;
        string artistText = stopped || string.IsNullOrWhiteSpace(payload.Artist) ? "Open a music app" : payload.Artist;

        _trackTitleText.Text = titleText;
        _trackArtistText.Text = artistText;
        _splitTrackTitle.Text = titleText;
        _splitTrackArtist.Text = artistText;
        _playPauseGlyph.Data = Geometry.Parse(playing ? PauseIconPath : PlayIconPath);

        if (TryParseHexColor(payload.AccentColor, out WpfColor primary))
        {
            _primaryAccent = primary;
            UpdateOrbBrush(_orbPrimaryBrush, primary, _layout == "kineticPoster" ? (byte)96 : (byte)130);
            _heroArtShadow.Color = primary;
            _splitArtShadow.Color = primary;
            UpdateAccentTintedElements(primary);
        }

        if (TryParseHexColor(payload.SecondaryAccentColor, out WpfColor secondary))
        {
            _secondaryAccent = secondary;
            UpdateOrbBrush(_orbSecondaryBrush, secondary, _layout == "kineticPoster" ? (byte)82 : (byte)115);
        }

        BitmapImage? bmp = DecodeAlbumArt(payload.AlbumArtDataUrl);
        _backdropArtImage.Source = bmp;
        _heroArtImage.Source = bmp;
        _splitArtImage.Source = bmp;
        _vinylLabelBrush.ImageSource = bmp;
        _miniArtImage.Source = bmp;

        _lastActiveLineIdx = -2;
        RefreshLyricsLines(GetInterpolatedPositionSec(), animateTransition: false);
    }

    public void UpdateLyrics(MediaLyricsPayload payload)
    {
        _lyrics = payload;
        _lastActiveLineIdx = -2;
        RefreshLyricsLines(GetInterpolatedPositionSec(), animateTransition: false);
    }

    public void PushBeat(double energy, double bass = 0.0)
    {
        _targetEnergy = Math.Max(_targetEnergy, Math.Clamp(double.IsFinite(energy) ? energy : 0.0, 0.0, 1.0));
        _targetBass = Math.Max(_targetBass, Math.Clamp(double.IsFinite(bass) ? bass : energy, 0.0, 1.0));
    }

    private void CycleLayout()
    {
        int idx = Array.IndexOf(LayoutOrder, _layout);
        _layout = LayoutOrder[(idx + 1) % LayoutOrder.Length];
        _lastPointerMoveTickMs = Environment.TickCount64;
        ApplyLayoutVisuals();
        _lastActiveLineIdx = -2;
        RefreshLyricsLines(GetInterpolatedPositionSec(), animateTransition: false);
        _onSettingChanged?.Invoke("lyricsStageLayout", _layout);
    }

    private void CycleAnimation()
    {
        int idx = Array.IndexOf(AnimationOrder, _animation);
        _animation = AnimationOrder[(idx + 1) % AnimationOrder.Length];
        _lastPointerMoveTickMs = Environment.TickCount64;
        ApplyLayoutVisuals();
        _lastActiveLineIdx = -2;
        RefreshLyricsLines(GetInterpolatedPositionSec(), animateTransition: false);
        _onSettingChanged?.Invoke("lyricsStageAnimation", _animation);
    }

    private void ApplyLayoutVisuals()
    {
        _lookPillLabel.Text = FormatLookBadge(_layout);
        _animPillLabel.Text = FormatAnimBadge(_animation);

        bool isSplit = _layout is "appleSing" or "vinylAmbient";
        bool isMinimal = _layout == "minimalStudio";
        bool isPoster = _layout == "kineticPoster";

        if (isSplit)
        {
            _leftColDef.Width = new GridLength(_layout == "vinylAmbient" ? 0.40 : 0.38, GridUnitType.Star);
            _rightColDef.Width = new GridLength(_layout == "vinylAmbient" ? 0.60 : 0.62, GridUnitType.Star);
            _leftArtColumn.Visibility = Visibility.Visible;
            _splitArtCard.Visibility = _layout == "appleSing" ? Visibility.Visible : Visibility.Collapsed;
            _vinylDiscHost.Visibility = _layout == "vinylAmbient" ? Visibility.Visible : Visibility.Collapsed;
            _heroArtCard.Visibility = Visibility.Collapsed;

            _lyricsStack.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
            _activeWordPanel.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
            _activeLineHost.RenderTransformOrigin = new WpfPoint(0.0, 0.5);
            _activeTypewriterText.TextAlignment = TextAlignment.Left;
            _activeFallbackText.TextAlignment = TextAlignment.Left;
            _prevLineText.TextAlignment = TextAlignment.Left;
            _nextLine1Text.TextAlignment = TextAlignment.Left;
            _nextLine2Text.TextAlignment = TextAlignment.Left;
            _nextLine3Text.TextAlignment = TextAlignment.Left;
            _nextLine3Text.Visibility = Visibility.Visible;
        }
        else
        {
            _leftColDef.Width = new GridLength(0);
            _rightColDef.Width = new GridLength(1, GridUnitType.Star);
            _leftArtColumn.Visibility = Visibility.Collapsed;
            _splitArtCard.Visibility = Visibility.Collapsed;
            _vinylDiscHost.Visibility = Visibility.Collapsed;

            _lyricsStack.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            _activeWordPanel.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            _activeLineHost.RenderTransformOrigin = new WpfPoint(0.5, 0.5);
            _activeTypewriterText.TextAlignment = TextAlignment.Center;
            _activeFallbackText.TextAlignment = TextAlignment.Center;
            _prevLineText.TextAlignment = TextAlignment.Center;
            _nextLine1Text.TextAlignment = TextAlignment.Center;
            _nextLine2Text.TextAlignment = TextAlignment.Center;
            _nextLine3Text.TextAlignment = TextAlignment.Center;
            _nextLine3Text.Visibility = Visibility.Collapsed;
        }

        // Studio backdrop balance: keep Drapeo poster crisp & high-contrast!
        _backdropArtImage.Opacity = isMinimal ? 0.14 : isPoster ? 0.24 : 0.42;
        UpdateOrbBrush(_orbPrimaryBrush, _primaryAccent, isPoster ? (byte)96 : (byte)130);
        UpdateOrbBrush(_orbSecondaryBrush, _secondaryAccent, isPoster ? (byte)82 : (byte)115);

        _watermarkLayer.Visibility = isPoster ? Visibility.Visible : Visibility.Collapsed;
        _particleCanvas.Visibility = isPoster && _visualizerEnabled ? Visibility.Visible : Visibility.Collapsed;

        // Typography metrics for non-poster stream
        WpfFontFamily activeFont = isMinimal ? EditorialFont : StageFont;
        double activeSize = GetActiveFontSize();
        FontWeight activeWeight = isPoster ? FontWeights.Black : isMinimal ? FontWeights.SemiBold : FontWeights.Bold;

        _activeTypewriterText.FontFamily = activeFont;
        _activeTypewriterText.FontSize = activeSize;
        _activeTypewriterText.FontWeight = activeWeight;
        _activeFallbackText.FontFamily = activeFont;
        _activeFallbackText.FontSize = activeSize * 0.92;
        _activeFallbackText.FontWeight = activeWeight;

        _prevLineText.FontFamily = activeFont;
        _prevLineText.FontSize = (isSplit ? 22 : 24) * Math.Max(0.85, _fontScale * 0.92);
        _nextLine1Text.FontFamily = activeFont;
        _nextLine1Text.FontSize = (isSplit ? 25 : 27) * Math.Max(0.85, _fontScale * 0.92);
        _nextLine2Text.FontFamily = activeFont;
        _nextLine2Text.FontSize = (isSplit ? 21 : 22) * Math.Max(0.85, _fontScale * 0.92);
        _nextLine3Text.FontFamily = activeFont;
        _nextLine3Text.FontSize = 18 * Math.Max(0.85, _fontScale * 0.92);

        _activeLineHost.Effect = _animation == "cinematicFade" ? _activeLineBlur : null;
    }

    private double GetActiveFontSize()
    {
        double baseSize = _layout switch
        {
            "kineticPoster" => 62.0,
            "minimalStudio" => 48.0,
            "appleSing" => 44.0,
            "vinylAmbient" => 44.0,
            _ => 54.0,
        };
        return baseSize * _fontScale;
    }

    private string FormatDisplayLine(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return _uppercase ? text.ToUpperInvariant() : text;
    }

    private void OnCompositionRendering(object? sender, EventArgs e)
    {
        if (_isClosingFast)
        {
            return;
        }

        double nowSec = _frameWatch.Elapsed.TotalSeconds;
        double dt = Math.Clamp(nowSec - _lastFrameElapsedSec, 0.001, 0.05);
        _lastFrameElapsedSec = nowSec;

        double pos = GetInterpolatedPositionSec();
        double dur = Math.Max(0, _media?.DurationSec ?? 0);
        double ratio = dur > 0 ? Math.Clamp(pos / dur, 0.0, 1.0) : 0.0;
        bool isPlaying = string.Equals(_media?.Status, "playing", StringComparison.OrdinalIgnoreCase);
        bool isMinimal = _layout == "minimalStudio";

        _elapsedText.Text = FormatMmSs(pos);

        // Frame-rate-independent exponential smoothing (60–144 fps silky!)
        _smoothEnergy = LerpSmooth(_smoothEnergy, _targetEnergy, 14.0, dt);
        _smoothBass = LerpSmooth(_smoothBass, _targetBass, 16.0, dt);
        _targetEnergy *= Math.Exp(-4.2 * dt);
        _targetBass *= Math.Exp(-4.8 * dt);
        _phase += dt * 1.15;

        // Ambient breathing backdrop & orbs
        double breath = (isMinimal ? 1.32 : 1.38) + (_smoothBass * (isMinimal ? 0.014 : 0.042));
        _backdropScale.ScaleX = breath;
        _backdropScale.ScaleY = breath;
        _backdropDrift.X = Math.Sin(_phase * 0.42) * (isMinimal ? 14 : 24);
        _backdropDrift.Y = Math.Cos(_phase * 0.34) * (isMinimal ? 10 : 18);

        _orbPrimaryMove.X = -260 + (Math.Sin(_phase * 0.50) * 95);
        _orbPrimaryMove.Y = -130 + (Math.Cos(_phase * 0.38) * 75);
        _orbPrimary.Opacity = isMinimal ? 0.22 : 0.46 + (_smoothBass * 0.32);

        _orbSecondaryMove.X = 280 + (Math.Cos(_phase * 0.45) * 90);
        _orbSecondaryMove.Y = 150 + (Math.Sin(_phase * 0.36) * 70);
        _orbSecondary.Opacity = isMinimal ? 0.18 : 0.38 + (_smoothEnergy * 0.34);

        // Dual parallax ghost watermarks
        if (_watermarkLayer.Visibility == Visibility.Visible)
        {
            _ghostOutX = LerpSmooth(_ghostOutX, -290.0, 3.8, dt);
            _ghostOutOpacity = LerpSmooth(_ghostOutOpacity, 0.0, 4.4, dt);
            _ghostOutMove.X = _ghostOutX;
            _ghostWatermarkOutgoing.Opacity = _ghostOutOpacity;

            double targetGhostCurX = Math.Sin(_phase * 0.35) * 18.0;
            _ghostCurX = LerpSmooth(_ghostCurX, targetGhostCurX, 3.6, dt);
            double targetGhostOpacity = 0.052 + (_smoothBass * 0.028);
            _ghostCurOpacity = LerpSmooth(_ghostCurOpacity, targetGhostOpacity, 4.2, dt);
            _ghostCurMove.X = _ghostCurX;
            _ghostWatermarkCurrent.Opacity = _ghostCurOpacity;
        }

        // Smooth vinyl rotation when playing
        if (_layout == "vinylAmbient" && isPlaying)
        {
            _vinylAngleDeg = (_vinylAngleDeg + (dt * (22.0 + (_smoothBass * 18.0)))) % 360.0;
            _vinylSpin.Angle = _vinylAngleDeg;
        }

        // Subtle ambient particles on kineticPoster
        if (_particleCanvas.Visibility == Visibility.Visible)
        {
            double cw = _particleCanvas.ActualWidth > 0 ? _particleCanvas.ActualWidth : Width;
            double ch = _particleCanvas.ActualHeight > 0 ? _particleCanvas.ActualHeight : Height;
            for (int i = 0; i < _particles.Length; i++)
            {
                AmbientParticle p = _particles[i];
                double yNorm = (p.YNorm - (_phase * p.Speed * 0.45) + 100.0) % 1.0;
                double xNorm = p.BaseXNorm + (Math.Sin((_phase * 0.85) + p.PhaseOffset) * p.DriftAmp);
                Canvas.SetLeft(p.Visual, xNorm * cw);
                Canvas.SetTop(p.Visual, yNorm * ch);
                p.Visual.Opacity = Math.Clamp(p.BaseOpacity + (_smoothBass * 0.30), 0.04, 0.72);
            }
        }

        // Top-left live indicator bars
        double[] weights = [0.65, 1.0, 0.85, 0.95, 0.58];
        for (int i = 0; i < _visualizerBars.Length; i++)
        {
            double wave = isPlaying
                ? 0.42 + (0.58 * Math.Abs(Math.Sin((_phase * 4.2) + (i * 1.15))))
                : 0.14;
            double energyFactor = isPlaying ? Math.Max(0.32, (_smoothEnergy * 0.82) + (_smoothBass * 0.35)) : 0.14;
            _visualizerBars[i].Height = 3.5 + (10.5 * wave * weights[i] * energyFactor);
        }

        // Unified 40-bar Drapeo vertical waveform scrubber
        int playedCutoff = (int)Math.Round(ratio * WaveformBarCount);
        for (int i = 0; i < WaveformBarCount; i++)
        {
            WpfRectangle bar = _waveformBars[i];
            bool isPlayed = i < playedCutoff;
            double baseH = 4.0 + (17.5 * _waveformProfile[i]);

            if (isPlayed)
            {
                double liveScale = isPlaying && _visualizerEnabled
                    ? (0.90 + (0.18 * Math.Sin((_phase * 5.2) + (i * 0.55)))) * (1.0 + (_smoothEnergy * 0.24) + (_smoothBass * 0.18))
                    : 1.0;
                bar.Height = Math.Clamp(baseH * liveScale, 3.5, 24.0);
                bar.Fill = WpfBrushes.White;
                bar.Opacity = isPlaying ? 0.94 : 0.82;
            }
            else
            {
                bar.Height = baseH;
                bar.Fill = WpfBrushes.White;
                bar.Opacity = 0.22;
            }
        }

        // Smooth auto-dim chrome (top fades deep to 0.12; sleek waveform pill lingers at 0.55 like Drapeo)
        double idleSec = (Environment.TickCount64 - _lastPointerMoveTickMs) / 1000.0;
        double targetTop = idleSec > 3.5 ? 0.12 : 1.0;
        double targetBottom = idleSec > 3.5 ? 0.55 : 1.0;
        _topChromeOpacity = LerpSmooth(_topChromeOpacity, targetTop, 5.2, dt);
        _bottomChromeOpacity = LerpSmooth(_bottomChromeOpacity, targetBottom, 5.2, dt);
        _topBar.Opacity = _topChromeOpacity;
        _bottomPill.Opacity = _bottomChromeOpacity;

        // Smooth poster/line entrance springs
        _posterEnterX = LerpSmooth(_posterEnterX, 0.0, 9.5, dt);
        _posterEnterY = LerpSmooth(_posterEnterY, 0.0, 9.5, dt);
        _posterEnterOpacity = LerpSmooth(_posterEnterOpacity, 1.0, 10.5, dt);
        _posterEnterMove.X = _posterEnterX;
        _posterEnterMove.Y = _posterEnterY;
        _posterStageHost.Opacity = _posterEnterOpacity;

        _lyricsGlideY = LerpSmooth(_lyricsGlideY, 0.0, 9.0, dt);
        _lyricsGlide.Y = _lyricsGlideY;

        RefreshLyricsLines(pos, animateTransition: true);
        UpdateActiveAnimation(pos, dt);
    }

    private void RefreshLyricsLines(double posSec, bool animateTransition)
    {
        bool isSplit = _layout is "appleSing" or "vinylAmbient";
        bool isPosterMode = _layout == "kineticPoster" && _animation is "kineticPop" or "wordGlow";

        if (_lyrics is not { IsSynced: true, Lines.Count: > 0 })
        {
            if (_lastActiveLineIdx == -10)
            {
                return;
            }

            _lastActiveLineIdx = -10;
            _posterTokens.Clear();
            _wordTokens.Clear();
            _posterStageHost.Visibility = Visibility.Collapsed;
            _lyricsStack.Visibility = Visibility.Visible;
            _activeWordPanel.Visibility = Visibility.Collapsed;
            _activeTypewriterText.Visibility = Visibility.Collapsed;
            _activeFallbackText.Visibility = Visibility.Visible;
            _heroArtCard.Visibility = !isSplit && _heroArtImage.Source is not null ? Visibility.Visible : Visibility.Collapsed;

            _prevSeekIdx = -1;
            _next1SeekIdx = -1;
            _next2SeekIdx = -1;
            _next3SeekIdx = -1;
            _prevLineText.Text = string.Empty;

            string rawFallback = _media is not null && !string.Equals(_media.Status, "stopped", StringComparison.OrdinalIgnoreCase)
                ? (_media.Title ?? string.Empty)
                : "No music playing";
            _activeFallbackText.Text = FormatDisplayLine(rawFallback);
            _nextLine1Text.Text = _media?.Artist ?? string.Empty;
            _nextLine2Text.Text = _lyrics is { Lines.Count: > 0 } ? "Unsynced lyrics available in Island" : string.Empty;
            _nextLine3Text.Text = string.Empty;
            TriggerGhostWatermark(rawFallback);
            return;
        }

        IReadOnlyList<MediaLyricLinePayload> lines = _lyrics.Lines;
        int active = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].TimeSec <= posSec + 0.14)
            {
                active = i;
            }
            else
            {
                break;
            }
        }

        if (active == _lastActiveLineIdx)
        {
            return;
        }

        _lastActiveLineIdx = active;
        _heroArtCard.Visibility = Visibility.Collapsed;
        _activeFallbackText.Visibility = Visibility.Collapsed;

        _prevSeekIdx = active > 0 ? active - 1 : -1;
        _next1SeekIdx = (active + 1) < lines.Count ? active + 1 : -1;
        _next2SeekIdx = (active + 2) < lines.Count ? active + 2 : -1;
        _next3SeekIdx = (active + 3) < lines.Count ? active + 3 : -1;

        _prevLineText.Text = _prevSeekIdx >= 0 ? lines[_prevSeekIdx].Text : string.Empty;
        _nextLine1Text.Text = _next1SeekIdx >= 0 ? lines[_next1SeekIdx].Text : string.Empty;
        _nextLine2Text.Text = _next2SeekIdx >= 0 ? lines[_next2SeekIdx].Text : string.Empty;
        _nextLine3Text.Text = _next3SeekIdx >= 0 ? lines[_next3SeekIdx].Text : string.Empty;

        _activeLineStartSec = active >= 0 ? lines[active].TimeSec : 0;
        double rawNextSec = (active + 1) < lines.Count
            ? lines[active + 1].TimeSec
            : (_media?.DurationSec ?? (_activeLineStartSec + 4.5));
        _activeLineEndSec = Math.Max(_activeLineStartSec + 1.2, Math.Min(_activeLineStartSec + 10.0, rawNextSec));

        string rawCurrent = active >= 0 ? lines[active].Text : "♪";
        _currentRawLineText = FormatDisplayLine(rawCurrent);

        if (isPosterMode)
        {
            _lyricsStack.Visibility = Visibility.Collapsed;
            _posterStageHost.Visibility = Visibility.Visible;
            _wordTokens.Clear();

            ComposedPoster composed = KineticPosterComposer.Compose(rawCurrent, Math.Max(0, active), _uppercase);
            TriggerGhostWatermark(composed.HeroWord);
            RebuildPosterVisuals(composed);

            if (animateTransition)
            {
                _posterEnterX = composed.Template == PosterTemplate.HeroMonument ? 22.0 : 0.0;
                _posterEnterY = composed.Template == PosterTemplate.HeroMonument ? 18.0 : 28.0;
                _posterEnterOpacity = 0.0;
            }
            else
            {
                _posterEnterX = 0;
                _posterEnterY = 0;
                _posterEnterOpacity = 1.0;
            }
        }
        else
        {
            _posterStageHost.Visibility = Visibility.Collapsed;
            _lyricsStack.Visibility = Visibility.Visible;
            _posterTokens.Clear();

            if (_animation == "typewriter")
            {
                _wordTokens.Clear();
                _activeWordPanel.Visibility = Visibility.Collapsed;
                _activeFallbackText.Visibility = Visibility.Collapsed;
                _activeTypewriterText.Visibility = Visibility.Visible;
                _typedTextRun.Text = string.Empty;
            }
            else if (_animation == "cinematicFade")
            {
                _wordTokens.Clear();
                _activeWordPanel.Visibility = Visibility.Collapsed;
                _activeTypewriterText.Visibility = Visibility.Collapsed;
                _activeFallbackText.Visibility = Visibility.Visible;
                _activeFallbackText.Text = _currentRawLineText;
                _cinematicBlurRadius = animateTransition ? 11.0 : 0.0;
                _cinematicOpacity = animateTransition ? 0.0 : 1.0;
            }
            else
            {
                _activeTypewriterText.Visibility = Visibility.Collapsed;
                _activeFallbackText.Visibility = Visibility.Collapsed;
                _activeWordPanel.Visibility = Visibility.Visible;
                RebuildWordTokens(_currentRawLineText);
            }

            if (animateTransition)
            {
                _lyricsGlideY = 24.0;
            }
        }
    }

    private void TriggerGhostWatermark(string newHeroWord)
    {
        if (_layout != "kineticPoster")
        {
            return;
        }

        string clean = string.IsNullOrWhiteSpace(newHeroWord) ? string.Empty : newHeroWord.Trim();
        if (string.Equals(clean, _currentHeroWord, StringComparison.Ordinal))
        {
            return;
        }

        if (!string.IsNullOrEmpty(_currentHeroWord))
        {
            _ghostWatermarkOutgoing.Text = _currentHeroWord;
            _ghostOutX = 0.0;
            _ghostOutOpacity = 0.14;
        }

        _currentHeroWord = clean;
        _ghostWatermarkCurrent.Text = clean;
        _ghostCurX = 115.0;
        _ghostCurOpacity = 0.0;
    }

    private void RebuildPosterVisuals(ComposedPoster poster)
    {
        _posterContainer.Children.Clear();
        _posterTokens = [];

        double stageWidth = Math.Max(680, ActualWidth > 0 ? ActualWidth - 180 : 1080);
        double baseSize = 62.0 * _fontScale;

        bool isHeroMonument = poster.Template == PosterTemplate.HeroMonument;
        _posterContainer.HorizontalAlignment = isHeroMonument
            ? System.Windows.HorizontalAlignment.Center
            : System.Windows.HorizontalAlignment.Center;

        for (int i = 0; i < poster.Segments.Count; i++)
        {
            PosterSegment seg = poster.Segments[i];
            var scale = new ScaleTransform(0.96, 0.96);
            var lift = new TranslateTransform(0, 14);
            var tg = new TransformGroup();
            tg.Children.Add(scale);
            tg.Children.Add(lift);

            double initialOpacity = seg.IsHero ? 0.14 : 0.26;
            var glow = new DropShadowEffect
            {
                Color = WpfColors.White,
                BlurRadius = seg.IsHero ? 38 : 18,
                ShadowDepth = 0,
                Opacity = 0.0,
                RenderingBias = RenderingBias.Performance,
            };

            FontWeight weight = seg.IsBold
                ? FontWeights.Black
                : seg.IsSecondaryCase
                    ? FontWeights.Light
                    : FontWeights.Medium;

            var tb = new TextBlock
            {
                Text = seg.Text,
                FontFamily = StageFont,
                FontSize = Math.Max(22, baseSize * seg.SizeScale),
                FontWeight = weight,
                Foreground = new SolidColorBrush(WpfColor.FromRgb(248, 250, 252)),
                Opacity = initialOpacity,
                TextAlignment = isHeroMonument ? TextAlignment.Left : TextAlignment.Center,
                HorizontalAlignment = isHeroMonument
                    ? System.Windows.HorizontalAlignment.Left
                    : System.Windows.HorizontalAlignment.Center,
                RenderTransformOrigin = new WpfPoint(isHeroMonument ? 0.0 : 0.5, 0.5),
                RenderTransform = tg,
                Effect = glow,
            };

            if (isHeroMonument && seg.IsHero)
            {
                // Monumental hero word cleanly fitted inside a Viewbox so it spans boldly with zero clipping.
                var heroBox = new Viewbox
                {
                    Stretch = Stretch.Uniform,
                    StretchDirection = StretchDirection.DownOnly,
                    MaxWidth = stageWidth * 0.80,
                    MaxHeight = 260 * Math.Clamp(_fontScale, 0.85, 1.2),
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                    Margin = new Thickness(0, -6, 0, 0),
                    Child = tb,
                };
                _posterContainer.Children.Add(heroBox);
            }
            else if (!isHeroMonument && seg.SizeScale >= 1.25)
            {
                var tierBox = new Viewbox
                {
                    Stretch = Stretch.Uniform,
                    StretchDirection = StretchDirection.DownOnly,
                    MaxWidth = stageWidth * 0.72,
                    MaxHeight = 148 * Math.Clamp(_fontScale, 0.85, 1.2),
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    Margin = new Thickness(0, -4, 0, -2),
                    Child = tb,
                };
                _posterContainer.Children.Add(tierBox);
            }
            else
            {
                tb.Margin = isHeroMonument
                    ? new Thickness(4, 0, 0, 2)
                    : new Thickness(0, seg.IsSecondaryCase ? -2 : 0, 0, 1);
                tb.MaxWidth = stageWidth * 0.80;
                tb.TextWrapping = TextWrapping.Wrap;
                _posterContainer.Children.Add(tb);
            }

            _posterTokens.Add(new AnimatedPosterToken
            {
                Block = tb,
                Scale = scale,
                Lift = lift,
                Glow = glow,
                IsHero = seg.IsHero,
                StartRatio = seg.StartRatio,
                EndRatio = seg.EndRatio,
                CurOpacity = initialOpacity,
                CurScale = 0.96,
                CurLiftY = 14.0,
                CurGlow = 0.0,
            });
        }
    }

    private void RebuildWordTokens(string displayText)
    {
        _activeWordPanel.Children.Clear();
        _wordTokens = [];

        string[] words = string.IsNullOrWhiteSpace(displayText)
            ? ["♪"]
            : displayText.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        WpfFontFamily font = _layout == "minimalStudio" ? EditorialFont : StageFont;
        double fontSize = GetActiveFontSize();
        FontWeight weight = _layout == "minimalStudio" ? FontWeights.SemiBold : FontWeights.Bold;

        int count = words.Length;
        for (int i = 0; i < count; i++)
        {
            var scale = new ScaleTransform(0.92, 0.92);
            var lift = new TranslateTransform(0, 12);
            var tg = new TransformGroup();
            tg.Children.Add(scale);
            tg.Children.Add(lift);

            var tb = new TextBlock
            {
                Text = i < count - 1 ? $"{words[i]} " : words[i],
                FontFamily = font,
                FontSize = fontSize,
                FontWeight = weight,
                Foreground = new SolidColorBrush(WpfColors.White),
                Opacity = 0.28,
                RenderTransformOrigin = new WpfPoint(0.5, 0.5),
                RenderTransform = tg,
                Effect = new DropShadowEffect
                {
                    Color = WpfColors.White,
                    BlurRadius = 20,
                    ShadowDepth = 0,
                    Opacity = 0.0,
                    RenderingBias = RenderingBias.Performance,
                },
            };
            _activeWordPanel.Children.Add(tb);
            double start = (double)i / count;
            double end = (double)(i + 1) / count;
            _wordTokens.Add(new AnimatedWordToken
            {
                Block = tb,
                Scale = scale,
                Lift = lift,
                StartRatio = start,
                EndRatio = end,
            });
        }
    }

    private void UpdateActiveAnimation(double posSec, double dt)
    {
        if (_lyrics is not { IsSynced: true, Lines.Count: > 0 })
        {
            _activeLineBlur.Radius = 0;
            _activeLineScale.ScaleX = 1.0;
            _activeLineScale.ScaleY = 1.0;
            _activeLineHost.Opacity = 1.0;
            return;
        }

        double span = Math.Max(0.8, _activeLineEndSec - _activeLineStartSec);
        double progress = Math.Clamp((posSec - _activeLineStartSec) / span, 0.0, 1.0);

        if (_posterStageHost.Visibility == Visibility.Visible)
        {
            double adjusted = Math.Clamp(progress * 1.18, 0.0, 1.0);
            bool isPop = _animation == "kineticPop";

            for (int i = 0; i < _posterTokens.Count; i++)
            {
                AnimatedPosterToken t = _posterTokens[i];
                double local = t.EndRatio > t.StartRatio
                    ? Math.Clamp((adjusted - t.StartRatio) / (t.EndRatio - t.StartRatio), 0.0, 1.0)
                    : 1.0;

                double restOpacity = t.IsHero ? 0.14 : 0.26;
                double targetOpacity = restOpacity + ((0.98 - restOpacity) * Math.Min(1.0, local * 1.25));
                double targetLift = (1.0 - local) * (t.IsHero ? 16.0 : 11.0);
                double targetScale = isPop
                    ? (0.96 + (0.04 * local) + (local > 0.18 ? _smoothBass * (t.IsHero ? 0.032 : 0.018) : 0.0))
                    : 1.0;
                double targetGlow = local * (t.IsHero ? (0.34 + (_smoothEnergy * 0.26)) : 0.18);

                t.CurOpacity = LerpSmooth(t.CurOpacity, targetOpacity, 11.5, dt);
                t.CurLiftY = LerpSmooth(t.CurLiftY, targetLift, 11.0, dt);
                t.CurScale = LerpSmooth(t.CurScale, targetScale, 12.5, dt);
                t.CurGlow = LerpSmooth(t.CurGlow, targetGlow, 10.0, dt);

                t.Block.Opacity = t.CurOpacity;
                t.Lift.Y = t.CurLiftY;
                t.Scale.ScaleX = t.CurScale;
                t.Scale.ScaleY = t.CurScale;
                t.Glow.Opacity = t.CurGlow;
            }

            return;
        }

        switch (_animation)
        {
            case "typewriter":
            {
                _activeLineScale.ScaleX = 1.0;
                _activeLineScale.ScaleY = 1.0;
                _activeLineHost.Opacity = 1.0;
                double typedRatio = Math.Clamp(progress * 1.24, 0.0, 1.0);
                int charCount = Math.Clamp((int)Math.Ceiling(_currentRawLineText.Length * typedRatio), 0, _currentRawLineText.Length);
                _typedTextRun.Text = _currentRawLineText[..charCount];
                double blink = 0.5 + (0.5 * Math.Sin((Environment.TickCount64 / 1000.0) * 9.0));
                _typedCursorRun.Foreground = new SolidColorBrush(
                    WpfColor.FromArgb((byte)(90 + (165 * blink)), 248, 250, 252));
                break;
            }
            case "cinematicFade":
            {
                _cinematicBlurRadius = LerpSmooth(_cinematicBlurRadius, 0.0, 5.2, dt);
                _cinematicOpacity = LerpSmooth(_cinematicOpacity, 1.0, 4.8, dt);
                _activeLineBlur.Radius = _cinematicBlurRadius;
                _activeLineHost.Opacity = _cinematicOpacity;
                double sc = 0.96 + (0.04 * _cinematicOpacity) + (_smoothBass * 0.014);
                _activeLineScale.ScaleX = sc;
                _activeLineScale.ScaleY = sc;
                break;
            }
            case "wordGlow":
            {
                _activeLineScale.ScaleX = 1.0;
                _activeLineScale.ScaleY = 1.0;
                _activeLineHost.Opacity = 1.0;
                double adjusted = Math.Clamp(progress * 1.16, 0.0, 1.0);
                for (int i = 0; i < _wordTokens.Count; i++)
                {
                    AnimatedWordToken token = _wordTokens[i];
                    double local = token.EndRatio > token.StartRatio
                        ? Math.Clamp((adjusted - token.StartRatio) / (token.EndRatio - token.StartRatio), 0.0, 1.0)
                        : 1.0;

                    token.CurOpacity = LerpSmooth(token.CurOpacity, 0.30 + (0.70 * local), 12.0, dt);
                    token.CurLiftY = LerpSmooth(token.CurLiftY, 4.0 * (1.0 - local), 12.0, dt);
                    token.CurGlow = LerpSmooth(token.CurGlow, local * (0.28 + (_smoothEnergy * 0.25)), 10.0, dt);

                    token.Block.Opacity = token.CurOpacity;
                    token.Scale.ScaleX = 1.0;
                    token.Scale.ScaleY = 1.0;
                    token.Lift.Y = token.CurLiftY;
                    if (token.Block.Effect is DropShadowEffect glow)
                    {
                        glow.Opacity = token.CurGlow;
                    }
                }
                break;
            }
            default: // kineticPop
            {
                _activeLineScale.ScaleX = 1.0;
                _activeLineScale.ScaleY = 1.0;
                _activeLineHost.Opacity = 1.0;
                double adjusted = Math.Clamp(progress * 1.18, 0.0, 1.0);
                for (int i = 0; i < _wordTokens.Count; i++)
                {
                    AnimatedWordToken token = _wordTokens[i];
                    double local = token.EndRatio > token.StartRatio
                        ? Math.Clamp((adjusted - token.StartRatio) / (token.EndRatio - token.StartRatio), 0.0, 1.0)
                        : 1.0;

                    double targetScale = 0.90 + (0.10 * local) + (local > 0.2 ? _smoothBass * 0.045 : 0.0);
                    double targetOpacity = 0.25 + (0.75 * Math.Min(1.0, local * 1.35));
                    double targetLift = (12.0 * (1.0 - local)) - (_smoothBass * 2.0 * local);
                    double targetGlow = local * (0.36 + (_smoothEnergy * 0.28));

                    token.CurScale = LerpSmooth(token.CurScale, targetScale, 13.5, dt);
                    token.CurOpacity = LerpSmooth(token.CurOpacity, targetOpacity, 12.5, dt);
                    token.CurLiftY = LerpSmooth(token.CurLiftY, targetLift, 12.5, dt);
                    token.CurGlow = LerpSmooth(token.CurGlow, targetGlow, 10.0, dt);

                    token.Scale.ScaleX = token.CurScale;
                    token.Scale.ScaleY = token.CurScale;
                    token.Block.Opacity = token.CurOpacity;
                    token.Lift.Y = token.CurLiftY;
                    if (token.Block.Effect is DropShadowEffect glow)
                    {
                        glow.Opacity = token.CurGlow;
                    }
                }
                break;
            }
        }
    }

    private void UpdateAccentTintedElements(WpfColor accent)
    {
        for (int i = 0; i < _particles.Length; i++)
        {
            _particles[i].Visual.Fill = new SolidColorBrush(WpfColor.FromArgb(180, accent.R, accent.G, accent.B));
        }
    }

    private void SeekToLineIndex(int index)
    {
        if (_lyrics is not { IsSynced: true, Lines.Count: > 0 } || index < 0 || index >= _lyrics.Lines.Count)
        {
            return;
        }

        double target = Math.Max(0, _lyrics.Lines[index].TimeSec);
        _basePositionSec = target;
        _positionUpdatedTickMs = Environment.TickCount64;
        _onSeek(target);
    }

    private void SeekFromWaveformPoint(WpfPoint p)
    {
        double dur = _media?.DurationSec ?? 0;
        double w = _waveformHost.ActualWidth > 0 ? _waveformHost.ActualWidth : _waveformHost.Width;
        if (dur <= 0 || w <= 0)
        {
            return;
        }

        double targetSec = Math.Clamp(p.X / w, 0.0, 1.0) * dur;
        _basePositionSec = targetSec;
        _positionUpdatedTickMs = Environment.TickCount64;
        _onSeek(targetSec);
    }

    private void OnWaveformMouseDown(object sender, MouseButtonEventArgs e)
    {
        _lastPointerMoveTickMs = Environment.TickCount64;
        _isScrubbingWaveform = true;
        _ = _waveformHost.CaptureMouse();
        SeekFromWaveformPoint(e.GetPosition(_waveformHost));
        e.Handled = true;
    }

    private void OnWaveformMouseMove(object sender, WpfMouseEventArgs e)
    {
        if (!_isScrubbingWaveform || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        _lastPointerMoveTickMs = Environment.TickCount64;
        SeekFromWaveformPoint(e.GetPosition(_waveformHost));
    }

    private void OnWaveformMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isScrubbingWaveform)
        {
            return;
        }

        _isScrubbingWaveform = false;
        _waveformHost.ReleaseMouseCapture();
        e.Handled = true;
    }

    private double GetInterpolatedPositionSec()
    {
        if (_media is null || !string.Equals(_media.Status, "playing", StringComparison.OrdinalIgnoreCase))
        {
            return _basePositionSec;
        }

        double elapsed = Math.Max(0, (Environment.TickCount64 - _positionUpdatedTickMs) / 1000.0);
        double pos = _basePositionSec + elapsed;
        double dur = _media.DurationSec;
        return dur > 0 ? Math.Min(dur, pos) : pos;
    }

    private void OnPreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        _lastPointerMoveTickMs = Environment.TickCount64;
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                _onCloseRequested();
                break;
            case Key.Space:
                e.Handled = true;
                _onMediaAction("playPause");
                break;
            case Key.Left:
                e.Handled = true;
                _onMediaAction("previous");
                break;
            case Key.Right:
                e.Handled = true;
                _onMediaAction("next");
                break;
            case Key.L:
                e.Handled = true;
                CycleLayout();
                break;
            case Key.A:
                e.Handled = true;
                CycleAnimation();
                break;
        }
    }

    private static double LerpSmooth(double current, double target, double rate, double dt) =>
        current + ((target - current) * (1.0 - Math.Exp(-rate * dt)));

    private static double[] BuildWaveformProfile(int count)
    {
        var heights = new double[count];
        for (int i = 0; i < count; i++)
        {
            double t = i / (double)Math.Max(1, count - 1);
            double envelope = 0.36 + (0.64 * Math.Sin(t * Math.PI));
            double harmA = Math.Abs(Math.Sin((i * 0.62) + 0.4));
            double harmB = Math.Abs(Math.Cos((i * 1.18) + 0.9));
            double raw = (0.28 + (0.44 * harmA) + (0.28 * harmB)) * (0.55 + (0.45 * envelope));
            heights[i] = Math.Clamp(raw, 0.22, 1.0);
        }

        return heights;
    }

    private static string FormatLookBadge(string layout) => layout switch
    {
        "appleSing" => "LOOK · Sing",
        "minimalStudio" => "LOOK · Minimal",
        "vinylAmbient" => "LOOK · Vinyl",
        _ => "LOOK · Poster",
    };

    private static string FormatAnimBadge(string anim) => anim switch
    {
        "wordGlow" => "ANIM · Glow",
        "typewriter" => "ANIM · Type",
        "cinematicFade" => "ANIM · Fade",
        _ => "ANIM · Pop",
    };

    private static Grid BuildVinylDisc(ImageBrush labelBrush, RotateTransform spin, WpfColor accent)
    {
        var disc = new Grid
        {
            Width = 310,
            Height = 310,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new WpfPoint(0.5, 0.5),
            RenderTransform = spin,
            Effect = new DropShadowEffect
            {
                Color = accent,
                BlurRadius = 52,
                ShadowDepth = 0,
                Opacity = 0.40,
            },
        };

        disc.Children.Add(new Ellipse
        {
            Width = 310,
            Height = 310,
            Fill = new RadialGradientBrush
            {
                GradientStops =
                [
                    new GradientStop(WpfColor.FromRgb(26, 26, 30), 0.0),
                    new GradientStop(WpfColor.FromRgb(12, 12, 15), 0.55),
                    new GradientStop(WpfColor.FromRgb(20, 20, 24), 0.78),
                    new GradientStop(WpfColor.FromRgb(8, 8, 10), 1.0),
                ],
            },
            Stroke = new SolidColorBrush(WpfColor.FromArgb(46, 255, 255, 255)),
            StrokeThickness = 1.2,
        });

        double[] grooves = [282, 254, 226, 198, 170];
        foreach (double d in grooves)
        {
            disc.Children.Add(new Ellipse
            {
                Width = d,
                Height = d,
                Stroke = new SolidColorBrush(WpfColor.FromArgb(22, 255, 255, 255)),
                StrokeThickness = 0.8,
                IsHitTestVisible = false,
            });
        }

        disc.Children.Add(new Ellipse
        {
            Width = 148,
            Height = 148,
            Fill = labelBrush,
            Stroke = new SolidColorBrush(WpfColor.FromArgb(80, 255, 255, 255)),
            StrokeThickness = 1,
        });

        disc.Children.Add(new Ellipse
        {
            Width = 18,
            Height = 18,
            Fill = new SolidColorBrush(WpfColor.FromRgb(10, 10, 14)),
            Stroke = new SolidColorBrush(WpfColor.FromArgb(95, 255, 255, 255)),
            StrokeThickness = 1.5,
        });

        return disc;
    }

    private static AmbientParticle[] BuildAmbientParticles(Canvas canvas, WpfColor accent)
    {
        (double x, double y, double size, double speed, double amp, double phase, double op)[] specs =
        [
            (0.08, 0.22, 5, 0.08, 0.015, 0.2, 0.16),
            (0.16, 0.74, 8, 0.05, 0.020, 1.1, 0.12),
            (0.24, 0.45, 4, 0.11, 0.012, 2.3, 0.20),
            (0.32, 0.88, 9, 0.04, 0.018, 0.7, 0.11),
            (0.41, 0.15, 6, 0.09, 0.014, 3.0, 0.15),
            (0.49, 0.62, 4, 0.12, 0.010, 1.8, 0.18),
            (0.57, 0.34, 7, 0.06, 0.022, 4.1, 0.13),
            (0.65, 0.79, 5, 0.10, 0.016, 0.5, 0.17),
            (0.73, 0.28, 9, 0.05, 0.019, 2.7, 0.12),
            (0.81, 0.58, 4, 0.11, 0.013, 3.6, 0.19),
            (0.89, 0.18, 7, 0.07, 0.017, 1.5, 0.14),
            (0.93, 0.82, 5, 0.09, 0.014, 4.8, 0.16),
            (0.12, 0.52, 6, 0.07, 0.016, 2.9, 0.13),
            (0.62, 0.09, 4, 0.10, 0.012, 5.2, 0.18),
        ];

        var result = new AmbientParticle[specs.Length];
        for (int i = 0; i < specs.Length; i++)
        {
            var s = specs[i];
            var dot = new Ellipse
            {
                Width = s.size,
                Height = s.size,
                Fill = new SolidColorBrush(WpfColor.FromArgb(180, accent.R, accent.G, accent.B)),
                Opacity = s.op,
                IsHitTestVisible = false,
            };
            canvas.Children.Add(dot);
            result[i] = new AmbientParticle(dot, s.x, s.y, s.speed, s.amp, s.phase, s.op);
        }

        return result;
    }

    private static TextBlock CreateSecondaryLyricLine(double fontSize, double opacity, double blurRadius, double bottomMargin) => new()
    {
        FontFamily = StageFont,
        FontSize = fontSize,
        FontWeight = FontWeights.SemiBold,
        Foreground = WpfBrushes.White,
        Opacity = opacity,
        TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        MaxWidth = 1040,
        Margin = new Thickness(0, 0, 0, bottomMargin),
        Cursor = System.Windows.Input.Cursors.Hand,
        Effect = new BlurEffect
        {
            Radius = blurRadius,
            KernelType = KernelType.Gaussian,
            RenderingBias = RenderingBias.Performance,
        },
    };

    private static WpfPath CreateVectorIcon(string geometryData, double size, bool strokeOnly, WpfColor color)
    {
        var brush = new SolidColorBrush(color);
        return new WpfPath
        {
            Data = Geometry.Parse(geometryData),
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Fill = strokeOnly ? WpfBrushes.Transparent : brush,
            Stroke = strokeOnly ? brush : null,
            StrokeThickness = strokeOnly ? 1.8 : 0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    private static System.Windows.Controls.Button CreateStyledButton(
        object content,
        double cornerRadius,
        Thickness padding,
        WpfColor normalFill,
        WpfColor hoverFill,
        WpfColor borderColor,
        Action onClick)
    {
        var borderFactory = new FrameworkElementFactory(typeof(Border));
        borderFactory.Name = "btnBg";
        borderFactory.SetValue(Border.BackgroundProperty, new SolidColorBrush(normalFill));
        borderFactory.SetValue(Border.BorderBrushProperty, new SolidColorBrush(borderColor));
        borderFactory.SetValue(Border.BorderThicknessProperty, new Thickness(borderColor.A > 0 ? 1 : 0));
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(cornerRadius));
        borderFactory.SetValue(Border.PaddingProperty, padding);

        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        borderFactory.AppendChild(presenter);

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(hoverFill), "btnBg"));

        var template = new ControlTemplate(typeof(System.Windows.Controls.Button))
        {
            VisualTree = borderFactory,
        };
        template.Triggers.Add(hoverTrigger);

        var btn = new System.Windows.Controls.Button
        {
            Content = content,
            Template = template,
            Cursor = System.Windows.Input.Cursors.Hand,
            Focusable = false,
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static RadialGradientBrush BuildOrbBrush(WpfColor color, byte centerAlpha)
    {
        var brush = new RadialGradientBrush
        {
            Center = new WpfPoint(0.5, 0.5),
            GradientOrigin = new WpfPoint(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5,
        };
        UpdateOrbBrush(brush, color, centerAlpha);
        return brush;
    }

    private static void UpdateOrbBrush(RadialGradientBrush brush, WpfColor color, byte centerAlpha)
    {
        brush.GradientStops =
        [
            new GradientStop(WpfColor.FromArgb(centerAlpha, color.R, color.G, color.B), 0.0),
            new GradientStop(WpfColor.FromArgb((byte)(centerAlpha / 3), color.R, color.G, color.B), 0.52),
            new GradientStop(WpfColor.FromArgb(0, color.R, color.G, color.B), 1.0),
        ];
    }

    private static BitmapImage? DecodeAlbumArt(string? dataUrl)
    {
        if (string.IsNullOrWhiteSpace(dataUrl) ||
            !dataUrl.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        int comma = dataUrl.IndexOf(',');
        if (comma < 0)
        {
            return null;
        }

        try
        {
            byte[] bytes = Convert.FromBase64String(dataUrl[(comma + 1)..]);
            using var ms = new MemoryStream(bytes, writable: false);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 360;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static bool TryParseHexColor(string? hex, out WpfColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex))
        {
            return false;
        }

        string clean = hex.Trim().TrimStart('#');
        if (clean.Length != 6 ||
            !byte.TryParse(clean[0..2], System.Globalization.NumberStyles.HexNumber, null, out byte r) ||
            !byte.TryParse(clean[2..4], System.Globalization.NumberStyles.HexNumber, null, out byte g) ||
            !byte.TryParse(clean[4..6], System.Globalization.NumberStyles.HexNumber, null, out byte b))
        {
            return false;
        }

        color = WpfColor.FromRgb(r, g, b);
        return true;
    }

    private static string FormatMmSs(double seconds)
    {
        int total = Math.Max(0, (int)Math.Floor(seconds));
        return $"{total / 60}:{total % 60:00}";
    }

    private static class WpfColors
    {
        public static readonly WpfColor White = WpfColor.FromRgb(255, 255, 255);
        public static readonly WpfColor Black = WpfColor.FromRgb(0, 0, 0);
    }
}
