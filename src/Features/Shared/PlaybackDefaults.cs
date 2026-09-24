namespace Rehearse.Features.Shared;

public static class PlaybackDefaults
{
    /// <summary>
    /// Starting volume, and the level unmuting falls back to when nothing was muted from.
    /// </summary>
    public const double Volume = 5;

    public const double MinPlaybackRate = 0.1;
    public const double MaxPlaybackRate = 2.0;
}
