using Rehearse.Models;

namespace Rehearse.Features.Shared;

public enum GapDirection
{
    PushFollowingForward,
    PushPrecedingBackward
}

public readonly record struct SectionTimeSnapshot(
    LoopSection Section,
    TimeSpan Start,
    TimeSpan End);

public sealed record RippleEditResult(
    IReadOnlyList<(LoopSection Section, TimeSpan? Start, TimeSpan? End)> UpdatedTimes,
    IReadOnlyList<LoopSection> OverflowSections);

/// <summary>
/// Pure domain engine for multi-section loop editing: ripple/chained shifts, rolling seams,
/// auto-generation/tiling, gap insertion, splitting, and merging.
/// </summary>
public static class LoopSectionEditEngine
{
    private const double _touchEpsilonSec = 0.05;
    private const double _orderEpsilonSec = 1e-4;

    /// <summary>
    /// Captures valid sections in chronological order (StartTime ascending, preserving input order on ties).
    /// </summary>
    public static List<SectionTimeSnapshot> CaptureSnapshot(IReadOnlyList<LoopSection> sections)
    {
        var indexed = new List<(int Index, LoopSection Section, TimeSpan Start, TimeSpan End)>(sections.Count);
        for (int i = 0; i < sections.Count; i++)
        {
            var s = sections[i];
            if (s.StartTime.HasValue && s.EndTime.HasValue && s.EndTime.Value > s.StartTime.Value)
                indexed.Add((i, s, s.StartTime.Value, s.EndTime.Value));
        }

        indexed.Sort((a, b) =>
        {
            var startCmp = a.Start.CompareTo(b.Start);
            if (startCmp != 0)
                return startCmp;

            return a.Index.CompareTo(b.Index);
        });

        var result = new List<SectionTimeSnapshot>(indexed.Count);
        for (int i = 0; i < indexed.Count; i++)
            result.Add(new SectionTimeSnapshot(indexed[i].Section, indexed[i].Start, indexed[i].End));

        return result;
    }

    /// <summary>
    /// Applies a Ripple edit to <paramref name="target"/>'s End boundary: moves target's End to
    /// <paramref name="desiredEnd"/> and shifts all subsequent sections by the same delta while
    /// preserving their durations and gaps. Trailing sections pushed past <paramref name="duration"/>
    /// are clipped and reported in <see cref="RippleEditResult.OverflowSections"/>.
    /// </summary>
    public static RippleEditResult ComputeRippleEnd(
        IReadOnlyList<SectionTimeSnapshot> snapshot,
        LoopSection target,
        TimeSpan desiredEnd,
        TimeSpan duration,
        TimeSpan minDuration)
    {
        var updated = new List<(LoopSection, TimeSpan?, TimeSpan?)>(snapshot.Count);
        var overflow = new List<LoopSection>();

        var targetIdx = FindIndex(snapshot, target);
        if (targetIdx < 0 || duration <= TimeSpan.Zero)
            return new RippleEditResult(updated, overflow);

        var orig = snapshot[targetIdx];
        var minEnd = orig.Start + minDuration;
        if (minEnd > duration)
            minEnd = duration;

        var newEnd = Clamp(desiredEnd, minEnd, duration);
        var delta = newEnd - orig.End;

        for (int i = 0; i < snapshot.Count; i++)
        {
            var item = snapshot[i];
            if (i < targetIdx)
            {
                updated.Add((item.Section, item.Start, item.End));
                continue;
            }

            if (i == targetIdx)
            {
                updated.Add((item.Section, orig.Start, newEnd));
                continue;
            }

            // Subsequent sections that started at or after target's original end shift rigidly by delta.
            if (item.Start.TotalSeconds >= orig.End.TotalSeconds - _orderEpsilonSec)
            {
                var shiftedStart = item.Start + delta;
                var shiftedEnd = item.End + delta;

                if (shiftedStart < TimeSpan.Zero)
                    shiftedStart = TimeSpan.Zero;

                if (shiftedStart >= duration || duration - shiftedStart < minDuration)
                {
                    updated.Add((item.Section, duration, duration));
                    overflow.Add(item.Section);
                    continue;
                }

                var clippedEnd = shiftedEnd > duration ? duration : shiftedEnd;
                if (clippedEnd - shiftedStart < minDuration)
                {
                    updated.Add((item.Section, duration, duration));
                    overflow.Add(item.Section);
                    continue;
                }

                updated.Add((item.Section, shiftedStart, clippedEnd));
            }
            else
            {
                updated.Add((item.Section, item.Start, item.End));
            }
        }

        return new RippleEditResult(updated, overflow);
    }

