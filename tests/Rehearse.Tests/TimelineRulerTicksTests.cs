using Rehearse.Features.Shared.MediaControls.Timeline;

namespace Rehearse.Tests;

public class TimelineRulerTicksTests
{
    [Fact]
    public void ChooseStepSelectsReadableMajorSpacingAcrossZoomLevels()
    {
        var (fullStep, fullSub) = TimelineRulerTicks.ChooseStep(visibleSpanSeconds: 300, trackWidthPx: 900);
        var (midStep, midSub) = TimelineRulerTicks.ChooseStep(visibleSpanSeconds: 25, trackWidthPx: 900);
        var (tightStep, tightSub) = TimelineRulerTicks.ChooseStep(visibleSpanSeconds: 2.0, trackWidthPx: 900);

        Assert.Equal(30.0, fullStep);
        Assert.True(fullSub >= 2);

        Assert.True(midStep is 2.0 or 5.0);
        Assert.True(midSub >= 2);

        Assert.True(tightStep < 1.0);
        Assert.True(tightSub >= 2);
    }

    [Fact]
    public void ComputeTicksProducesMajorLabelsAndMinorTicksInsideViewport()
    {
        var ticks = TimelineRulerTicks.ComputeTicks(
            viewStartSeconds: 10.0,
            viewSpanSeconds: 40.0,
            durationSeconds: 180.0,
            trackWidthPx: 800.0);

        Assert.NotEmpty(ticks);
        Assert.All(ticks, t =>
        {
            Assert.InRange(t.Seconds, 9.999, 50.001);
            if (t.IsMajor)
                Assert.False(string.IsNullOrWhiteSpace(t.Label));
            else
                Assert.Null(t.Label);
        });

        Assert.Contains(ticks, t => t.IsMajor && t.Label == "0:10");
        Assert.Contains(ticks, t => t.IsMajor && t.Label == "0:50");
    }

    [Fact]
    public void FormatTickLabelShowsFractionalSecondsWhenZoomedTight()
    {
        Assert.Equal("0:12.5", TimelineRulerTicks.FormatTickLabel(12.5, majorStepSeconds: 0.5));
        Assert.Equal("1:05", TimelineRulerTicks.FormatTickLabel(65.0, majorStepSeconds: 5.0));
    }
}
