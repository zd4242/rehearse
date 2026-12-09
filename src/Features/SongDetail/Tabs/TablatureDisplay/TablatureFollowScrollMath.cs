namespace Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

/// <summary>
/// Pure upper-third lookahead scroll math for following video playback inside
/// <see cref="TablatureCarouselControl"/>. Keeps the strip rock-steady while the active line is
/// comfortably inside the upper safe zone, and smoothly glides ahead before reaching the bottom.
/// </summary>
public static class TablatureFollowScrollMath
{
    public const double TopMarginFraction = 0.12;
    public const double LookaheadBottomFraction = 0.62;
    public const double PreferredTopFraction = 0.28;

    /// <summary>
    /// Returns the desired viewport-centre content Y if the carousel should scroll to keep the
    /// active line comfortably visible with lookahead, or <c>null</c> if it should stay put.
    /// </summary>
    public static double? ComputeTargetContentY(
        double viewportHeight,
        double currentContentY,
        double activeLineTopY,
        double activeLineBottomY,
        bool forceAlign)
    {
        if (viewportHeight <= 0)
            return null;

        var currentTop = currentContentY - viewportHeight / 2.0;
        var safeTop = currentTop + viewportHeight * TopMarginFraction;
        var safeBottom = currentTop + viewportHeight * LookaheadBottomFraction;

        if (!forceAlign)
        {
            var lineHeight = Math.Max(0, activeLineBottomY - activeLineTopY);
            var safeHeight = safeBottom - safeTop;

            if (lineHeight <= safeHeight)
            {
                if (activeLineTopY >= safeTop && activeLineBottomY <= safeBottom)
                    return null;
            }
            else
            {
                // When zoomed in very tightly so a single line is taller than the safe band,
                // keep the top of the line anchored near the upper margin.
                if (Math.Abs(activeLineTopY - safeTop) <= viewportHeight * 0.15)
                    return null;
            }
        }

        var desiredViewportTop = activeLineTopY - viewportHeight * PreferredTopFraction;
        return desiredViewportTop + viewportHeight / 2.0;
    }
}
