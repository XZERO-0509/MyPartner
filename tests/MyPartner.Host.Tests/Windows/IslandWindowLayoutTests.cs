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
}
