using Rehearse.Models;

namespace Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

public sealed record ResolvedTablatureSegment(
    int PageIndex,
    Guid ImageId,
    int LineIndex,
    double EffectiveStartSeconds,
    double EffectiveEndSeconds,
    double NormalizedTopY,
    double NormalizedBottomY,
    double NormalizedLeftX,
    double NormalizedRightX,
    bool IsAlternateOccurrence,
    IReadOnlyList<TablaturePlayheadKeyframe>? PlayheadKeyframes);

public sealed record TablatureSyncMatch(
    ResolvedTablatureSegment Active,
    ResolvedTablatureSegment? Next,
    double Progress,
    bool IsInPreGap);

public sealed record TablatureLineHit(
    int PageIndex,
    int LineIndex,
    TablatureLineSyncInfo Line,
    double PrimarySeekSeconds,
    IReadOnlyList<double> AllSeekTimestamps);

/// <summary>
/// Resolves playback timestamps against a tablature's current page order and extraction metadata,
/// cleanly handling overlapping 2-line alternating windows, deduplicated repeats, and tracked or
/// linear playhead interpolation.
/// </summary>
public sealed class TablatureSyncTimeline
{
    public const double DefaultNormalizedLeftX = 0.02;
    public const double DefaultNormalizedRightX = 0.98;
    private const double _preGapLeadSeconds = 2.5;
    private const double _minSegmentDurationSeconds = 0.05;
    private const double _hitTestVerticalTolerance = 0.03;

    private readonly List<ResolvedTablatureSegment> _segments;
    private readonly Dictionary<int, List<(int LineIndex, TablatureLineSyncInfo Line)>> _linesByPageIndex;

    public bool IsEmpty => _segments.Count == 0;
    public IReadOnlyList<ResolvedTablatureSegment> Segments => _segments;

    private TablatureSyncTimeline(
        List<ResolvedTablatureSegment> segments,
        Dictionary<int, List<(int LineIndex, TablatureLineSyncInfo Line)>> linesByPageIndex)
    {
        _segments = segments;
        _linesByPageIndex = linesByPageIndex;
    }

    public static TablatureSyncTimeline Empty { get; } = new([], []);

    public static TablatureSyncTimeline Build(
        IReadOnlyList<Guid> displayedImageIds,
        TablatureExtractionMetadata? metadata)
    {
        if (displayedImageIds.Count == 0 || metadata == null || metadata.Pages.Count == 0)
            return Empty;

        var pageIndexByImageId = new Dictionary<Guid, int>(displayedImageIds.Count);
        for (var i = 0; i < displayedImageIds.Count; i++)
            pageIndexByImageId.TryAdd(displayedImageIds[i], i);

        var rawEntries = new List<RawEntry>();
        var linesByPage = new Dictionary<int, List<(int LineIndex, TablatureLineSyncInfo Line)>>();

        foreach (var page in metadata.Pages)
        {
            if (!pageIndexByImageId.TryGetValue(page.ImageId, out var pageIndex))
                continue;

            var pageList = new List<(int LineIndex, TablatureLineSyncInfo Line)>(page.Lines.Count);
            linesByPage[pageIndex] = pageList;

            for (var lineIdx = 0; lineIdx < page.Lines.Count; lineIdx++)
            {
                var line = page.Lines[lineIdx];
                pageList.Add((lineIdx, line));

                var leftX = Math.Clamp(line.NormalizedLeftX ?? DefaultNormalizedLeftX, 0.0, 0.99);
                var rightX = Math.Clamp(line.NormalizedRightX ?? DefaultNormalizedRightX, leftX + 0.01, 1.0);
                var topY = Math.Clamp(line.NormalizedTopY, 0.0, 0.99);
                var bottomY = Math.Clamp(line.NormalizedBottomY, topY + 0.01, 1.0);

                var hasExplicitActive = line.ActiveStartSeconds.HasValue && line.ActiveEndSeconds.HasValue;
                var start = line.ActiveStartSeconds ?? line.StartSeconds;
                var end = Math.Max(start + _minSegmentDurationSeconds, line.ActiveEndSeconds ?? line.EndSeconds);

                rawEntries.Add(new RawEntry(
                    pageIndex,
                    page.ImageId,
                    lineIdx,
                    start,
                    end,
                    topY,
                    bottomY,
                    leftX,
                    rightX,
                    IsAlternate: false,
                    HasExplicitActive: hasExplicitActive,
                    line.PlayheadKeyframes));

                if (line.AlternateOccurrences is { Count: > 0 } alternates)
                {
                    foreach (var alt in alternates)
                    {
                        var altStart = alt.StartSeconds;
                        var altEnd = Math.Max(altStart + _minSegmentDurationSeconds, alt.EndSeconds);
                        rawEntries.Add(new RawEntry(
                            pageIndex,
                            page.ImageId,
                            lineIdx,
                            altStart,
                            altEnd,
                            topY,
                            bottomY,
                            leftX,
                            rightX,
                            IsAlternate: true,
                            HasExplicitActive: false,
                            line.PlayheadKeyframes));
                    }
                }
            }
        }

        if (rawEntries.Count == 0)
            return Empty;

        rawEntries.Sort((a, b) =>
        {
            var cmp = a.Start.CompareTo(b.Start);
            if (cmp != 0)
                return cmp;

            cmp = a.End.CompareTo(b.End);
            if (cmp != 0)
                return cmp;

            cmp = a.PageIndex.CompareTo(b.PageIndex);
            return cmp != 0 ? cmp : a.LineIndex.CompareTo(b.LineIndex);
        });

        var resolved = ResolveOverlaps(rawEntries);
        return new TablatureSyncTimeline(resolved, linesByPage);
    }

