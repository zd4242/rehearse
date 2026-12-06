using Rehearse.Models;

namespace Rehearse.Features.Shared.MediaControls.Timeline;

public readonly record struct TimelineSectionPlacement(
    LoopSection Section,
    int Lane,
    double X0,
    double X1,
    double Top,
    double Height)
{
    public Rect Bounds => new(X0, Top, Math.Max(0, X1 - X0), Height);
}

public readonly record struct TimelineGroupRowPlacement(
    LoopSectionGroup Group,
    TimeSpan StartTime,
    TimeSpan EndTime,
    int Row);

public readonly record struct TimelineGroupBracketHit(
    LoopSectionGroup Group,
    Rect Bounds);

public readonly record struct TimelineTrackMetrics(
    int LaneCount,
    double BaseTrackHeight,
    double TrackTop,
    double TrackHeight,
    double LaneHeight,
    double LaneGap);

/// <summary>
/// Assigns loop sections to adaptive swimlanes and computes non-muddy segment geometry with
/// YouTube-style divider gaps between touching segments.
/// </summary>
public static class TimelineSectionLayout
{
    public const int MaxLanes = 3;
    public const double AdjacentGapPx = 2.5;
    public const double MinWidthForGapInsetPx = 3.0;
    private const double _touchEpsilonSeconds = 1e-4;

    /// <summary>
    /// Assigns valid sections to swimlanes. When <paramref name="previousLanes"/> is supplied,
    /// stationary sections keep their previous lanes and <paramref name="activeSection"/> is placed
    /// afterward so editing one section never causes unrelated sections to flicker between lanes.
    /// </summary>
    public static (Dictionary<LoopSection, int> Lanes, int LaneCount) AssignLanes(
        IReadOnlyList<LoopSection> sections,
        IReadOnlyDictionary<LoopSection, int>? previousLanes = null,
        LoopSection? activeSection = null)
    {
        var lanes = new Dictionary<LoopSection, int>(sections.Count);
        var valid = new List<LoopSection>(sections.Count);

        for (int i = 0; i < sections.Count; i++)
        {
            var s = sections[i];
            if (s.StartTime.HasValue && s.EndTime.HasValue && s.EndTime.Value > s.StartTime.Value)
                valid.Add(s);
        }

        if (valid.Count == 0)
            return (lanes, 1);

        if (previousLanes == null || previousLanes.Count == 0)
            return AssignLanesGreedy(valid, lanes);

        return AssignLanesStable(valid, lanes, previousLanes, activeSection);
    }

    /// <summary>
    /// Resolves a boundary handle drag against a fixed pivot so dragging one handle past the other
    /// cleanly swaps start and end around the pivot while respecting minimum loop duration.
    /// </summary>
    public static (double StartSeconds, double EndSeconds, BoundaryEdge ActiveEdge) ResolveBoundaryDrag(
        double candidateSeconds,
        double pivotSeconds,
        BoundaryEdge currentEdge,
        double durationSeconds,
        double minDurationSeconds)
    {
        if (durationSeconds <= 0)
            return (0.0, 0.0, currentEdge);

        var minDur = Math.Clamp(minDurationSeconds, 0.0, durationSeconds);
        var pivot = Math.Clamp(pivotSeconds, 0.0, durationSeconds);
        var candidate = Math.Clamp(candidateSeconds, 0.0, durationSeconds);

        var canPlaceLeft = pivot >= minDur;
        var canPlaceRight = durationSeconds - pivot >= minDur;

        BoundaryEdge activeEdge;
        if (candidate < pivot && canPlaceLeft)
            activeEdge = BoundaryEdge.Start;
        else if (candidate > pivot && canPlaceRight)
            activeEdge = BoundaryEdge.End;
        else if (currentEdge == BoundaryEdge.Start && !canPlaceLeft && canPlaceRight)
            activeEdge = BoundaryEdge.End;
        else if (currentEdge == BoundaryEdge.End && !canPlaceRight && canPlaceLeft)
            activeEdge = BoundaryEdge.Start;
        else
            activeEdge = currentEdge;

        if (activeEdge == BoundaryEdge.Start)
        {
            var start = Math.Clamp(Math.Min(candidate, pivot - minDur), 0.0, durationSeconds);
            return (start, pivot, BoundaryEdge.Start);
        }

        var end = Math.Clamp(Math.Max(candidate, pivot + minDur), 0.0, durationSeconds);
        return (pivot, end, BoundaryEdge.End);
    }

