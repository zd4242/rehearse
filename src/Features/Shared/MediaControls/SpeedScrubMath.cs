namespace Rehearse.Features.Shared.MediaControls;

/// <summary>
/// Pure math helpers for horizontal click-and-drag playback speed scrubbing.
/// </summary>
public static class SpeedScrubMath
{
    public const double NormalRatePerPx = 0.005;
    public const double FineRatePerPx = 0.001;
    public const double NormalStep = 0.05;
    public const double FineStep = 0.01;
    public const double DefaultRate = 1.0;

    /// <summary>
    /// Advances an unsnapped drag accumulator by <paramref name="deltaX"/> pixels and clamps it
    /// to [<paramref name="minRate"/>, <paramref name="maxRate"/>].
    /// </summary>
    public static double AdvanceAccumulator(
        double currentAccumulator,
        double deltaX,
        bool isFine,
        double minRate = PlaybackDefaults.MinPlaybackRate,
        double maxRate = PlaybackDefaults.MaxPlaybackRate)
    {
        var sensitivity = isFine ? FineRatePerPx : NormalRatePerPx;
        return Math.Clamp(currentAccumulator + deltaX * sensitivity, minRate, maxRate);
    }

    /// <summary>
    /// Snaps a playback rate to the nearest step increment, clamped to
    /// [<paramref name="minRate"/>, <paramref name="maxRate"/>] and rounded to 2 decimal places.
    /// </summary>
    public static double SnapRate(
        double rate,
        bool isFine,
        double minRate = PlaybackDefaults.MinPlaybackRate,
        double maxRate = PlaybackDefaults.MaxPlaybackRate)
    {
        var step = isFine ? FineStep : NormalStep;
        var scaled = Math.Round(rate / step, 6, MidpointRounding.AwayFromZero);
        var snapped = Math.Round(scaled, MidpointRounding.AwayFromZero) * step;
        var clamped = Math.Clamp(snapped, minRate, maxRate);
        return Math.Round(clamped, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Normalizes a rate to [0, 1] within [<paramref name="minRate"/>, <paramref name="maxRate"/>]
    /// for rendering the subtle progress bar fill inside the capsule.
    /// </summary>
    public static double NormalizeRate(
        double rate,
        double minRate = PlaybackDefaults.MinPlaybackRate,
        double maxRate = PlaybackDefaults.MaxPlaybackRate)
    {
        if (maxRate <= minRate)
            return 0.0;

        return Math.Clamp((rate - minRate) / (maxRate - minRate), 0.0, 1.0);
    }
}
