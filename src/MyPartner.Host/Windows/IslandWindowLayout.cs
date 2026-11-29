using MyPartner.Core.Island;
using MyPartner.Host.Interop;

namespace MyPartner.Host.Windows;

/// <summary>
/// Pure geometry helpers for sizing, positioning, and click-through hit-testing of <see cref="IslandWindow"/>.
/// </summary>
internal static class IslandWindowLayout
{
    public const double BaseCanvasWidthDip = 540.0;
    public const double BaseCanvasHeightDip = 520.0;

    /// <summary>
    /// Computes the physical pixel bounds of the centered, top-aligned bounded overshoot canvas
    /// (<c>540×520</c> DIP scaled by <paramref name="scalePercent"/> and monitor DPI scale).
    /// </summary>
    public static Win32Interop.RECT ComputeWindowBoundsPx(DisplayMonitorInfo monitor, int scalePercent)
    {
        ArgumentNullException.ThrowIfNull(monitor);

        double userScale = Math.Clamp(scalePercent, 85, 130) / 100.0;
        double dpiScale = monitor.DpiScale;

        int widthPx = Math.Max(1, (int)Math.Round(BaseCanvasWidthDip * userScale * dpiScale));
        int heightPx = Math.Max(1, (int)Math.Round(BaseCanvasHeightDip * userScale * dpiScale));

        int leftPx = monitor.PhysicalBounds.Left + (monitor.PhysicalBounds.Width - widthPx) / 2;
        int topPx = monitor.PhysicalBounds.Top;

        return new Win32Interop.RECT(leftPx, topPx, leftPx + widthPx, topPx + heightPx);
    }

    /// <summary>
    /// Returns <see langword="true"/> only when the Island is visible and the physical cursor
    /// falls inside at least one active UI-reported <see cref="HitRectDip"/>.
    /// </summary>
    public static bool ShouldInterceptCursor(
        int physicalCursorX,
        int physicalCursorY,
        int windowLeftPx,
        int windowTopPx,
        double dpiScale,
        IReadOnlyList<HitRectDip>? hitRects,
        bool isHidden)
    {
        if (isHidden || !double.IsFinite(dpiScale) || dpiScale <= 0)
        {
            return false;
        }

        return HitTestGeometry.IsPointInAnyDipRect(
            physicalCursorX,
            physicalCursorY,
            windowLeftPx,
            windowTopPx,
            dpiScale,
            hitRects);
    }

    /// <summary>
    /// Computes the physical bounding box enclosing all active <paramref name="hitRects"/>.
    /// </summary>
    public static bool TryComputeBoundingRectPx(
        int windowLeftPx,
        int windowTopPx,
        double dpiScale,
        IReadOnlyList<HitRectDip>? hitRects,
        out Win32Interop.RECT boundsPx)
    {
        boundsPx = default;
        if (hitRects is null || hitRects.Count == 0 || !double.IsFinite(dpiScale) || dpiScale <= 0)
        {
            return false;
        }

        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;

        for (int i = 0; i < hitRects.Count; i++)
        {
            HitRectDip r = hitRects[i];
            if (r.Width <= 0 || r.Height <= 0)
            {
                continue;
            }

            minX = Math.Min(minX, r.X);
            minY = Math.Min(minY, r.Y);
            maxX = Math.Max(maxX, r.X + r.Width);
            maxY = Math.Max(maxY, r.Y + r.Height);
        }

        if (!double.IsFinite(minX) || !double.IsFinite(minY) || !double.IsFinite(maxX) || !double.IsFinite(maxY))
        {
            return false;
        }

        int left = windowLeftPx + (int)Math.Floor(minX * dpiScale);
        int top = windowTopPx + (int)Math.Floor(minY * dpiScale);
        int right = windowLeftPx + (int)Math.Ceiling(maxX * dpiScale);
        int bottom = windowTopPx + (int)Math.Ceiling(maxY * dpiScale);

        if (right <= left || bottom <= top)
        {
            return false;
        }

        boundsPx = new Win32Interop.RECT(left, top, right, bottom);
        return true;
    }
}