    /// <summary>
    /// Slides an entire section by <paramref name="deltaSeconds"/> while preserving its exact
    /// duration and clamping within [0, <paramref name="durationSeconds"/>].
    /// </summary>
    public static (double StartSeconds, double EndSeconds) ResolveBodySlide(
        double originalStartSeconds,
        double originalEndSeconds,
        double deltaSeconds,
        double durationSeconds)
    {
        if (durationSeconds <= 0)
            return (0.0, 0.0);

        var length = Math.Clamp(originalEndSeconds - originalStartSeconds, 0.0, durationSeconds);
        var maxStart = Math.Max(0.0, durationSeconds - length);
        var newStart = Math.Clamp(originalStartSeconds + deltaSeconds, 0.0, maxStart);
        return (newStart, newStart + length);
    }

    public static LoopSectionGroup? HitTestGroupBracket(
        IReadOnlyList<TimelineGroupBracketHit> hits,
        Point pointerPos)
    {
        for (int i = 0; i < hits.Count; i++)
        {
            if (hits[i].Bounds.Contains(pointerPos))
                return hits[i].Group;
        }

        return null;
    }

    private static (Dictionary<LoopSection, int> Lanes, int LaneCount) AssignLanesGreedy(
        List<LoopSection> valid,
        Dictionary<LoopSection, int> lanes)
    {
        valid.Sort(CompareSections);

        var laneEndTimes = new List<double>(MaxLanes);

        for (int i = 0; i < valid.Count; i++)
        {
            var section = valid[i];
            var startSec = section.StartTime!.Value.TotalSeconds;
            var endSec = section.EndTime!.Value.TotalSeconds;

            int assignedLane = -1;
            for (int l = 0; l < laneEndTimes.Count; l++)
            {
                if (laneEndTimes[l] <= startSec + _touchEpsilonSeconds)
                {
                    assignedLane = l;
                    laneEndTimes[l] = endSec;
                    break;
                }
            }

            if (assignedLane < 0)
            {
                if (laneEndTimes.Count < MaxLanes)
                {
                    assignedLane = laneEndTimes.Count;
                    laneEndTimes.Add(endSec);
                }
                else
                {
                    // Beyond MaxLanes, place on whichever lane finishes earliest to minimize overlap.
                    int bestLane = 0;
                    for (int l = 1; l < laneEndTimes.Count; l++)
                    {
                        if (laneEndTimes[l] < laneEndTimes[bestLane])
                            bestLane = l;
                    }

                    assignedLane = bestLane;
                    laneEndTimes[bestLane] = Math.Max(laneEndTimes[bestLane], endSec);
                }
            }

            lanes[section] = assignedLane;
        }

        return (lanes, Math.Max(1, laneEndTimes.Count));
    }

    private static (Dictionary<LoopSection, int> Lanes, int LaneCount) AssignLanesStable(
        List<LoopSection> valid,
        Dictionary<LoopSection, int> lanes,
        IReadOnlyDictionary<LoopSection, int> previousLanes,
        LoopSection? activeSection)
    {
        var laneItems = new List<(LoopSection Section, double Start, double End)>[MaxLanes];
        for (int l = 0; l < MaxLanes; l++)
            laneItems[l] = [];

        var stationary = new List<(LoopSection Section, int PrevLane)>(valid.Count);
        var deferred = new List<(LoopSection Section, int? PrevLane)>();

        for (int i = 0; i < valid.Count; i++)
        {
            var s = valid[i];
            var hasPrev = previousLanes.TryGetValue(s, out var prevLane);
            var clampedPrev = hasPrev ? Math.Clamp(prevLane, 0, MaxLanes - 1) : -1;

            if (hasPrev && !ReferenceEquals(s, activeSection))
                stationary.Add((s, clampedPrev));
            else
                deferred.Add((s, hasPrev ? clampedPrev : null));
        }

        stationary.Sort((a, b) =>
        {
            var laneCmp = a.PrevLane.CompareTo(b.PrevLane);
            if (laneCmp != 0)
                return laneCmp;

            return CompareSections(a.Section, b.Section);
        });

        deferred.Sort((a, b) => CompareSections(a.Section, b.Section));

        for (int i = 0; i < stationary.Count; i++)
        {
            var (section, prevLane) = stationary[i];
            PlaceSectionWithPreference(section, prevLane, laneItems, lanes);
        }

        for (int i = 0; i < deferred.Count; i++)
        {
            var (section, prevLane) = deferred[i];
            PlaceSectionWithPreference(section, prevLane, laneItems, lanes);
        }

        var laneCount = CompactLanes(laneItems, lanes);
        return (lanes, laneCount);
    }

