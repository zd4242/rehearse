namespace Rehearse.Features.Shared;

public static class PlaybackDefaults
{
    /// <summary>
    /// Starting volume, and the level unmuting falls back to when nothing was muted from.
    /// </summary>
    public const double Volume = 5;
    public const double NominalMaxVolume = 100.0;
    public const double BoostedMaxVolume = 200.0;
    public const double NominalVolumeSliderPosition = 75.0;

    public const double MinPlaybackRate = 0.1;
    public const double NominalMaxPlaybackRate = 2.0;
    public const double BoostedMaxPlaybackRate = 4.0;
    public const double NominalPlaybackRateBarRatio = 0.75;
}
