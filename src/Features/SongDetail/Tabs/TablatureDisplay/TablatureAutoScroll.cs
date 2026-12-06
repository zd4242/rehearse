using Rehearse.Core.Input;

namespace Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

/// <summary>
/// Maps pointer displacement from a middle-click origin to a browser-style autoscroll velocity
/// with a central dead zone and progressive acceleration.
/// </summary>
public static class TablatureAutoScroll
{
    public const double DeadZoneRadius = AutoScrollMath.DeadZoneRadius;
    public const double LinearSpeedFactor = AutoScrollMath.LinearSpeedFactor;
    public const double QuadraticSpeedFactor = AutoScrollMath.QuadraticSpeedFactor;
    public const double MaxSpeedPxPerSecond = AutoScrollMath.MaxSpeedPxPerSecond;

    /// <summary>
    /// Returns viewport pan velocity in pixels per second. Positive Y scrolls downward through
    /// pages; positive X pans rightward when horizontal panning is available.
    /// </summary>
    public static Vector ComputeVelocityPxPerSecond(Point origin, Point pointer, bool allowHorizontal) =>
        AutoScrollMath.ComputeVelocityPxPerSecond(origin, pointer, allowHorizontal);
}
