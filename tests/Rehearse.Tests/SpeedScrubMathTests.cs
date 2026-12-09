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

        Assert.Equal(PlaybackDefaults.NominalMaxPlaybackRate, high);
        Assert.Equal(PlaybackDefaults.MinPlaybackRate, low);
    }

    [Fact]
    public void AdvanceAccumulatorAcceleratesAboveNominalMaxAndIsPathIndependent()
    {
        const double max = PlaybackDefaults.BoostedMaxPlaybackRate;

        // 20px from 1.90x reaches 2.00x (20 * 0.005 = 0.10), remaining 20px advances in boost zone (20 * 0.015 = 0.30)
        var singleStepUp = SpeedScrubMath.AdvanceAccumulator(1.90, 40, isFine: false, maxRate: max);
        var splitStepUp = SpeedScrubMath.AdvanceAccumulator(
            SpeedScrubMath.AdvanceAccumulator(1.90, 20, isFine: false, maxRate: max),
            20,
            isFine: false,
            maxRate: max);

        Assert.Equal(2.30, singleStepUp, precision: 6);
        Assert.Equal(singleStepUp, splitStepUp, precision: 6);

        // Symmetric crossing back down across 2.00x
        var singleStepDown = SpeedScrubMath.AdvanceAccumulator(2.30, -40, isFine: false, maxRate: max);
        var splitStepDown = SpeedScrubMath.AdvanceAccumulator(
            SpeedScrubMath.AdvanceAccumulator(2.30, -20, isFine: false, maxRate: max),
            -20,
            isFine: false,
            maxRate: max);

        Assert.Equal(1.90, singleStepDown, precision: 6);
        Assert.Equal(singleStepDown, splitStepDown, precision: 6);

        // Fine drag also scales in the boost zone and clamps to boosted max
        var fineBoost = SpeedScrubMath.AdvanceAccumulator(2.00, 10, isFine: true, maxRate: max);
        var clampedHigh = SpeedScrubMath.AdvanceAccumulator(3.80, 500, isFine: false, maxRate: max);

        Assert.Equal(2.03, fineBoost, precision: 6);
        Assert.Equal(max, clampedHigh, precision: 6);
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

    [Theory]
    [InlineData(1.96, false, 1.95)]
    [InlineData(2.04, false, 2.00)]
    [InlineData(2.06, false, 2.10)]
    [InlineData(3.44, false, 3.40)]
    [InlineData(3.46, false, 3.50)]
    [InlineData(4.50, false, 4.00)]
    [InlineData(2.044, true, 2.04)]
    [InlineData(2.046, true, 2.05)]
    public void SnapRateUsesCoarserStepInBoostZoneUnlessFine(double raw, bool isFine, double expected)
    {
        Assert.Equal(expected, SpeedScrubMath.SnapRate(raw, isFine, maxRate: PlaybackDefaults.BoostedMaxPlaybackRate));
    }

    [Fact]
    public void StepRatePausesAtNominalMaxAndUsesLargerStepsInBoostZone()
    {
        const double max = PlaybackDefaults.BoostedMaxPlaybackRate;

        // Stepping upward from below 2.00x pauses at 2.00x instead of overshooting
        Assert.Equal(2.00, SpeedScrubMath.StepRate(1.95, 0.10, maxRate: max));
        // From 2.00x upward uses boosted step (2x baseDelta)
        Assert.Equal(2.20, SpeedScrubMath.StepRate(2.00, 0.10, maxRate: max));
        Assert.Equal(2.10, SpeedScrubMath.StepRate(2.00, 0.05, maxRate: max));
        // Stepping downward from slightly above 2.00x lands cleanly on 2.00x
        Assert.Equal(2.00, SpeedScrubMath.StepRate(2.10, -0.10, maxRate: max));
        // Stepping downward from 2.00x uses normal step
        Assert.Equal(1.90, SpeedScrubMath.StepRate(2.00, -0.10, maxRate: max));
        // Clamps to boosted max
        Assert.Equal(max, SpeedScrubMath.StepRate(3.95, 0.10, maxRate: max));
        // Nominal-only player stays capped at 2.00x
        Assert.Equal(PlaybackDefaults.NominalMaxPlaybackRate, SpeedScrubMath.StepRate(1.95, 0.10));
    }

    [Fact]
    public void NormalizeRateMapsBoundsToZeroAndOne()
    {
        Assert.Equal(0.0, SpeedScrubMath.NormalizeRate(PlaybackDefaults.MinPlaybackRate), precision: 6);
        Assert.Equal(1.0, SpeedScrubMath.NormalizeRate(PlaybackDefaults.NominalMaxPlaybackRate), precision: 6);
        Assert.Equal(0.0, SpeedScrubMath.NormalizeRate(0.0), precision: 6);
        Assert.Equal(1.0, SpeedScrubMath.NormalizeRate(5.0), precision: 6);
    }

    [Fact]
    public void NormalizeRateUsesPiecewiseNonLinearScaleWhenBoosted()
    {
        const double max = PlaybackDefaults.BoostedMaxPlaybackRate;

        Assert.Equal(0.0, SpeedScrubMath.NormalizeRate(PlaybackDefaults.MinPlaybackRate, maxRate: max), precision: 6);
        Assert.Equal(PlaybackDefaults.NominalPlaybackRateBarRatio, SpeedScrubMath.NormalizeRate(PlaybackDefaults.NominalMaxPlaybackRate, maxRate: max), precision: 6);
        Assert.Equal(1.0, SpeedScrubMath.NormalizeRate(max, maxRate: max), precision: 6);

        // Midpoint of boost zone (3.00x) sits halfway between NominalPlaybackRateBarRatio (0.75) and 1.0 -> 0.875
        Assert.Equal(0.875, SpeedScrubMath.NormalizeRate(3.0, maxRate: max), precision: 6);
    }
}