    public TablatureSyncMatch? ResolveAt(double seconds)
    {
        if (_segments.Count == 0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
            return null;

        // Binary search for the last segment whose EffectiveStartSeconds <= seconds.
        var lo = 0;
        var hi = _segments.Count - 1;
        var candidate = -1;

        while (lo <= hi)
        {
            var mid = lo + ((hi - lo) >> 1);
            if (_segments[mid].EffectiveStartSeconds <= seconds)
            {
                candidate = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        if (candidate >= 0)
        {
            var seg = _segments[candidate];
            var next = candidate + 1 < _segments.Count ? _segments[candidate + 1] : null;

            if (seconds <= seg.EffectiveEndSeconds)
            {
                var span = Math.Max(_minSegmentDurationSeconds, seg.EffectiveEndSeconds - seg.EffectiveStartSeconds);
                var progress = Math.Clamp((seconds - seg.EffectiveStartSeconds) / span, 0.0, 1.0);
                return new TablatureSyncMatch(seg, next, progress, IsInPreGap: false);
            }

            // In a short gap right before the next line, prepare at the start of the upcoming line.
            if (next != null && next.EffectiveStartSeconds - seconds <= _preGapLeadSeconds)
                return new TablatureSyncMatch(next, candidate + 2 < _segments.Count ? _segments[candidate + 2] : null, 0.0, IsInPreGap: true);

            return null;
        }

        // Before the first segment: preview the opening line shortly before it begins.
        var first = _segments[0];
        if (first.EffectiveStartSeconds - seconds <= _preGapLeadSeconds)
            return new TablatureSyncMatch(first, _segments.Count > 1 ? _segments[1] : null, 0.0, IsInPreGap: true);

        return null;
    }

    public static double EvaluatePlayheadNormalizedX(
        double relativeTime,
        IReadOnlyList<TablaturePlayheadKeyframe>? keyframes)
    {
        var t = Math.Clamp(relativeTime, 0.0, 1.0);
        if (keyframes == null || keyframes.Count < 2)
            return t;

        if (t <= keyframes[0].RelativeTime)
            return Math.Clamp(keyframes[0].NormalizedX, 0.0, 1.0);

        if (t >= keyframes[^1].RelativeTime)
            return Math.Clamp(keyframes[^1].NormalizedX, 0.0, 1.0);

        for (var i = 0; i < keyframes.Count - 1; i++)
        {
            var a = keyframes[i];
            var b = keyframes[i + 1];
            if (t >= a.RelativeTime && t <= b.RelativeTime)
            {
                var dt = b.RelativeTime - a.RelativeTime;
                if (dt <= 1e-6)
                    return Math.Clamp(b.NormalizedX, 0.0, 1.0);

                var frac = (t - a.RelativeTime) / dt;
                return Math.Clamp(a.NormalizedX + (b.NormalizedX - a.NormalizedX) * frac, 0.0, 1.0);
            }
        }

        return t;
    }

    public TablatureLineHit? HitTestLine(int pageIndex, double normalizedY)
    {
        if (!_linesByPageIndex.TryGetValue(pageIndex, out var lines) || lines.Count == 0)
            return null;

        (int LineIndex, TablatureLineSyncInfo Line)? best = null;
        var bestDistance = double.MaxValue;

        foreach (var entry in lines)
        {
            var line = entry.Line;
            if (normalizedY >= line.NormalizedTopY && normalizedY <= line.NormalizedBottomY)
            {
                best = entry;
                bestDistance = 0;
                break;
            }

            var dist = normalizedY < line.NormalizedTopY
                ? line.NormalizedTopY - normalizedY
                : normalizedY - line.NormalizedBottomY;

            if (dist <= _hitTestVerticalTolerance && dist < bestDistance)
            {
                bestDistance = dist;
                best = entry;
            }
        }

        if (best is not { } matched)
            return null;

        var primaryStart = matched.Line.ActiveStartSeconds ?? matched.Line.StartSeconds;
        var timestamps = new List<double> { primaryStart };

        if (matched.Line.AlternateOccurrences is { Count: > 0 } alternates)
        {
            foreach (var alt in alternates)
                timestamps.Add(alt.StartSeconds);
        }

        timestamps.Sort();
        return new TablatureLineHit(pageIndex, matched.LineIndex, matched.Line, primaryStart, timestamps);
    }

    private static List<ResolvedTablatureSegment> ResolveOverlaps(List<RawEntry> sorted)
    {
        var starts = new double[sorted.Count];
        var ends = new double[sorted.Count];

        for (var i = 0; i < sorted.Count; i++)
        {
            starts[i] = sorted[i].Start;
            ends[i] = sorted[i].End;
        }

        // Resolve consecutive overlaps (common in legacy 2-line alternating extractions where
        // each line stays visible on screen while the adjacent slot plays).
        for (var i = 0; i < sorted.Count - 1; i++)
        {
            if (ends[i] <= starts[i + 1])
                continue;

            var split = sorted[i + 1].HasExplicitActive
                ? starts[i + 1]
                : (starts[i + 1] + ends[i]) * 0.5;

            split = Math.Clamp(split, starts[i] + _minSegmentDurationSeconds, Math.Max(starts[i] + _minSegmentDurationSeconds, ends[i + 1] - _minSegmentDurationSeconds));
            ends[i] = split;
            starts[i + 1] = split;
            if (ends[i + 1] < starts[i + 1] + _minSegmentDurationSeconds)
                ends[i + 1] = starts[i + 1] + _minSegmentDurationSeconds;
        }

        var result = new List<ResolvedTablatureSegment>(sorted.Count);
        for (var i = 0; i < sorted.Count; i++)
        {
            var e = sorted[i];
            result.Add(new ResolvedTablatureSegment(
                e.PageIndex,
                e.ImageId,
                e.LineIndex,
                starts[i],
                Math.Max(starts[i] + _minSegmentDurationSeconds, ends[i]),
                e.TopY,
                e.BottomY,
                e.LeftX,
                e.RightX,
                e.IsAlternate,
                e.Keyframes));
        }

        return result;
    }

    private readonly record struct RawEntry(
        int PageIndex,
        Guid ImageId,
        int LineIndex,
        double Start,
        double End,
        double TopY,
        double BottomY,
        double LeftX,
        double RightX,
        bool IsAlternate,
        bool HasExplicitActive,
        IReadOnlyList<TablaturePlayheadKeyframe>? Keyframes);
}
