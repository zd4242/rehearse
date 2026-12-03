namespace Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

/// <summary>
/// Maps pointer displacement from a middle-click origin to a browser-style autoscroll velocity
/// with a central dead zone and progressive acceleration.
/// </summary>
public static class TablatureAutoScroll
{
    public const double DeadZoneRadius = 12;
    public const double LinearSpeedFactor = 2.5;
    public const double QuadraticSpeedFactor = 0.03;
    public const double MaxSpeedPxPerSecond = 3000;

    /// <summary>
    /// Returns viewport pan velocity in pixels per second. Positive Y scrolls downward through
    /// pages; positive X pans rightward when horizontal panning is available.
    /// </summary>
    public static Vector ComputeVelocityPxPerSecond(Point origin, Point pointer, bool allowHorizontal)
    {
        var dx = allowHorizontal ? pointer.X - origin.X : 0;
        var dy = pointer.Y - origin.Y;
        var distance = Math.Sqrt(dx * dx + dy * dy);

        if (distance <= DeadZoneRadius)
            return default;

        var effective = distance - DeadZoneRadius;
        var speed = Math.Min(
            MaxSpeedPxPerSecond,
            effective * LinearSpeedFactor + effective * effective * QuadraticSpeedFactor);

        var scale = speed / distance;
        return new Vector(dx * scale, dy * scale);
    }
}