    /// <summary>
    /// Applies a Ripple edit to <paramref name="target"/>'s Start boundary: shifts all ancestor
    /// sections by delta while headroom exists before 0:00. Once anchored at 0:00, falls back to
    /// rolling the shared seam with the immediate predecessor down to <paramref name="minDuration"/>.
    /// </summary>
    public static RippleEditResult ComputeRippleStart(
        IReadOnlyList<SectionTimeSnapshot> snapshot,
        LoopSection target,
        TimeSpan desiredStart,
        TimeSpan duration,
        TimeSpan minDuration)
    {
        var updated = new List<(LoopSection, TimeSpan?, TimeSpan?)>(snapshot.Count);
        var overflow = new List<LoopSection>();

        var targetIdx = FindIndex(snapshot, target);
        if (targetIdx < 0 || duration <= TimeSpan.Zero)
            return new RippleEditResult(updated, overflow);

        var orig = snapshot[targetIdx];
        var maxStart = orig.End - minDuration;
        if (maxStart < TimeSpan.Zero)
            maxStart = TimeSpan.Zero;

        var newStart = Clamp(desiredStart, TimeSpan.Zero, maxStart);
        var delta = newStart - orig.Start;

        // Collect ancestors ending at or before target's original start.
        var ancestorIndices = new List<int>();
        TimeSpan earliestStart = TimeSpan.MaxValue;
        for (int i = 0; i < targetIdx; i++)
        {
            if (snapshot[i].End.TotalSeconds <= orig.Start.TotalSeconds + _orderEpsilonSec)
            {
                ancestorIndices.Add(i);
                if (snapshot[i].Start < earliestStart)
                    earliestStart = snapshot[i].Start;
            }
        }

        TimeSpan ancestorDelta = delta;
        int rollingPredIdx = -1;

        if (delta < TimeSpan.Zero && ancestorIndices.Count > 0)
        {
            var headroom = earliestStart > TimeSpan.Zero ? earliestStart : TimeSpan.Zero;
            var requestedLeft = -delta;
            if (requestedLeft > headroom)
            {
                ancestorDelta = -headroom;

                // Roll shared seam with immediate predecessor once ancestors hit 0:00.
                var predIdx = ancestorIndices[^1];
                var predShiftedStart = snapshot[predIdx].Start + ancestorDelta;
                var predShiftedEnd = snapshot[predIdx].End + ancestorDelta;
                if (newStart < predShiftedEnd)
                {
                    var minAllowedStart = predShiftedStart + minDuration;
                    if (newStart < minAllowedStart)
                        newStart = minAllowedStart;

                    if (newStart > maxStart)
                        newStart = maxStart;

                    rollingPredIdx = predIdx;
                }
            }
        }

        var ancestorSet = ancestorIndices.ToHashSet();
        for (int i = 0; i < snapshot.Count; i++)
        {
            var item = snapshot[i];
            if (i == targetIdx)
            {
                updated.Add((item.Section, newStart, orig.End));
                continue;
            }

            if (ancestorSet.Contains(i))
            {
                var shiftedStart = item.Start + ancestorDelta;
                var shiftedEnd = item.End + ancestorDelta;

                if (i == rollingPredIdx)
                    shiftedEnd = newStart;

                if (shiftedStart < TimeSpan.Zero)
                    shiftedStart = TimeSpan.Zero;

                if (shiftedEnd > duration)
                    shiftedEnd = duration;

                updated.Add((item.Section, shiftedStart, shiftedEnd));
                continue;
            }

            updated.Add((item.Section, item.Start, item.End));
        }

        return new RippleEditResult(updated, overflow);
    }