    private static int CompareSections(LoopSection a, LoopSection b)
    {
        var startCmp = a.StartTime!.Value.CompareTo(b.StartTime!.Value);
        if (startCmp != 0)
            return startCmp;

        var durA = a.EndTime!.Value - a.StartTime.Value;
        var durB = b.EndTime!.Value - b.StartTime.Value;
        return durB.CompareTo(durA);
    }

    private static void PlaceSectionWithPreference(
        LoopSection section,
        int? preferredLane,
        List<(LoopSection Section, double Start, double End)>[] laneItems,
        Dictionary<LoopSection, int> lanes)
    {
        var start = section.StartTime!.Value.TotalSeconds;
        var end = section.EndTime!.Value.TotalSeconds;

        int chosenLane = -1;
        if (preferredLane.HasValue && !OverlapsLane(laneItems[preferredLane.Value], start, end))
        {
            chosenLane = preferredLane.Value;
        }
        else
        {
            for (int l = 0; l < MaxLanes; l++)
            {
                if (!OverlapsLane(laneItems[l], start, end))
                {
                    chosenLane = l;
                    break;
                }
            }
        }

        if (chosenLane < 0)
        {
            int bestLane = preferredLane ?? 0;
            double bestOverlap = ComputeLaneOverlap(laneItems[bestLane], start, end);
            for (int l = 0; l < MaxLanes; l++)
            {
                var overlap = ComputeLaneOverlap(laneItems[l], start, end);
                if (overlap < bestOverlap - _touchEpsilonSeconds)
                {
                    bestOverlap = overlap;
                    bestLane = l;
                }
            }

            chosenLane = bestLane;
        }

        laneItems[chosenLane].Add((section, start, end));
        lanes[section] = chosenLane;
    }

    private static int CompactLanes(
        List<(LoopSection Section, double Start, double End)>[] laneItems,
        Dictionary<LoopSection, int> lanes)
    {
        int writeLane = 0;
        for (int l = 0; l < MaxLanes; l++)
        {
            if (laneItems[l].Count == 0)
                continue;

            if (writeLane != l)
            {
                laneItems[writeLane] = laneItems[l];
                laneItems[l] = [];
                for (int i = 0; i < laneItems[writeLane].Count; i++)
                    lanes[laneItems[writeLane][i].Section] = writeLane;
            }

            writeLane++;
        }

        int laneCount = Math.Max(1, writeLane);

        while (laneCount > 1)
        {
            int topLane = laneCount - 1;
            var topItems = laneItems[topLane];
            var tentative = new List<(int TargetLane, LoopSection Section, double Start, double End)>(topItems.Count);
            var addedByLane = new List<(double Start, double End)>[topLane];
            for (int l = 0; l < topLane; l++)
                addedByLane[l] = [];

            bool allFit = true;
            for (int i = 0; i < topItems.Count; i++)
            {
                var item = topItems[i];
                int target = -1;
                for (int l = 0; l < topLane; l++)
                {
                    if (!OverlapsLane(laneItems[l], item.Start, item.End)
                        && !OverlapsIntervals(addedByLane[l], item.Start, item.End))
                    {
                        target = l;
                        break;
                    }
                }

                if (target < 0)
                {
                    allFit = false;
                    break;
                }

                addedByLane[target].Add((item.Start, item.End));
                tentative.Add((target, item.Section, item.Start, item.End));
            }

            if (!allFit)
                break;

            for (int i = 0; i < tentative.Count; i++)
            {
                var (target, section, start, end) = tentative[i];
                laneItems[target].Add((section, start, end));
                lanes[section] = target;
            }

            topItems.Clear();
            laneCount--;
        }

        return laneCount;
    }

    private static bool OverlapsLane(
        List<(LoopSection Section, double Start, double End)> lane,
        double start,
        double end)
    {
        for (int i = 0; i < lane.Count; i++)
        {
            if (start < lane[i].End - _touchEpsilonSeconds && lane[i].Start < end - _touchEpsilonSeconds)
                return true;
        }

        return false;
    }

