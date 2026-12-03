using Avalonia;
using Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

namespace Rehearse.Tests;

public class TablatureCarouselMotionTests
{
    [Fact]
    public void DragMomentumProjectsVelocityContinuously()
    {
        var tracker = new TablatureDragMomentum();
        tracker.Reset(new Point(100, 200), 0);
        tracker.Record(new Point(100, 180), 20);
        tracker.Record(new Point(100, 160), 40);
        tracker.Record(new Point(100, 140), 60);

        var velocity = tracker.ComputeVelocityPxPerMs(new Point(100, 140), 60);
        Assert.Equal(0, velocity.X, precision: 4);
        Assert.Equal(-1.0, velocity.Y, precision: 4);

        var coast = tracker.ProjectCoast(new Point(100, 140), 60, timeConstantMs: 70);
        Assert.Equal(0, coast.X, precision: 4);
        Assert.Equal(-70, coast.Y, precision: 4);
    }

    [Fact]
    public void DragMomentumReturnsZeroWhenPointerPausedBeforeRelease()
    {
        var tracker = new TablatureDragMomentum();
        tracker.Reset(new Point(0, 0), 0);
        tracker.Record(new Point(0, -100), 50);

        var coast = tracker.ProjectCoast(
            new Point(0, -100),
            50 + TablatureDragMomentum.StaleSampleMs + 1,
            timeConstantMs: 70);

        Assert.Equal(default, coast);
    }

    [Fact]
    public void DragMomentumIgnoresVerySlowDeliberateDrags()
    {
        var tracker = new TablatureDragMomentum();
        tracker.Reset(new Point(0, 0), 0);
        tracker.Record(new Point(0, -4), 40);
        tracker.Record(new Point(0, -8), 80);

        var velocity = tracker.ComputeVelocityPxPerMs(new Point(0, -8), 80);
        Assert.Equal(default, velocity);
    }

    [Fact]
    public void DragMomentumCapsExtremeFlickVelocity()
    {
        var tracker = new TablatureDragMomentum();
        tracker.Reset(new Point(0, 0), 0);
        tracker.Record(new Point(300, -400), 20);

        var velocity = tracker.ComputeVelocityPxPerMs(new Point(300, -400), 20);
        Assert.Equal(TablatureDragMomentum.MaxVelocityPxPerMs, velocity.Length, precision: 4);
        Assert.True(velocity.X > 0);
        Assert.True(velocity.Y < 0);
    }

    [Fact]
    public void DragMomentumUsesOnlyRecentWindowSamples()
    {
        var tracker = new TablatureDragMomentum();
        tracker.Reset(new Point(0, 0), 0);
        tracker.Record(new Point(0, 200), 50);
        tracker.Record(new Point(0, 200), 150);
        tracker.Record(new Point(0, 150), 175);
        tracker.Record(new Point(0, 100), 200);

        // Samples from the old downward move at t=0..50 are outside the 80ms window.
        var velocity = tracker.ComputeVelocityPxPerMs(new Point(0, 100), 200);
        Assert.Equal(-2.0, velocity.Y, precision: 4);
    }

    [Fact]
    public void AutoScrollIsZeroInsideDeadZone()
    {
        var origin = new Point(200, 200);
        var inside = new Point(200 + TablatureAutoScroll.DeadZoneRadius * 0.5, 200 + TablatureAutoScroll.DeadZoneRadius * 0.5);

        Assert.Equal(default, TablatureAutoScroll.ComputeVelocityPxPerSecond(origin, origin, allowHorizontal: true));
        Assert.Equal(default, TablatureAutoScroll.ComputeVelocityPxPerSecond(origin, inside, allowHorizontal: true));
    }

    [Fact]
    public void AutoScrollDirectionMatchesCursorRelativeToOrigin()
    {
        var origin = new Point(200, 200);

        var down = TablatureAutoScroll.ComputeVelocityPxPerSecond(origin, new Point(200, 260), allowHorizontal: false);
        var up = TablatureAutoScroll.ComputeVelocityPxPerSecond(origin, new Point(200, 140), allowHorizontal: false);
        var right = TablatureAutoScroll.ComputeVelocityPxPerSecond(origin, new Point(260, 200), allowHorizontal: true);
        var left = TablatureAutoScroll.ComputeVelocityPxPerSecond(origin, new Point(140, 200), allowHorizontal: true);

        Assert.True(down.Y > 0);
        Assert.Equal(0, down.X);
        Assert.True(up.Y < 0);
        Assert.True(right.X > 0);
        Assert.Equal(0, right.Y);
        Assert.True(left.X < 0);
    }

    [Fact]
    public void AutoScrollIgnoresHorizontalOffsetWhenHorizontalPanDisabled()
    {
        var origin = new Point(200, 200);

        var sidewaysOnly = TablatureAutoScroll.ComputeVelocityPxPerSecond(origin, new Point(400, 205), allowHorizontal: false);
        Assert.Equal(default, sidewaysOnly);

        var diagonal = TablatureAutoScroll.ComputeVelocityPxPerSecond(origin, new Point(400, 260), allowHorizontal: false);
        var pureVertical = TablatureAutoScroll.ComputeVelocityPxPerSecond(origin, new Point(200, 260), allowHorizontal: false);
        Assert.Equal(pureVertical, diagonal);
    }

    [Fact]
    public void AutoScrollAcceleratesProgressivelyAndCapsAtMaxSpeed()
    {
        var origin = new Point(200, 200);
        var near = TablatureAutoScroll.ComputeVelocityPxPerSecond(origin, new Point(200, 240), allowHorizontal: false);
        var medium = TablatureAutoScroll.ComputeVelocityPxPerSecond(origin, new Point(200, 320), allowHorizontal: false);
        var far = TablatureAutoScroll.ComputeVelocityPxPerSecond(origin, new Point(200, 2000), allowHorizontal: false);

        Assert.True(near.Y > 0);
        Assert.True(medium.Y > near.Y * 3);
        Assert.Equal(TablatureAutoScroll.MaxSpeedPxPerSecond, far.Y, precision: 4);
    }
}
