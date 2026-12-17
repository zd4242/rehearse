using Rehearse.Models;

namespace Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

/// <summary>
/// Snapshot of the currently active tablature line and playback anchor used by
/// <see cref="TablatureCarouselControl"/> to draw the active-line highlight and smoothly
/// extrapolated playhead at monitor refresh rate.
/// </summary>
public sealed record TablaturePlaybackOverlay(
    int PageIndex,
    int LineIndex,
    double NormalizedTopY,
    double NormalizedBottomY,
    double NormalizedLeftX,
    double NormalizedRightX,
    double EffectiveStartSeconds,
    double EffectiveEndSeconds,
    double AnchorVideoSeconds,
    long AnchorStopwatchTicks,
    bool IsPlaying,
    double PlaybackRate,
    IReadOnlyList<TablaturePlayheadKeyframe>? PlayheadKeyframes);

public sealed record TablatureFollowScrollRequest(
    int PageIndex,
    double NormalizedTopY,
    double NormalizedBottomY,
    bool ForceAlign,
    bool IsJump);