    private static bool OverlapsIntervals(
        List<(double Start, double End)> intervals,
        double start,
        double end)
    {
        for (int i = 0; i < intervals.Count; i++)
        {
            if (start < intervals[i].End - _touchEpsilonSeconds && intervals[i].Start < end - _touchEpsilonSeconds)
                return true;
        }

        return false;
    }

    private static double ComputeLaneOverlap(
        List<(LoopSection Section, double Start, double End)> lane,
        double start,
        double end)
    {
        double total = 0.0;
        for (int i = 0; i < lane.Count; i++)
        {
            var overlap = Math.Min(end, lane[i].End) - Math.Max(start, lane[i].Start);
            if (overlap > _touchEpsilonSeconds)
                total += overlap;
        }

        return total;
    }

    /// <summary>
    /// Packs loop group spans into non-overlapping bracket rows so overlapping groups stack cleanly
    /// below the track instead of drawing on top of one another.
    /// </summary>
    public static (List<TimelineGroupRowPlacement> Placements, int RowCount) AssignGroupRows(
        IReadOnlyList<LoopSectionGroup> groups)
    {
        var spans = new List<(LoopSectionGroup Group, TimeSpan Start, TimeSpan End)>(groups.Count);
        for (int i = 0; i < groups.Count; i++)
        {
            var group = groups[i];
            TimeSpan? minStart = null;
            TimeSpan? maxEnd = null;
            for (int j = 0; j < group.Sections.Count; j++)
            {
                var section = group.Sections[j];
                if (!section.StartTime.HasValue || !section.EndTime.HasValue || section.EndTime.Value <= section.StartTime.Value)
                    continue;

                if (!minStart.HasValue || section.StartTime.Value < minStart.Value)
                    minStart = section.StartTime.Value;

                if (!maxEnd.HasValue || section.EndTime.Value > maxEnd.Value)
                    maxEnd = section.EndTime.Value;
            }

            if (minStart.HasValue && maxEnd.HasValue && maxEnd.Value > minStart.Value)
                spans.Add((group, minStart.Value, maxEnd.Value));
        }

        if (spans.Count == 0)
            return ([], 0);

        spans.Sort((a, b) =>
        {
            var startCmp = a.Start.CompareTo(b.Start);
            if (startCmp != 0)
                return startCmp;

            return (b.End - b.Start).CompareTo(a.End - a.Start);
        });

        var rowEndTimes = new List<double>();
        var placements = new List<TimelineGroupRowPlacement>(spans.Count);

        for (int i = 0; i < spans.Count; i++)
        {
            var (group, start, end) = spans[i];
            var startSec = start.TotalSeconds;
            var endSec = end.TotalSeconds;

            int assignedRow = -1;
            for (int r = 0; r < rowEndTimes.Count; r++)
            {
                if (rowEndTimes[r] <= startSec + _touchEpsilonSeconds)
                {
                    assignedRow = r;
                    rowEndTimes[r] = endSec;
                    break;
                }
            }

            if (assignedRow < 0)
            {
                assignedRow = rowEndTimes.Count;
                rowEndTimes.Add(endSec);
            }

            placements.Add(new TimelineGroupRowPlacement(group, start, end, assignedRow));
        }

        return (placements, rowEndTimes.Count);
    }

    public static TimelineTrackMetrics ComputeTrackMetrics(int laneCount, double trackCenterY, double hoverT)
    {
        laneCount = Math.Clamp(laneCount, 1, MaxLanes);
        hoverT = Math.Clamp(hoverT, 0, 1);

        double laneH;
        double laneGap;
        double baseH;

        switch (laneCount)
        {
            case 1:
                laneH = Lerp(24.0, 28.0, hoverT);
                laneGap = 0.0;
                baseH = laneH;
                break;
            case 2:
                laneH = Lerp(14.0, 16.5, hoverT);
                laneGap = Lerp(3.0, 3.5, hoverT);
                baseH = laneH * 2 + laneGap;
                break;
            default:
                laneH = Lerp(10.0, 11.5, hoverT);
                laneGap = Lerp(2.5, 3.0, hoverT);
                baseH = laneH * 3 + laneGap * 2;
                break;
        }

        var trackTop = trackCenterY - baseH / 2.0;
        return new TimelineTrackMetrics(laneCount, baseH, trackTop, baseH, laneH, laneGap);
    }

    public static double HoverPopAmount(int laneCount) => laneCount switch
    {
        1 => 2.5,
        2 => 2.0,
        _ => 1.5
    };

