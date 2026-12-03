using Rehearse.Features.Shared.MediaControls.Timeline;
using Rehearse.Models;

namespace Rehearse.Tests;

public class TimelineAnimationStateTests
{
    [Fact]
    public void ConvergesToTargetAndStopsTickingWhenIdle()
    {
        var anim = new TimelineAnimationState
        {
            TrackHoverTarget = 1.0,
            HoverPreviewTarget = 1.0,
        };

        Assert.True(anim.NeedsTick());

        bool stillMoving = true;
        for (int i = 0; i < 60 && stillMoving; i++)
            stillMoving = anim.Tick(0.016);

        Assert.False(stillMoving);
        Assert.Equal(1.0, anim.TrackHoverT, precision: 4);
        Assert.Equal(1.0, anim.HoverPreviewAlpha, precision: 4);
        Assert.False(anim.NeedsTick());
    }

    [Fact]
    public void FrameRateIndependentSmoothingMatchesAcrossStepSizes()
    {
        var fine = new TimelineAnimationState { TrackHoverTarget = 1.0 };
        var coarse = new TimelineAnimationState { TrackHoverTarget = 1.0 };

        // Advance both by 64ms using 4x16ms vs 2x32ms steps.
        for (int i = 0; i < 4; i++)
            fine.Tick(0.016);

        for (int i = 0; i < 2; i++)
            coarse.Tick(0.032);

        Assert.Equal(fine.TrackHoverT, coarse.TrackHoverT, precision: 3);
    }

    [Fact]
    public void CrossSectionHoverSweepsSmoothlySimultaneously()
    {
        var a = new LoopSection { Name = "A" };
        var b = new LoopSection { Name = "B" };
        var anim = new TimelineAnimationState();

        anim.SetHoveredSections([a]);
        for (int i = 0; i < 30; i++)
            anim.Tick(0.016);

        Assert.Equal(1.0, anim.GetSectionHoverT(a), precision: 3);
        Assert.Equal(0.0, anim.GetSectionHoverT(b), precision: 3);

        // Move pointer from A to B: after one frame, A eases down while B eases up.
        anim.SetHoveredSections([b]);
        anim.Tick(0.016);

        Assert.InRange(anim.GetSectionHoverT(a), 0.1, 0.9);
        Assert.InRange(anim.GetSectionHoverT(b), 0.1, 0.9);

        // After settling, A is pruned back to 0 and B reaches 1.
        for (int i = 0; i < 40; i++)
            anim.Tick(0.016);

        Assert.Equal(0.0, anim.GetSectionHoverT(a), precision: 4);
        Assert.Equal(1.0, anim.GetSectionHoverT(b), precision: 4);
    }

    [Fact]
    public void DownbeatGlowLastsLongerThanNormalTickGlow()
    {
        var normal = new TimelineAnimationState();
        var downbeat = new TimelineAnimationState();

        normal.TriggerGlow(isDownbeat: false);
        downbeat.TriggerGlow(isDownbeat: true);

        for (int i = 0; i < 11; i++)
        {
            normal.Tick(0.016);
            downbeat.Tick(0.016);
        }

        Assert.Equal(0.0, normal.GlowIntensity, precision: 4);
        Assert.True(downbeat.GlowIntensity > 0.1);
    }
}
