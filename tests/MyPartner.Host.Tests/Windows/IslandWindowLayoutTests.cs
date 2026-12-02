using MyPartner.Core.Island;
using MyPartner.Host.Interop;
using MyPartner.Host.Windows;
using Xunit;

namespace MyPartner.Host.Tests.Windows;

public sealed class IslandWindowLayoutTests
{
    [Fact]
    public void ComputeWindowBoundsPx_CentersTopAlignedScaledCanvasAcrossDpis()
    {
        var monitor = new DisplayMonitorInfo(
            Id: @"\\.\DISPLAY2",
            Name: "Secondary 4K",
            IsPrimary: false,
            Handle: new nint(1002),
            PhysicalBounds: new Win32Interop.RECT(1920, 0, 5760, 2160),
            PhysicalWorkArea: new Win32Interop.RECT(1920, 0, 5760, 2160),
            DpiX: 144,
            DpiY: 144);

        // 120% scale on 1.5x DPI => width = 540 * 1.2 * 1.5 = 972px, height = 520 * 1.2 * 1.5 = 936px
        Win32Interop.RECT bounds = IslandWindowLayout.ComputeWindowBoundsPx(monitor, scalePercent: 120);

        Assert.Equal(972, bounds.Width);
        Assert.Equal(936, bounds.Height);
        Assert.Equal(1920 + (3840 - 972) / 2, bounds.Left);
        Assert.Equal(0, bounds.Top);
    }

    [Fact]
    public void HitTestAndDragScope_AllowsOnlyInsideActiveNonHiddenHitRects()
    {
        var rects = new[]
        {
            new HitRectDip(200, 10, 140, 34, CornerRadius: 17),
        };

        // At 150% DPI, window origin (1000, 0):
        // Cursor at DIP (270, 25) => physical (1000 + 405, 38)
        Assert.True(IslandWindowLayout.ShouldInterceptCursor(
            physicalCursorX: 1405,
            physicalCursorY: 38,
            windowLeftPx: 1000,
            windowTopPx: 0,
            dpiScale: 1.5,
            hitRects: rects,
            isHidden: false));

        // Outside pill at top-right edge (Windows 11 Snap Layouts / browser tab strip) stays transparent
        Assert.False(IslandWindowLayout.ShouldInterceptCursor(
            physicalCursorX: 1020,
            physicalCursorY: 10,
            windowLeftPx: 1000,
            windowTopPx: 0,
            dpiScale: 1.5,
            hitRects: rects,
            isHidden: false));

        // When hidden (fullscreen or manual hide), never intercepts drag-over or clicks
        Assert.False(IslandWindowLayout.ShouldInterceptCursor(
            physicalCursorX: 1405,
            physicalCursorY: 38,
            windowLeftPx: 1000,
            windowTopPx: 0,
            dpiScale: 1.5,
            hitRects: rects,
            isHidden: true));
    }

    [Fact]
    public void TryComputeBoundingRectPx_InvalidOrEmptyInputs_ReturnsFalse()
    {
        var validRects = new[] { new HitRectDip(10, 10, 100, 30, CornerRadius: 15) };

        Assert.False(IslandWindowLayout.TryComputeBoundingRectPx(0, 0, 1.0, null, out _));
        Assert.False(IslandWindowLayout.TryComputeBoundingRectPx(0, 0, 1.0, [], out _));
        Assert.False(IslandWindowLayout.TryComputeBoundingRectPx(0, 0, 0.0, validRects, out _));
        Assert.False(IslandWindowLayout.TryComputeBoundingRectPx(0, 0, -1.25, validRects, out _));
        Assert.False(IslandWindowLayout.TryComputeBoundingRectPx(0, 0, double.NaN, validRects, out _));
        Assert.False(IslandWindowLayout.TryComputeBoundingRectPx(0, 0, double.PositiveInfinity, validRects, out _));

        var degenerateRects = new[]
        {
            new HitRectDip(10, 10, 0, 30),
            new HitRectDip(20, 20, 40, -5),
        };
        Assert.False(IslandWindowLayout.TryComputeBoundingRectPx(0, 0, 1.0, degenerateRects, out _));
    }

    [Fact]
    public void TryComputeBoundingRectPx_ComputesMultiMonitorAndFractionalDpiUnionBounds()
    {
        // Primary + SplitBubble rects with one degenerate rect that must be ignored.
        // Fractional DIP coords under 125% DPI (1.25) on a left-side secondary monitor at (-1920, -200).
        var rects = new[]
        {
            new HitRectDip(180.4, 10.2, 160.2, 34.3, CornerRadius: 17),
            new HitRectDip(350.0, 12.0, 44.5, 30.1, CornerRadius: 15),
            new HitRectDip(0, 0, 0, 10),
        };

        bool ok = IslandWindowLayout.TryComputeBoundingRectPx(
            windowLeftPx: -1920,
            windowTopPx: -200,
            dpiScale: 1.25,
            hitRects: rects,
            out Win32Interop.RECT boundsPx);

        Assert.True(ok);
        // minX = 180.4 => Floor(180.4 * 1.25 = 225.5) = 225 => -1920 + 225 = -1695
        // minY = 10.2  => Floor(10.2 * 1.25 = 12.75) = 12 => -200 + 12 = -188
        // maxX = 394.5 => Ceiling(394.5 * 1.25 = 493.125) = 494 => -1920 + 494 = -1426
        // maxY = 44.5  => Ceiling(44.5 * 1.25 = 55.625) = 56 => -200 + 56 = -144
        Assert.Equal(-1695, boundsPx.Left);
        Assert.Equal(-188, boundsPx.Top);
        Assert.Equal(-1426, boundsPx.Right);
        Assert.Equal(-144, boundsPx.Bottom);
    }
}
