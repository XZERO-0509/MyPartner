namespace MyPartner.Core.Island;

/// <summary>
/// Interactive hit-test rectangle expressed in window-local Device-Independent Pixels (DIPs).
/// </summary>
public sealed record HitRectDip(
    double X,
    double Y,
    double Width,
    double Height,
    double CornerRadius = 0,
    bool FlatTop = false,
    double NotchEarDip = 0,
    bool? IsIdle = null,
    bool? IsExpanded = null);

/// <summary>
/// Performs DPI-aware conversion from physical Win32 cursor coordinates to window-local DIPs
/// and tests containment against rounded-rectangle pill/card hit regions.
/// </summary>
public static class HitTestGeometry
{
    /// <summary>
    /// Converts a physical screen cursor coordinate into window-local DIPs and returns
    /// <see langword="true"/> if it falls inside any rounded rectangle in <paramref name="rects"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="dpiScale"/> is not positive and finite.</exception>
    public static bool IsPointInAnyDipRect(
        int physicalCursorX,
        int physicalCursorY,
        int windowLeftPx,
        int windowTopPx,
        double dpiScale,
        IReadOnlyList<HitRectDip>? rects)
    {
        if (!double.IsFinite(dpiScale) || dpiScale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dpiScale), "DPI scale must be a positive finite number.");
        }

        if (rects is null || rects.Count == 0)
        {
            return false;
        }

        double localDipX = (physicalCursorX - windowLeftPx) / dpiScale;
        double localDipY = (physicalCursorY - windowTopPx) / dpiScale;

        for (int i = 0; i < rects.Count; i++)
        {
            if (IsPointInRoundedRect(localDipX, localDipY, rects[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Tests whether a window-local DIP coordinate falls inside <paramref name="rect"/>,
    /// taking rounded corners into account so outer corner pixels click through cleanly.
    /// </summary>
    public static bool IsPointInRoundedRect(double dipX, double dipY, HitRectDip? rect)
    {
        if (rect is null ||
            !double.IsFinite(dipX) ||
            !double.IsFinite(dipY) ||
            !double.IsFinite(rect.X) ||
            !double.IsFinite(rect.Y) ||
            !double.IsFinite(rect.Width) ||
            !double.IsFinite(rect.Height) ||
            rect.Width <= 0 ||
            rect.Height <= 0)
        {
            return false;
        }

        double left = rect.X;
        double top = rect.Y;
        double right = rect.X + rect.Width;
        double bottom = rect.Y + rect.Height;

        if (dipX < left || dipX > right || dipY < top || dipY > bottom)
        {
            return false;
        }

        if (rect.FlatTop && rect.NotchEarDip > 0)
        {
            double ear = Math.Clamp(rect.NotchEarDip, 0.0, Math.Min(rect.Width / 3.0, rect.Height));
            double bodyLeft = left + ear;
            double bodyRight = right - ear;

            if (dipX < bodyLeft)
            {
                if (dipY > top + ear)
                {
                    return false;
                }

                double edx = dipX - left;
                double edy = dipY - (top + ear);
                return (edx * edx) + (edy * edy) >= ear * ear;
            }

            if (dipX > bodyRight)
            {
                if (dipY > top + ear)
                {
                    return false;
                }

                double edx = dipX - right;
                double edy = dipY - (top + ear);
                return (edx * edx) + (edy * edy) >= ear * ear;
            }

            double bodyRadius = double.IsFinite(rect.CornerRadius)
                ? Math.Clamp(rect.CornerRadius, 0.0, Math.Min(bodyRight - bodyLeft, rect.Height) / 2.0)
                : 0.0;
            if (bodyRadius <= 0.0)
            {
                return true;
            }

            double bInnerLeft = bodyLeft + bodyRadius;
            double bInnerRight = bodyRight - bodyRadius;
            double bInnerBottom = bottom - bodyRadius;

            if (dipX < bInnerLeft && dipY > bInnerBottom)
            {
                double bdx = dipX - bInnerLeft;
                double bdy = dipY - bInnerBottom;
                return (bdx * bdx) + (bdy * bdy) <= bodyRadius * bodyRadius;
            }

            if (dipX > bInnerRight && dipY > bInnerBottom)
            {
                double bdx = dipX - bInnerRight;
                double bdy = dipY - bInnerBottom;
                return (bdx * bdx) + (bdy * bdy) <= bodyRadius * bodyRadius;
            }

            return true;
        }

        double radius = double.IsFinite(rect.CornerRadius)
            ? Math.Clamp(rect.CornerRadius, 0.0, Math.Min(rect.Width, rect.Height) / 2.0)
            : 0.0;

        if (radius <= 0.0)
        {
            return true;
        }

        double innerLeft = left + radius;
        double innerRight = right - radius;
        double innerTop = top + radius;
        double innerBottom = bottom - radius;

        double cornerCenterX;
        double cornerCenterY;

        if (!rect.FlatTop && dipX < innerLeft && dipY < innerTop)
        {
            cornerCenterX = innerLeft;
            cornerCenterY = innerTop;
        }
        else if (!rect.FlatTop && dipX > innerRight && dipY < innerTop)
        {
            cornerCenterX = innerRight;
            cornerCenterY = innerTop;
        }
        else if (dipX < innerLeft && dipY > innerBottom)
        {
            cornerCenterX = innerLeft;
            cornerCenterY = innerBottom;
        }
        else if (dipX > innerRight && dipY > innerBottom)
        {
            cornerCenterX = innerRight;
            cornerCenterY = innerBottom;
        }
        else
        {
            return true;
        }

        double dx = dipX - cornerCenterX;
        double dy = dipY - cornerCenterY;
        return (dx * dx) + (dy * dy) <= radius * radius;
    }
}
