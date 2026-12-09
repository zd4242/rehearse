using Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

namespace Rehearse.Tests;

public class TablatureFollowScrollMathTests
{
    [Fact]
    public void ComputeTargetContentY_ReturnsNullWhenActiveLineInsideSafeZone()
    {
        // Viewport [0..1000] (centre = 500). Safe band is [120..620].
        var result = TablatureFollowScrollMath.ComputeTargetContentY(
            viewportHeight: 1000,
            currentContentY: 500,
            activeLineTopY: 200,
            activeLineBottomY: 360,
            forceAlign: false);

        Assert.Null(result);
    }

    [Fact]
    public void ComputeTargetContentY_ScrollsAheadWhenLineEntersLowerLookaheadZone()
    {
        // Viewport [0..1000] (centre = 500). Active line bottom at 700 exceeds 620 lookahead limit.
        var result = TablatureFollowScrollMath.ComputeTargetContentY(
            viewportHeight: 1000,
            currentContentY: 500,
            activeLineTopY: 560,
            activeLineBottomY: 700,
            forceAlign: false);

        Assert.NotNull(result);
        // Preferred top = 560 - 280 = 280 -> centre = 780.
        Assert.Equal(780.0, result!.Value, precision: 3);
    }

    [Fact]
    public void ComputeTargetContentY_ForceAlignsEvenInsideSafeZone()
    {
        var result = TablatureFollowScrollMath.ComputeTargetContentY(
            viewportHeight: 1000,
            currentContentY: 500,
            activeLineTopY: 400,
            activeLineBottomY: 520,
            forceAlign: true);

        Assert.NotNull(result);
        // Preferred top = 400 - 280 = 120 -> centre = 620.
        Assert.Equal(620.0, result!.Value, precision: 3);
    }

    [Fact]
    public void ComputeTargetContentY_ScrollsUpWhenLineIsAboveTopMargin()
    {
        // Viewport [500..1500] (centre = 1000). Active line top at 550 is above safeTop (620).
        var result = TablatureFollowScrollMath.ComputeTargetContentY(
            viewportHeight: 1000,
            currentContentY: 1000,
            activeLineTopY: 550,
            activeLineBottomY: 680,
            forceAlign: false);

        Assert.NotNull(result);
        Assert.Equal(550 - 280 + 500, result!.Value, precision: 3);
    }
}
