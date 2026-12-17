namespace Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

/// <summary>
/// Zoom levels for tablature pages, relative to a page fitted to the viewport. There is no
/// zooming out below 100%: the fitted page is already whole, with its neighbours peeking in.
/// </summary>
public static class TablatureZoom
{
    public const double Min = 1;
    public const double Max = 4;
    public const double Step = 0.1;

    private const double _wheelFactorPerNotch = 1.1;
    private const double _tolerance = 0.001;
    private const double _neighbourOpacity = 0.72;
    private const double _fullBrightnessVisibleFraction = 0.5;
    private const double _dimFadeZoomRange = 0.25;

    public static double Clamp(double zoom) => Math.Clamp(zoom, Min, Max);

    public static bool IsZoomed(double zoom) => zoom > Min + _tolerance;

    public static bool CanStepIn(double zoom) => zoom < Max - _tolerance;

    public static bool CanStepOut(double zoom) => IsZoomed(zoom);

    public static double StepIn(double zoom)
    {
        var next = Math.Floor((zoom + _tolerance) / Step + 1) * Step;
        return Clamp(Math.Round(next, 2));
    }

    public static double StepOut(double zoom)
    {
        var previous = Math.Ceiling((zoom - _tolerance) / Step - 1) * Step;
        return Clamp(Math.Round(previous, 2));
    }

    /// <summary>
    /// Scales multiplicatively so each notch feels the same at any level, and rounds to whole
    /// percentages so the readout doesn't drift into long decimals.
    /// </summary>
    public static double ByWheelDelta(double zoom, double delta) =>
        Clamp(Math.Round(zoom * Math.Pow(_wheelFactorPerNotch, delta), 2));

    /// <summary>
    /// Computes page opacity from how much of the page is visible in the viewport, so two pages
    /// sharing the screen stay bright while small peeking edges remain gently dimmed.
    /// </summary>
    public static double PageOpacity(Rect pageRect, double viewportHeight, double zoom, bool isCarried)
    {
        if (isCarried)
            return 1;

        var neighbourDimming = Math.Clamp(1 - (zoom - Min) / _dimFadeZoomRange, 0, 1);
        if (neighbourDimming <= 0)
            return 1;

        var visibleHeight = Math.Max(0, Math.Min(pageRect.Bottom, viewportHeight) - Math.Max(pageRect.Top, 0));
        var referenceHeight = Math.Min(pageRect.Height, viewportHeight);
        var visibleFraction = referenceHeight > 0 ? visibleHeight / referenceHeight : 1;
        var edgeDimming = 1 - Math.Clamp(visibleFraction / _fullBrightnessVisibleFraction, 0, 1);

        return 1 - (1 - _neighbourOpacity) * neighbourDimming * edgeDimming;
    }
}
