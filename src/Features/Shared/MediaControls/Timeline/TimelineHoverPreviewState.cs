using Rehearse.Models;

namespace Rehearse.Features.Shared.MediaControls.Timeline;

public sealed record TimelineHoverPreviewState(
    double AnchorX,
    double TrackPadX,
    double ControlWidth,
    TimeSpan Time,
    bool ShowPreciseTime,
    bool IsBoundaryDrag,
    BoundaryEdge? DragEdge,
    LoopSection? PrimarySection,
    IReadOnlyList<LoopSection> OverlappingSections,
    LoopSectionGroup? HoveredGroup = null,
    TimeSpan? ActiveLoopDuration = null);

public readonly record struct TimelineZoomState(bool IsZoomed, double ZoomFactor);
