using Avalonia;
using Rehearse.Core.Input;
using Xunit;

namespace Rehearse.Tests;

public class AutoScrollMathTests
{
    [Fact]
    public void ReturnsZeroWhenBothAxesDisabled()
    {
        var origin = new Point(100, 100);
        var velocity = AutoScrollMath.ComputeVelocityPxPerSecond(
            origin,
            new Point(300, 300),
            allowHorizontal: false,
            allowVertical: false);

        Assert.Equal(default, velocity);
    }

    [Fact]
    public void IgnoresVerticalOffsetWhenVerticalScrollDisabled()
    {
        var origin = new Point(200, 200);

        var verticalOnly = AutoScrollMath.ComputeVelocityPxPerSecond(
            origin,
            new Point(205, 400),
            allowHorizontal: true,
            allowVertical: false);
        Assert.Equal(default, verticalOnly);

        var diagonal = AutoScrollMath.ComputeVelocityPxPerSecond(
            origin,
            new Point(280, 400),
            allowHorizontal: true,
            allowVertical: false);
        var pureHorizontal = AutoScrollMath.ComputeVelocityPxPerSecond(
            origin,
            new Point(280, 200),
            allowHorizontal: true,
            allowVertical: false);

        Assert.Equal(pureHorizontal, diagonal);
        Assert.True(diagonal.X > 0);
        Assert.Equal(0, diagonal.Y);
    }
}
