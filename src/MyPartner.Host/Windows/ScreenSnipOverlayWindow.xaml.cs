using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MyPartner.Host.Windows;

internal readonly record struct SnipPixelRect(int LeftPx, int TopPx, int WidthPx, int HeightPx);

/// <summary>
/// Full virtual-screen translucent overlay allowing crisp drag-to-capture across multi-DPI monitors.
/// </summary>
internal partial class ScreenSnipOverlayWindow : Window
{
    private Point _dragStartDip;
    private bool _isDragging;

    public ScreenSnipOverlayWindow()
    {
        InitializeComponent();
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
    }

    public SnipPixelRect? CapturedPixelRect { get; private set; }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
        {
            CapturedPixelRect = null;
            DialogResult = false;
            Close();
        }
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        CapturedPixelRect = null;
        DialogResult = false;
        Close();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _dragStartDip = e.GetPosition(RootGrid);
        _isDragging = true;
        _ = CaptureMouse();
        UpdateVisualRect(_dragStartDip, _dragStartDip);
        SelectionRect.Visibility = Visibility.Visible;
        DimensionBadge.Visibility = Visibility.Visible;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_isDragging)
        {
            return;
        }

        UpdateVisualRect(_dragStartDip, e.GetPosition(RootGrid));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        ReleaseMouseCapture();

        Point current = e.GetPosition(RootGrid);
        double leftDip = Math.Min(_dragStartDip.X, current.X);
        double topDip = Math.Min(_dragStartDip.Y, current.Y);
        double widthDip = Math.Abs(current.X - _dragStartDip.X);
        double heightDip = Math.Abs(current.Y - _dragStartDip.Y);

        if (widthDip < 12 || heightDip < 12)
        {
            CapturedPixelRect = null;
            DialogResult = false;
            Close();
            return;
        }

        Point topLeftScreenPx = PointToScreen(new Point(leftDip, topDip));
        Point bottomRightScreenPx = PointToScreen(new Point(leftDip + widthDip, topDip + heightDip));

        int leftPx = (int)Math.Round(Math.Min(topLeftScreenPx.X, bottomRightScreenPx.X));
        int topPx = (int)Math.Round(Math.Min(topLeftScreenPx.Y, bottomRightScreenPx.Y));
        int widthPx = Math.Max(1, (int)Math.Round(Math.Abs(bottomRightScreenPx.X - topLeftScreenPx.X)));
        int heightPx = Math.Max(1, (int)Math.Round(Math.Abs(bottomRightScreenPx.Y - topLeftScreenPx.Y)));

        CapturedPixelRect = new SnipPixelRect(leftPx, topPx, widthPx, heightPx);
        DialogResult = true;
        Close();
    }

    private void UpdateVisualRect(Point start, Point current)
    {
        double left = Math.Min(start.X, current.X);
        double top = Math.Min(start.Y, current.Y);
        double width = Math.Abs(current.X - start.X);
        double height = Math.Abs(current.Y - start.Y);

        Canvas.SetLeft(SelectionRect, left);
        Canvas.SetTop(SelectionRect, top);
        SelectionRect.Width = width;
        SelectionRect.Height = height;

        DimensionText.Text = $"{Math.Round(width)} × {Math.Round(height)} px";
        Canvas.SetLeft(DimensionBadge, left);
        Canvas.SetTop(DimensionBadge, Math.Max(4, top - 28));
    }
}
