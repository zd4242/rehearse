namespace Rehearse.Features.Shared.MediaControls;

/// <summary>
/// Pure math helpers for horizontal click-and-drag playback speed scrubbing and non-linear boost scaling.
/// </summary>
public static class SpeedScrubMath
{
    public const double NormalRatePerPx = 0.005;
    public const double FineRatePerPx = 0.001;
    public const double BoostNormalRatePerPx = 0.015;
    public const double BoostFineRatePerPx = 0.003;
    public const double NormalStep = 0.05;
    public const double BoostNormalStep = 0.10;
    public const double FineStep = 0.01;
    public const double BoostStepMultiplier = 2.0;
    public const double DefaultRate = 1.0;

    /// <summary>
    /// Advances an unsnapped drag accumulator by <paramref name="deltaX"/> pixels and clamps it
    /// to [<paramref name="minRate"/>, <paramref name="maxRate"/>]. Above the nominal 2.00x max,
    /// drag sensitivity increases so high speeds remain comfortable to scrub without losing
    /// precision in the normal practice range.
    /// </summary>
    public static double AdvanceAccumulator(
        double currentAccumulator,
        double deltaX,
        bool isFine,
        double minRate = PlaybackDefaults.MinPlaybackRate,
        double maxRate = PlaybackDefaults.NominalMaxPlaybackRate)
    {
        var baseSensitivity = isFine ? FineRatePerPx : NormalRatePerPx;
        var nominal = PlaybackDefaults.NominalMaxPlaybackRate;
        if (maxRate <= nominal || Math.Abs(deltaX) < 1e-9)
            return Math.Clamp(currentAccumulator + deltaX * baseSensitivity, minRate, maxRate);

        var boostSensitivity = isFine ? BoostFineRatePerPx : BoostNormalRatePerPx;
        var clampedCurrent = Math.Clamp(currentAccumulator, minRate, maxRate);

        if (deltaX > 0)
        {
            if (clampedCurrent >= nominal)
                return Math.Clamp(clampedCurrent + deltaX * boostSensitivity, minRate, maxRate);

            var pxToNominal = (nominal - clampedCurrent) / baseSensitivity;
            if (deltaX <= pxToNominal)
                return Math.Clamp(clampedCurrent + deltaX * baseSensitivity, minRate, maxRate);

            var remainingPx = deltaX - pxToNominal;
            return Math.Clamp(nominal + remainingPx * boostSensitivity, minRate, maxRate);
        }

        if (clampedCurrent <= nominal)
            return Math.Clamp(clampedCurrent + deltaX * baseSensitivity, minRate, maxRate);

        var pxBackToNominal = (clampedCurrent - nominal) / boostSensitivity;
        if (-deltaX <= pxBackToNominal)
            return Math.Clamp(clampedCurrent + deltaX * boostSensitivity, minRate, maxRate);

        var remainingBackPx = -deltaX - pxBackToNominal;
        return Math.Clamp(nominal - remainingBackPx * baseSensitivity, minRate, maxRate);
    }

    /// <summary>
    /// Snaps a playback rate to the nearest step increment, clamped to
    /// [<paramref name="minRate"/>, <paramref name="maxRate"/>] and rounded to 2 decimal places.
    /// </summary>
    public static double SnapRate(
        double rate,
        bool isFine,
        double minRate = PlaybackDefaults.MinPlaybackRate,
        double maxRate = PlaybackDefaults.NominalMaxPlaybackRate)
    {
        var step = isFine
            ? FineStep
            : maxRate > PlaybackDefaults.NominalMaxPlaybackRate && rate > PlaybackDefaults.NominalMaxPlaybackRate
                ? BoostNormalStep
                : NormalStep;
        var scaled = Math.Round(rate / step, 6, MidpointRounding.AwayFromZero);
        var snapped = Math.Round(scaled, MidpointRounding.AwayFromZero) * step;
        var clamped = Math.Clamp(snapped, minRate, maxRate);
        return Math.Round(clamped, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Steps a playback rate by <paramref name="baseDelta"/> (buttons, hotkeys, scroll wheel).
    /// When boosted speeds are available, stepping pauses cleanly at the nominal 2.00x boundary
    /// and uses larger steps in the boost zone.
    /// </summary>
    public static double StepRate(
        double currentRate,
        double baseDelta,
        double minRate = PlaybackDefaults.MinPlaybackRate,
        double maxRate = PlaybackDefaults.NominalMaxPlaybackRate)
    {
        var nominal = PlaybackDefaults.NominalMaxPlaybackRate;
        if (maxRate <= nominal)
            return Math.Round(Math.Clamp(currentRate + baseDelta, minRate, maxRate), 2, MidpointRounding.AwayFromZero);

        double next;
        if (baseDelta > 0)
        {
            if (currentRate < nominal)
            {
                next = currentRate + baseDelta;
                if (next > nominal)
                    next = nominal;
            }
            else
            {
                next = currentRate + baseDelta * BoostStepMultiplier;
            }
        }
        else if (baseDelta < 0)
        {
            if (currentRate > nominal)
            {
                next = currentRate + baseDelta * BoostStepMultiplier;
                if (next < nominal)
                    next = nominal;
            }
            else
            {
                next = currentRate + baseDelta;
            }
        }
        else
        {
            next = currentRate;
        }

        return Math.Round(Math.Clamp(next, minRate, maxRate), 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Normalizes a rate to [0, 1] within [<paramref name="minRate"/>, <paramref name="maxRate"/>]
    /// for rendering the progress bar fill inside the capsule. When boosted speeds are enabled,
    /// the normal range occupies [0, NominalPlaybackRateBarRatio] and the boost zone occupies the remainder.
    /// </summary>
    public static double NormalizeRate(
        double rate,
        double minRate = PlaybackDefaults.MinPlaybackRate,
        double maxRate = PlaybackDefaults.NominalMaxPlaybackRate)
    {
        if (maxRate <= minRate)
            return 0.0;

        var nominal = PlaybackDefaults.NominalMaxPlaybackRate;
        if (maxRate <= nominal)
            return Math.Clamp((rate - minRate) / (maxRate - minRate), 0.0, 1.0);

        var clamped = Math.Clamp(rate, minRate, maxRate);
        var nominalRatio = PlaybackDefaults.NominalPlaybackRateBarRatio;
        if (clamped <= nominal)
            return (clamped - minRate) / (nominal - minRate) * nominalRatio;

        return nominalRatio + (clamped - nominal) / (maxRate - nominal) * (1.0 - nominalRatio);
    }
}