    /// <summary>
    /// Moves a shared seam between <paramref name="target"/> and its touching neighbor without
    /// shifting other sections. Falls back to editing <paramref name="target"/> alone if no
    /// adjacent section touches that edge.
    /// </summary>
    public static RippleEditResult ComputeRollingSeam(
        IReadOnlyList<SectionTimeSnapshot> snapshot,
        LoopSection target,
        BoundaryEdge edge,
        TimeSpan desiredBoundary,
        TimeSpan duration,
        TimeSpan minDuration)
    {
        var updated = new List<(LoopSection, TimeSpan?, TimeSpan?)>(snapshot.Count);
        var overflow = new List<LoopSection>();

        var targetIdx = FindIndex(snapshot, target);
        if (targetIdx < 0 || duration <= TimeSpan.Zero)
            return new RippleEditResult(updated, overflow);

        var orig = snapshot[targetIdx];
        int neighborIdx = -1;

        if (edge == BoundaryEdge.End)
        {
            for (int i = targetIdx + 1; i < snapshot.Count; i++)
            {
                if (Math.Abs((snapshot[i].Start - orig.End).TotalSeconds) <= _touchEpsilonSec)
                {
                    neighborIdx = i;
                    break;
                }
            }
        }
        else
        {
            for (int i = targetIdx - 1; i >= 0; i--)
            {
                if (Math.Abs((snapshot[i].End - orig.Start).TotalSeconds) <= _touchEpsilonSec)
                {
                    neighborIdx = i;
                    break;
                }
            }
        }

        TimeSpan resolved;
        if (edge == BoundaryEdge.End)
        {
            var maxBound = neighborIdx >= 0 ? snapshot[neighborIdx].End - minDuration : duration;
            var minBound = orig.Start + minDuration;
            if (maxBound < minBound)
                maxBound = minBound;

            resolved = Clamp(desiredBoundary, minBound, maxBound);
        }
        else
        {
            var minBound = neighborIdx >= 0 ? snapshot[neighborIdx].Start + minDuration : TimeSpan.Zero;
            var maxBound = orig.End - minDuration;
            if (maxBound < minBound)
                maxBound = minBound;

            resolved = Clamp(desiredBoundary, minBound, maxBound);
        }

        for (int i = 0; i < snapshot.Count; i++)
        {
            var item = snapshot[i];
            if (i == targetIdx)
            {
                updated.Add(edge == BoundaryEdge.End
                    ? (item.Section, orig.Start, resolved)
                    : (item.Section, resolved, orig.End));
            }
            else if (i == neighborIdx)
            {
                updated.Add(edge == BoundaryEdge.End
                    ? (item.Section, resolved, item.End)
                    : (item.Section, item.Start, resolved));
            }
            else
            {
                updated.Add((item.Section, item.Start, item.End));
            }
        }

        return new RippleEditResult(updated, overflow);
    }

    /// <summary>
    /// Applies a <see cref="RippleEditResult"/> to the live <see cref="LoopSection"/> instances.
    /// </summary>
    public static void ApplyResultTimes(RippleEditResult result)
    {
        for (int i = 0; i < result.UpdatedTimes.Count; i++)
        {
            var (section, start, end) = result.UpdatedTimes[i];
            if (end.HasValue && section.EndTime.HasValue && end.Value > section.EndTime.Value)
            {
                section.EndTime = end;
                section.StartTime = start;
            }
            else
            {
                section.StartTime = start;
                section.EndTime = end;
            }
        }
    }

    /// <summary>
    /// Generates contiguous fixed-length loop sections from <paramref name="startTime"/> through
    /// <paramref name="duration"/>. A trailing sliver shorter than <paramref name="minDuration"/>
    /// is merged into the preceding section rather than creating an unusable micro-loop.
    /// </summary>
    public static List<LoopSection> GenerateSections(
        TimeSpan startTime,
        TimeSpan duration,
        TimeSpan chunkLength,
        TimeSpan minDuration,
        int firstSectionNumber = 1)
    {
        var result = new List<LoopSection>();
        if (duration <= TimeSpan.Zero || chunkLength < minDuration)
            return result;

        var cursor = startTime < TimeSpan.Zero ? TimeSpan.Zero : startTime;
        if (duration - cursor < minDuration)
            return result;

        int number = Math.Max(1, firstSectionNumber);
        while (cursor < duration - TimeSpan.FromMilliseconds(1))
        {
            var next = cursor + chunkLength;
            if (next >= duration)
            {
                next = duration;
            }
            else if (duration - next < minDuration)
            {
                // Absorb a tiny trailing sliver into this section.
                next = duration;
            }

            if (next - cursor < minDuration)
                break;

            result.Add(new LoopSection
            {
                Name = LoopSectionNaming.FormatLooseSectionName(number++),
                IsAutoNamed = true,
                StartTime = cursor,
                EndTime = next
            });

            cursor = next;
        }

        return result;
    }

