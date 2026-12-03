using Avalonia;
using Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

namespace Rehearse.Tests;

public class TablatureZoomTests
{
    [Theory]
    [InlineData(1, 1.1)]
    [InlineData(1.1, 1.2)]
    [InlineData(1.14, 1.2)]
    [InlineData(3.9, 4)]
    [InlineData(4, 4)]
    public void StepInMovesToNextLevel(double zoom, double expected) =>
        Assert.Equal(expected, TablatureZoom.StepIn(zoom));

    [Theory]
    [InlineData(4, 3.9)]
    [InlineData(1.24, 1.2)]
    [InlineData(1.1, 1)]
    [InlineData(1, 1)]
    public void StepOutMovesToPreviousLevel(double zoom, double expected) =>
        Assert.Equal(expected, TablatureZoom.StepOut(zoom));

    [Fact]
    public void WheelZoomStaysWithinLimits()
    {
        Assert.Equal(TablatureZoom.Max, TablatureZoom.ByWheelDelta(3.9, 5));
        Assert.Equal(TablatureZoom.Min, TablatureZoom.ByWheelDelta(1.1, -5));
    }

    [Fact]
    public void WheelZoomInThenOutReturnsCloseToStart()
    {
        var zoomed = TablatureZoom.ByWheelDelta(TablatureZoom.ByWheelDelta(1.5, 1), -1);

        Assert.Equal(1.5, zoomed, precision: 2);
    }

    [Fact]
    public void FittedPageCannotZoomOutFurther()
    {
        Assert.False(TablatureZoom.CanStepOut(TablatureZoom.Min));
        Assert.True(TablatureZoom.CanStepIn(TablatureZoom.Min));
        Assert.False(TablatureZoom.CanStepIn(TablatureZoom.Max));
    }

    [Fact]
    public void TwoPagesSharingViewportStayAtFullBrightness()
    {
        const double viewportHeight = 700;
        const double pageHeight = 518;

        // Carousel resting halfway between two pages: each page shows ~343px (~66%) in view.
        var upperPage = new Rect(0, -175, 400, pageHeight);
        var lowerPage = new Rect(0, 357, 400, pageHeight);

        Assert.Equal(1, TablatureZoom.PageOpacity(upperPage, viewportHeight, 1, isCarried: false));
        Assert.Equal(1, TablatureZoom.PageOpacity(lowerPage, viewportHeight, 1, isCarried: false));
    }

    [Fact]
    public void PeekingNeighbourIsGentlyDimmedButNotDark()
    {
        const double viewportHeight = 700;
        const double pageHeight = 518;

        // Standard peeking neighbour at the top edge (~15% visible).
        var peekingPage = new Rect(0, -441, 400, pageHeight);
        var opacity = TablatureZoom.PageOpacity(peekingPage, viewportHeight, 1, isCarried: false);

        Assert.InRange(opacity, 0.72, 0.9);
    }

    [Fact]
    public void ZoomedInOrCarriedPagesStayAtFullBrightness()
    {
        var peekingPage = new Rect(0, -441, 400, 518);

        Assert.Equal(1, TablatureZoom.PageOpacity(peekingPage, 700, 1.3, isCarried: false));
        Assert.Equal(1, TablatureZoom.PageOpacity(peekingPage, 700, 1, isCarried: true));
    }
}
