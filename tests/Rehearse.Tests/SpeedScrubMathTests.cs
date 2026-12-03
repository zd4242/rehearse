using Rehearse.Features.Shared;
using Rehearse.Features.Shared.MediaControls;

namespace Rehearse.Tests;

public class SpeedScrubMathTests
{
    [Fact]
    public void DragRightIncreasesRateAndDragLeftDecreasesRate()
    {
        var increased = SpeedScrubMath.AdvanceAccumulator(1.0, 20, isFine: false);
        var decreased = SpeedScrubMath.AdvanceAccumulator(1.0, -20, isFine: false);

        Assert.Equal(1.10, increased, precision: 6);
        Assert.Equal(0.90, decreased, precision: 6);
    }

    [Fact]
    public void FineDragUsesFinerSensitivity()
    {
        var normal = SpeedScrubMath.AdvanceAccumulator(1.0, 10, isFine: false);
        var fine = SpeedScrubMath.AdvanceAccumulator(1.0, 10, isFine: true);

        Assert.Equal(1.05, normal, precision: 6);
        Assert.Equal(1.01, fine, precision: 6);
    }

    [Fact]
    public void AdvanceAccumulatorClampsToPlaybackBounds()
    {
        var high = SpeedScrubMath.AdvanceAccumulator(1.9, 500, isFine: false);
        var low = SpeedScrubMath.AdvanceAccumulator(0.2, -500, isFine: false);

        Assert.Equal(PlaybackDefaults.MaxPlaybackRate, high);
        Assert.Equal(PlaybackDefaults.MinPlaybackRate, low);
    }

    [Theory]
    [InlineData(1.02, false, 1.00)]
    [InlineData(1.03, false, 1.05)]
    [InlineData(1.275, false, 1.30)]
    [InlineData(0.01, false, 0.10)]
    [InlineData(2.50, false, 2.00)]
    [InlineData(1.024, true, 1.02)]
    [InlineData(1.026, true, 1.03)]
    public void SnapRateRoundsToExpectedIncrementAndBounds(double raw, bool isFine, double expected)
    {
        Assert.Equal(expected, SpeedScrubMath.SnapRate(raw, isFine));
    }

    [Fact]
    public void NormalizeRateMapsBoundsToZeroAndOne()
    {
        Assert.Equal(0.0, SpeedScrubMath.NormalizeRate(PlaybackDefaults.MinPlaybackRate), precision: 6);
        Assert.Equal(1.0, SpeedScrubMath.NormalizeRate(PlaybackDefaults.MaxPlaybackRate), precision: 6);
        Assert.Equal(0.0, SpeedScrubMath.NormalizeRate(0.0), precision: 6);
        Assert.Equal(1.0, SpeedScrubMath.NormalizeRate(5.0), precision: 6);
    }
}
