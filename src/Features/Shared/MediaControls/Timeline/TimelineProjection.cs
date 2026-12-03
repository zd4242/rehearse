namespace Rehearse.Features.Shared.MediaControls.Timeline;

/// <summary>
/// Maps media time to pixels for one horizontal band of the timeline.
/// </summary>
public readonly record struct TimelineProjection(double X, double Width, double Start, double Span)
{
    public double Right => X + Width;
    public double End => Start + Span;

    public double XFromSeconds(double seconds) => X + (seconds - Start) / Span * Width;
    public double XFromTime(TimeSpan t) => XFromSeconds(t.TotalSeconds);
    public double SecondsFromX(double x) => Start + (x - X) / Width * Span;
    public TimeSpan TimeFromX(double x) => TimeSpan.FromSeconds(SecondsFromX(x));
    public double ClampX(double x) => Math.Clamp(x, X, Right);
    public bool ContainsX(double x) => x >= X && x <= Right;

    public bool Intersects(TimeSpan start, TimeSpan end) =>
        end.TotalSeconds >= Start && start.TotalSeconds <= End;

    /// <summary>
    /// Pixel extent of a time span clamped to the visible band. Sub-pixel spans that still
    /// intersect the viewport are widened inward so they remain visible without escaping the band.
    /// </summary>
    public (double X0, double X1) BarExtent(TimeSpan start, TimeSpan end, double minBarWidth = 1.0)
    {
        var x0 = ClampX(XFromTime(start));
        var x1 = ClampX(XFromTime(end));
        if (x1 - x0 >= minBarWidth)
            return (x0, x1);

        if (x0 + minBarWidth <= Right)
            return (x0, x0 + minBarWidth);

        return (Math.Max(X, Right - minBarWidth), Right);
    }
}
