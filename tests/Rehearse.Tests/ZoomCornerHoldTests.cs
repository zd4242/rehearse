using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Rehearse.Features.MainWindow;

namespace Rehearse.Tests;

public class ZoomCornerHoldTests
{
    [Fact]
    public void AnchorsCornerToTopRight()
    {
        var corner = new Border();
        _ = new ZoomCornerHold(corner);

        Assert.Equal(ZoomCornerHold.TopRight, corner.RenderTransformOrigin);
        Assert.IsType<ScaleTransform>(corner.RenderTransform);
    }

    [Fact]
    public void FollowsZoomImmediatelyWhenNotHovered()
    {
        var corner = new Border();
        var hold = new ZoomCornerHold(corner);
        var drawing = (ScaleTransform)corner.RenderTransform!;

        hold.ZoomChanged(1.5);

        Assert.Equal(1.0, drawing.ScaleX, precision: 6);
        Assert.Equal(1.0, drawing.ScaleY, precision: 6);
    }

    [Fact]
    public void HoldsDrawnSizeWhileHoveredAndCompensatesForZoom()
    {
        var corner = new Border();
        var hold = new ZoomCornerHold(corner);
        var drawing = (ScaleTransform)corner.RenderTransform!;

        hold.ZoomChanged(1.0);
        hold.Enter();
        hold.ZoomChanged(2.0);

        Assert.True(hold.IsHovered);
        Assert.Equal(0.5, drawing.ScaleX, precision: 6);
        Assert.Equal(0.5, drawing.ScaleY, precision: 6);

        hold.ZoomChanged(0.5);

        Assert.Equal(2.0, drawing.ScaleX, precision: 6);
        Assert.Equal(2.0, drawing.ScaleY, precision: 6);
    }

    [Fact]
    public void ReleasesHoldOnLeaveWhenNotAttachedToTopLevel()
    {
        var corner = new Border();
        var hold = new ZoomCornerHold(corner);
        var drawing = (ScaleTransform)corner.RenderTransform!;

        hold.ZoomChanged(1.0);
        hold.Enter();
        hold.ZoomChanged(1.5);
        Assert.Equal(1.0 / 1.5, drawing.ScaleX, precision: 6);

        hold.Leave();

        Assert.False(hold.IsHovered);
        Assert.Equal(1.0, drawing.ScaleX, precision: 6);
        Assert.Equal(1.0, drawing.ScaleY, precision: 6);
    }
}