    /// <summary>
    /// Inserts a time gap at <paramref name="pivotTime"/> by sliding either all following sections
    /// forward or all preceding sections backward.
    /// </summary>
    public static RippleEditResult ComputeInsertGap(
        IReadOnlyList<SectionTimeSnapshot> snapshot,
        TimeSpan pivotTime,
        TimeSpan gapDuration,
        GapDirection direction,
        TimeSpan duration,
        TimeSpan minDuration)
    {
        var updated = new List<(LoopSection, TimeSpan?, TimeSpan?)>(snapshot.Count);
        var overflow = new List<LoopSection>();

        if (gapDuration <= TimeSpan.Zero || duration <= TimeSpan.Zero)
            return new RippleEditResult(updated, overflow);

        for (int i = 0; i < snapshot.Count; i++)
        {
            var item = snapshot[i];
            if (direction == GapDirection.PushFollowingForward
                && item.Start.TotalSeconds >= pivotTime.TotalSeconds - _orderEpsilonSec)
            {
                var newStart = item.Start + gapDuration;
                var newEnd = item.End + gapDuration;
                if (newStart >= duration || duration - newStart < minDuration)
                {
                    overflow.Add(item.Section);
                    continue;
                }

                var clippedEnd = newEnd > duration ? duration : newEnd;
                if (clippedEnd - newStart < minDuration)
                {
                    overflow.Add(item.Section);
                    continue;
                }

                updated.Add((item.Section, newStart, clippedEnd));
            }
            else if (direction == GapDirection.PushPrecedingBackward
                && item.End.TotalSeconds <= pivotTime.TotalSeconds + _orderEpsilonSec)
            {
                var newStart = item.Start - gapDuration;
                var newEnd = item.End - gapDuration;
                if (newEnd <= TimeSpan.Zero || newEnd < minDuration)
                {
                    overflow.Add(item.Section);
                    continue;
                }

                var clippedStart = newStart < TimeSpan.Zero ? TimeSpan.Zero : newStart;
                if (newEnd - clippedStart < minDuration)
                {
                    overflow.Add(item.Section);
                    continue;
                }

                updated.Add((item.Section, clippedStart, newEnd));
            }
            else
            {
                updated.Add((item.Section, item.Start, item.End));
            }
        }

        return new RippleEditResult(updated, overflow);
    }

    public static bool CanSplit(LoopSection section, TimeSpan splitTime, TimeSpan minDuration) =>
        section.StartTime.HasValue
        && section.EndTime.HasValue
        && splitTime - section.StartTime.Value >= minDuration
        && section.EndTime.Value - splitTime >= minDuration;

    public static LoopSection? SplitSection(
        LoopSection section,
        TimeSpan splitTime,
        TimeSpan minDuration,
        string rightName,
        bool isAutoNamed = false)
    {
        if (!CanSplit(section, splitTime, minDuration))
            return null;

        var originalEnd = section.EndTime!.Value;
        section.EndTime = splitTime;

        return new LoopSection
        {
            Name = rightName,
            IsAutoNamed = isAutoNamed,
            StartTime = splitTime,
            EndTime = originalEnd
        };
    }

    public static (TimeSpan Start, TimeSpan End)? ComputeMergedSpan(IReadOnlyList<LoopSection> sections)
    {
        var valid = sections.Where(s => s.StartTime.HasValue && s.EndTime.HasValue && s.EndTime > s.StartTime).ToList();
        if (valid.Count < 2)
            return null;

        return (valid.Min(s => s.StartTime!.Value), valid.Max(s => s.EndTime!.Value));
    }

    private static int FindIndex(IReadOnlyList<SectionTimeSnapshot> snapshot, LoopSection target)
    {
        for (int i = 0; i < snapshot.Count; i++)
        {
            if (ReferenceEquals(snapshot[i].Section, target))
                return i;
        }

        return -1;
    }

    private static TimeSpan Clamp(TimeSpan value, TimeSpan min, TimeSpan max)
    {
        if (value < min)
            return min;

        if (value > max)
            return max;

        return value;
    }
}
