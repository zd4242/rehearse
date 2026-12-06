namespace Rehearse.Core.Input;

/// <summary>
/// Maps pointer displacement from a middle-click origin to a browser-style autoscroll velocity
/// with a central dead zone and progressive acceleration.
/// </summary>
public static class AutoScrollMath
{
    public const double DeadZoneRadius = 12;
    public const double LinearSpeedFactor = 2.5;
    public const double QuadraticSpeedFactor = 0.03;
    public const double MaxSpeedPxPerSecond = 3000;

    /// <summary>
    /// Returns viewport scroll velocity in pixels per second along the enabled axes.
    /// Positive X scrolls rightward; positive Y scrolls downward.
    /// </summary>
    public static Vector ComputeVelocityPxPerSecond(
        Point origin,
        Point pointer,
        bool allowHorizontal,
        bool allowVertical = true)
    {
        if (!allowHorizontal && !allowVertical)
            return default;

        var dx = allowHorizontal ? pointer.X - origin.X : 0;
        var dy = allowVertical ? pointer.Y - origin.Y : 0;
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