    /// <summary>
    /// Computes pixel rectangles for all visible sections across their assigned lanes, applying
    /// subtle YouTube-style 2px gaps where consecutive segments touch on the same lane.
    /// </summary>
    public static List<TimelineSectionPlacement> ComputePlacements(
        IReadOnlyList<LoopSection> sections,
        Dictionary<LoopSection, int> laneMap,
        TimelineTrackMetrics metrics,
        in TimelineProjection projection,
        double minBarWidth = 1.0)
    {
        var result = new List<TimelineSectionPlacement>(sections.Count);
        if (projection.Span <= 1e-6 || sections.Count == 0)
            return result;

        var byLane = new List<(LoopSection Section, double X0, double X1)>[metrics.LaneCount];
        for (int l = 0; l < metrics.LaneCount; l++)
            byLane[l] = [];

        for (int i = 0; i < sections.Count; i++)
        {
            var s = sections[i];
            if (!laneMap.TryGetValue(s, out int lane))
                continue;

            if (!s.StartTime.HasValue || !s.EndTime.HasValue)
                continue;

            if (!projection.Intersects(s.StartTime.Value, s.EndTime.Value))
                continue;

            var (x0, x1) = projection.BarExtent(s.StartTime.Value, s.EndTime.Value, minBarWidth);
            byLane[Math.Clamp(lane, 0, metrics.LaneCount - 1)].Add((s, x0, x1));
        }

        var halfGap = AdjacentGapPx / 2.0;

        for (int lane = 0; lane < metrics.LaneCount; lane++)
        {
            var list = byLane[lane];
            if (list.Count == 0)
                continue;

            list.Sort((a, b) => a.X0.CompareTo(b.X0));
            var laneTop = metrics.TrackTop + lane * (metrics.LaneHeight + metrics.LaneGap);

            for (int i = 0; i < list.Count; i++)
            {
                var (section, x0, x1) = list[i];
                var adjX0 = x0;
                var adjX1 = x1;

                if (i > 0 && x0 - list[i - 1].X1 < AdjacentGapPx)
                {
                    if (adjX1 - (adjX0 + halfGap) >= MinWidthForGapInsetPx)
                        adjX0 += halfGap;
                }

                if (i < list.Count - 1 && list[i + 1].X0 - x1 < AdjacentGapPx)
                {
                    if ((adjX1 - halfGap) - adjX0 >= MinWidthForGapInsetPx)
                        adjX1 -= halfGap;
                }

                result.Add(new TimelineSectionPlacement(section, lane, adjX0, adjX1, laneTop, metrics.LaneHeight));
            }
        }

        return result;
    }

    /// <summary>
    /// Resolves which section is directly under the pointer. Checks exact lane Y first (with a
    /// generous vertical capture zone above/below the track), falling back to the nearest lane
    /// covering X when the pointer is in the hover margin above or below the ribbons.
    /// </summary>
    public static LoopSection? HitTestSection(
        IReadOnlyList<TimelineSectionPlacement> placements,
        Point pointerPos,
        double verticalMargin = 10.0)
    {
        LoopSection? exactMatch = null;
        LoopSection? nearestLaneMatch = null;
        double bestCenterDist = double.MaxValue;

        for (int i = 0; i < placements.Count; i++)
        {
            var p = placements[i];
            if (pointerPos.X < p.X0 || pointerPos.X > p.X1)
                continue;

            if (pointerPos.Y >= p.Top - 1.0 && pointerPos.Y <= p.Top + p.Height + 1.0)
            {
                exactMatch = p.Section;
                break;
            }

            if (pointerPos.Y >= p.Top - verticalMargin && pointerPos.Y <= p.Top + p.Height + verticalMargin)
            {
                var dist = Math.Abs(pointerPos.Y - (p.Top + p.Height / 2.0));
                if (dist < bestCenterDist)
                {
                    bestCenterDist = dist;
                    nearestLaneMatch = p.Section;
                }
            }
        }

        return exactMatch ?? nearestLaneMatch;
    }

    public static List<LoopSection> GetSectionsAtTime(IReadOnlyList<LoopSection> sections, TimeSpan time)
    {
        var matches = new List<LoopSection>();
        for (int i = 0; i < sections.Count; i++)
        {
            var s = sections[i];
            if (s.StartTime.HasValue && s.EndTime.HasValue
                && time >= s.StartTime.Value && time <= s.EndTime.Value)
            {
                matches.Add(s);
            }
        }

        return matches;
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;
}
