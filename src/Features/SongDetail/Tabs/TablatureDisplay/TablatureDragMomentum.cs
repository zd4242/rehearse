namespace Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

/// <summary>
/// Tracks recent pointer samples during a manual drag and projects a subtle carry-over coast
/// distance on release. Pairing the projection with the carousel's exponential ease time constant
/// preserves release velocity without a jump or overshoot.
/// </summary>
public sealed class TablatureDragMomentum
{
    public const double SampleWindowMs = 80;
    public const double StaleSampleMs = 45;
    public const double MinSampleDurationMs = 1;
    public const double MinVelocityPxPerMs = 0.15;
    public const double MaxVelocityPxPerMs = 3.5;

    private readonly record struct Sample(Point Position, double TimestampMs);

    private readonly List<Sample> _samples = [];

    public void Reset(Point position, double timestampMs)
    {
        _samples.Clear();
        _samples.Add(new Sample(position, timestampMs));
    }

    public void Record(Point position, double timestampMs)
    {
        _samples.Add(new Sample(position, timestampMs));
        PruneOlderThan(timestampMs - SampleWindowMs);
    }

    public void Clear() => _samples.Clear();

    /// <summary>
    /// Computes the release velocity in pixels per millisecond from the recent sample window,
    /// returning zero if the pointer paused before release or moved too slowly.
    /// </summary>
    public Vector ComputeVelocityPxPerMs(Point releasePosition, double releaseTimeMs)
    {
        if (_samples.Count == 0)
            return default;

        var last = _samples[^1];
        if (releaseTimeMs - last.TimestampMs > StaleSampleMs)
            return default;

        PruneOlderThan(releaseTimeMs - SampleWindowMs);
        if (_samples.Count == 0)
            return default;

        var oldest = _samples[0];
        var dt = releaseTimeMs - oldest.TimestampMs;
        if (dt < MinSampleDurationMs)
            return default;

        var velocity = new Vector(
            (releasePosition.X - oldest.Position.X) / dt,
            (releasePosition.Y - oldest.Position.Y) / dt);
        var speed = velocity.Length;

        if (speed < MinVelocityPxPerMs)
            return default;

        if (speed > MaxVelocityPxPerMs)
            velocity *= MaxVelocityPxPerMs / speed;

        return velocity;
    }

    public Vector ProjectCoast(Point releasePosition, double releaseTimeMs, double timeConstantMs)
    {
        if (timeConstantMs <= 0)
            return default;

        return ComputeVelocityPxPerMs(releasePosition, releaseTimeMs) * timeConstantMs;
    }

    private void PruneOlderThan(double cutoffMs)
    {
        var removeCount = 0;
        while (removeCount < _samples.Count - 1 && _samples[removeCount].TimestampMs < cutoffMs)
        {
            removeCount++;
        }

        if (removeCount > 0)
            _samples.RemoveRange(0, removeCount);
    }
}
