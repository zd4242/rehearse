using Rehearse.Models;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Services.TablatureExtraction;

/// <summary>
/// Removes moving playheads and measure highlights from extracted line segments using
/// chroma-highlight column exclusion + per-pixel temporal median, then trims borders consistently.
/// </summary>
public sealed class TemporalPlayheadCleaner(StaffCombRegionDetector regionDetector)
{
    private const int _neutralChromaThreshold = 28;
    private const int _columnTintDistanceThreshold = 22;
    private const int _inkDiffFromBgThreshold = 20;
    private const int _horizontalTrimPaddingPx = 8;
    private const int _verticalTrimPaddingPx = 6;
    private const double _playheadColumnDiffThreshold = 18.0;
    private const double _playheadSimplifyEpsilon = 0.01;
    private const int _maxPlayheadKeyframes = 20;

    public IReadOnlyList<CleanedTabLine> CleanSegments(IReadOnlyList<ExtractedLineSegment> segments)
    {
        var provisional = new List<CleanedTabLine>(segments.Count);

        for (var i = 0; i < segments.Count; i++)
        {
            var cleaned = CleanSegment(segments[i], i);
            if (cleaned != null)
                provisional.Add(cleaned);
        }

        return TrimConsistently(provisional);
    }

    /// <summary>
    /// Cleans one segment independently so streaming callers can drop its raw frames right away.
    /// </summary>
    public CleanedTabLine? CleanSegment(ExtractedLineSegment seg, int index)
    {
        if (seg.Frames.Count == 0)
            return null;

        var rawFrame = seg.Frames[seg.Frames.Count / 2];
        var bgColor = EstimateSegmentBackgroundColor(seg.Frames);
        var isDarkMode = bgColor.Luma < 128.0;
        var cleanedImage = seg.Frames.Count == 1
            ? rawFrame
            : ComputePlayheadFreeComposite(seg.Frames, bgColor);

        var gray = ImageProcessingPrimitives.ToGrayscale(cleanedImage);
        var bands = regionDetector.DetectStaffBandsInFrame(
            gray, cleanedImage.Width, cleanedImage.Height, lineCount: 6, minSpanRatio: 0.45);
        IReadOnlyList<int> staffRows = bands.Count > 0 ? bands[0].LineRows : [];
        ImageRect? staffBounds = bands.Count > 0 ? bands[0].Bounds : null;

        var activeStart = seg.ActiveStartSeconds;
        var activeEnd = seg.ActiveEndSeconds;
        IReadOnlyList<TablaturePlayheadKeyframe>? playheadKeyframes = null;

        if (seg.FrameTimestampsSeconds is { } timestamps
            && timestamps.Count == seg.Frames.Count
            && seg.Frames.Count >= 2)
        {
            playheadKeyframes = ExtractPlayheadKeyframes(
                seg.Frames,
                timestamps,
                cleanedImage,
                staffBounds,
                seg.StartSeconds,
                seg.EndSeconds,
                ref activeStart,
                ref activeEnd);
        }

        return new CleanedTabLine(
            Index: index,
            SlotIndex: seg.SlotIndex,
            StartSeconds: seg.StartSeconds,
            EndSeconds: seg.EndSeconds,
            CleanedImage: cleanedImage,
            RawImage: rawFrame,
            IsDarkMode: isDarkMode,
            BackgroundColor: bgColor,
            StaffRows: staffRows,
            MeasureHeaderSample: seg.MeasureHeaderSample,
            ActiveStartSeconds: activeStart,
            StaffBounds: staffBounds,
            ActiveEndSeconds: activeEnd,
            PlayheadKeyframes: playheadKeyframes);
    }

    public BgrImage ComputePlayheadFreeComposite(IReadOnlyList<BgrImage> frames, RgbColor bgColor)
    {
        var width = frames[0].Width;
        var height = frames[0].Height;
        var frameCount = frames.Count;

        if (frameCount == 1)
            return frames[0];

        var isNeutralBackground = bgColor.ChromaSpread <= _neutralChromaThreshold;
        var isColumnTinted = new bool[frameCount, width];

        if (isNeutralBackground)
        {
            Span<byte> colR = stackalloc byte[(height + 1) / 2];
            Span<byte> colG = stackalloc byte[(height + 1) / 2];
            Span<byte> colB = stackalloc byte[(height + 1) / 2];

            for (var f = 0; f < frameCount; f++)
            {
                var px = frames[f].Pixels;
                var stride = frames[f].Stride;

                for (var x = 0; x < width; x++)
                {
                    var n = 0;
                    var offsetX = x * 3;
                    for (var y = 0; y < height; y += 2)
                    {
                        var idx = y * stride + offsetX;
                        colB[n] = px[idx];
                        colG[n] = px[idx + 1];
                        colR[n] = px[idx + 2];
                        n++;
                    }

                    // Most pixels in any column are background, so the column median captures
                    // any playhead or measure-box tint covering column x in frame f.
                    var medR = ImageProcessingPrimitives.MedianByte(colR[..n]);
                    var medG = ImageProcessingPrimitives.MedianByte(colG[..n]);
                    var medB = ImageProcessingPrimitives.MedianByte(colB[..n]);

                    var dist = Math.Max(
                        Math.Abs(medR - bgColor.R),
                        Math.Max(Math.Abs(medG - bgColor.G), Math.Abs(medB - bgColor.B)));

                    if (dist > _columnTintDistanceThreshold)
                        isColumnTinted[f, x] = true;
                }
            }
        }

        var dst = new byte[width * height * 3];
        var dstStride = width * 3;

        Span<byte> bufB = stackalloc byte[frameCount];
        Span<byte> bufG = stackalloc byte[frameCount];
        Span<byte> bufR = stackalloc byte[frameCount];
        Span<int> validFrames = stackalloc int[frameCount];

        for (var x = 0; x < width; x++)
        {
            var validCount = 0;
            for (var f = 0; f < frameCount; f++)
            {
                if (!isColumnTinted[f, x])
                    validFrames[validCount++] = f;
            }

            // Fall back to all frames if every frame in the segment tinted this column.
            if (validCount == 0)
            {
                for (var f = 0; f < frameCount; f++)
                    validFrames[validCount++] = f;
            }

            var offsetX = x * 3;
            for (var y = 0; y < height; y++)
            {
                var rowOffset = y * dstStride + offsetX;

                for (var k = 0; k < validCount; k++)
                {
                    var src = frames[validFrames[k]].Pixels;
                    bufB[k] = src[rowOffset];
                    bufG[k] = src[rowOffset + 1];
                    bufR[k] = src[rowOffset + 2];
                }

                dst[rowOffset] = ImageProcessingPrimitives.MedianByte(bufB[..validCount]);
                dst[rowOffset + 1] = ImageProcessingPrimitives.MedianByte(bufG[..validCount]);
                dst[rowOffset + 2] = ImageProcessingPrimitives.MedianByte(bufR[..validCount]);
            }
        }

        return new BgrImage(width, height, dst);
    }

    private static RgbColor EstimateSegmentBackgroundColor(IReadOnlyList<BgrImage> frames)
    {
        var rs = new List<byte>(frames.Count);
        var gs = new List<byte>(frames.Count);
        var bs = new List<byte>(frames.Count);

        for (var i = 0; i < frames.Count; i++)
        {
            var c = ImageProcessingPrimitives.EstimateBackgroundColor(frames[i]);
            rs.Add(c.R);
            gs.Add(c.G);
            bs.Add(c.B);
        }

        return new RgbColor(
            ImageProcessingPrimitives.MedianByte(rs),
            ImageProcessingPrimitives.MedianByte(gs),
            ImageProcessingPrimitives.MedianByte(bs));
    }

    /// <summary>
    /// Crops every line to the shared ink bounds so margins and staff alignment match across lines.
    /// </summary>
    public static IReadOnlyList<CleanedTabLine> TrimConsistently(IReadOnlyList<CleanedTabLine> lines)
    {
        if (lines.Count == 0)
            return lines;

        // Only unify horizontal trim across lines that share the same source dimensions.
        var refW = lines[0].CleanedImage.Width;
        var refH = lines[0].CleanedImage.Height;
        if (lines.Any(l => l.CleanedImage.Width != refW || l.CleanedImage.Height != refH))
            return lines;

        var (minX, maxX, minY, maxY) = FindSharedInkBounds(lines, leftLimit: 0, rightLimit: refW);
        if (maxX <= minX || maxY <= minY)
            return lines;

        var (leftLimit, rightLimit) = FindStaticOuterBorderLimits(lines, minX, maxX, refW, refH);
        if (leftLimit > 0 || rightLimit < refW)
        {
            if (rightLimit <= leftLimit)
                return lines;

            (minX, maxX, minY, maxY) = FindSharedInkBounds(lines, leftLimit, rightLimit);
            if (maxX <= minX || maxY <= minY)
                return lines;
        }

        var trimLeft = Math.Max(leftLimit, minX - _horizontalTrimPaddingPx);
        var trimRight = Math.Min(rightLimit, maxX + 1 + _horizontalTrimPaddingPx);
        var trimTop = Math.Max(0, minY - _verticalTrimPaddingPx);
        var trimBottom = Math.Min(refH, maxY + 1 + _verticalTrimPaddingPx);
        var trimRect = new ImageRect(trimLeft, trimTop, trimRight - trimLeft, trimBottom - trimTop).Clamp(refW, refH);

        if (trimRect.X == 0 && trimRect.Y == 0 && trimRect.Width == refW && trimRect.Height == refH)
            return lines;

        var trimmed = new List<CleanedTabLine>(lines.Count);
        foreach (var line in lines)
        {
            var shiftedStaffRows = line.StaffRows
                .Select(r => r - trimRect.Y)
                .Where(r => r >= 0 && r < trimRect.Height)
                .ToList();

            ImageRect? shiftedStaffBounds = line.StaffBounds is { } sb
                ? new ImageRect(sb.X - trimRect.X, sb.Y - trimRect.Y, sb.Width, sb.Height)
                    .Clamp(trimRect.Width, trimRect.Height)
                : null;

            IReadOnlyList<TablaturePlayheadKeyframe>? remappedKeyframes = null;
            if (line.PlayheadKeyframes is { Count: > 0 } keyframes && trimRect.Width > 0)
            {
                remappedKeyframes = keyframes
                    .Select(k => new TablaturePlayheadKeyframe(
                        k.RelativeTime,
                        Math.Round(Math.Clamp((k.NormalizedX * refW - trimRect.X) / trimRect.Width, 0.0, 1.0), 4)))
                    .ToList();
            }

            trimmed.Add(line with
            {
                CleanedImage = line.CleanedImage.Crop(trimRect),
                RawImage = line.RawImage.Crop(trimRect),
                StaffRows = shiftedStaffRows,
                StaffBounds = shiftedStaffBounds,
                PlayheadKeyframes = remappedKeyframes
            });
        }

        return trimmed;
    }

    private static (int MinX, int MaxX, int MinY, int MaxY) FindSharedInkBounds(
        IReadOnlyList<CleanedTabLine> lines,
        int leftLimit,
        int rightLimit)
    {
        var minX = rightLimit;
        var maxX = -1;
        var minY = lines[0].CleanedImage.Height;
        var maxY = -1;

        foreach (var line in lines)
        {
            var (lx, rx, ty, by) = FindInkBounds(line.CleanedImage, line.BackgroundColor, leftLimit, rightLimit);
            if (rx < lx || by < ty)
                continue;

            minX = Math.Min(minX, lx);
            maxX = Math.Max(maxX, rx);
            minY = Math.Min(minY, ty);
            maxY = Math.Max(maxY, by);
        }

        return (minX, maxX, minY, maxY);
    }

    /// <summary>
    /// Detects static full-height vertical window/crop borders near the outer left or right edges
    /// (extending outside the staff band across most lines) so they are trimmed out before overlap merging.
    /// </summary>
    private static (int LeftLimit, int RightLimit) FindStaticOuterBorderLimits(
        IReadOnlyList<CleanedTabLine> lines,
        int minX,
        int maxX,
        int width,
        int height)
    {
        var staffTops = new List<int>(lines.Count);
        var staffBottoms = new List<int>(lines.Count);
        foreach (var line in lines)
        {
            if (line.StaffRows.Count >= 2)
            {
                staffTops.Add(line.StaffRows[0]);
                staffBottoms.Add(line.StaffRows[^1]);
            }
        }

        if (staffTops.Count == 0)
            return (0, width);

        staffTops.Sort();
        staffBottoms.Sort();
        var staffTop = staffTops[staffTops.Count / 2];
        var staffBottom = staffBottoms[staffBottoms.Count / 2];

        var hasTopMargin = staffTop >= 4;
        var hasBottomMargin = height - 1 - staffBottom >= 4;
        if (!hasTopMargin && !hasBottomMargin)
            return (0, width);

        var spanWidth = maxX - minX + 1;
        var maxBorderBandPx = Math.Clamp(spanWidth / 12, 12, 64);
        var requiredLines = Math.Max(1, (lines.Count + 1) / 2);

        var leftLimit = 0;
        var leftBandEnd = Math.Min(maxX, minX + maxBorderBandPx);
        for (var x = minX; x <= leftBandEnd; x++)
        {
            if (IsStaticFullHeightBorderColumn(lines, x, height, staffTop, staffBottom, hasTopMargin, hasBottomMargin, requiredLines))
                leftLimit = x + 1;
        }

        var rightLimit = width;
        var rightBandStart = Math.Max(minX, maxX - maxBorderBandPx);
        for (var x = maxX; x >= rightBandStart; x--)
        {
            if (IsStaticFullHeightBorderColumn(lines, x, height, staffTop, staffBottom, hasTopMargin, hasBottomMargin, requiredLines))
                rightLimit = x;
        }

        return (leftLimit, rightLimit);
    }

    private static bool IsStaticFullHeightBorderColumn(
        IReadOnlyList<CleanedTabLine> lines,
        int x,
        int height,
        int staffTop,
        int staffBottom,
        bool hasTopMargin,
        bool hasBottomMargin,
        int requiredLines)
    {
        var matchingLines = 0;
        var topEnd = staffTop - 1;
        var bottomStart = staffBottom + 2;
        var bottomCount = height - bottomStart;

        foreach (var line in lines)
        {
            var img = line.CleanedImage;
            var px = img.Pixels;
            var stride = img.Stride;
            var bg = line.BackgroundColor;
            var offsetX = x * 3;

            var totalHits = 0;
            var topHits = 0;
            var bottomHits = 0;

            for (var y = 0; y < height; y++)
            {
                var i = y * stride + offsetX;
                var diff = Math.Max(
                    Math.Abs(px[i] - bg.B),
                    Math.Max(Math.Abs(px[i + 1] - bg.G), Math.Abs(px[i + 2] - bg.R)));

                if (diff < _inkDiffFromBgThreshold)
                    continue;

                totalHits++;
                if (hasTopMargin && y < topEnd)
                    topHits++;

                if (hasBottomMargin && y >= bottomStart)
                    bottomHits++;
            }

            if ((double)totalHits / height < 0.80)
                continue;

            if (hasTopMargin && (double)topHits / topEnd < 0.65)
                continue;

            if (hasBottomMargin && (double)bottomHits / bottomCount < 0.65)
                continue;

            matchingLines++;
            if (matchingLines >= requiredLines)
                return true;
        }

        return false;
    }

    private static (int MinX, int MaxX, int MinY, int MaxY) FindInkBounds(
        BgrImage image,
        RgbColor bg,
        int leftLimit,
        int rightLimit)
    {
        var minX = rightLimit;
        var maxX = -1;
        var minY = image.Height;
        var maxY = -1;

        var px = image.Pixels;
        var stride = image.Stride;
        var xStart = Math.Clamp(leftLimit, 0, image.Width);
        var xEnd = Math.Clamp(rightLimit, xStart, image.Width);

        for (var y = 0; y < image.Height; y++)
        {
            var row = y * stride;
            for (var x = xStart; x < xEnd; x++)
            {
                var i = row + x * 3;
                var diff = Math.Max(
                    Math.Abs(px[i] - bg.B),
                    Math.Max(Math.Abs(px[i + 1] - bg.G), Math.Abs(px[i + 2] - bg.R)));

                if (diff >= _inkDiffFromBgThreshold)
                {
                    if (x < minX)
                        minX = x;

                    if (x > maxX)
                        maxX = x;

                    if (y < minY)
                        minY = y;

                    if (y > maxY)
                        maxY = y;
                }
            }
        }

        return (minX, maxX, minY, maxY);
    }

    public static IReadOnlyList<TablaturePlayheadKeyframe>? ExtractPlayheadKeyframes(
        IReadOnlyList<BgrImage> frames,
        IReadOnlyList<double> timestamps,
        BgrImage cleanedImage,
        ImageRect? staffBounds,
        double segmentStartSeconds,
        double segmentEndSeconds,
        ref double activeStartSeconds,
        ref double activeEndSeconds)
    {
        var width = cleanedImage.Width;
        var height = cleanedImage.Height;
        if (width < 16 || height < 8 || frames.Count < 2 || timestamps.Count != frames.Count)
            return null;

        var yStart = staffBounds is { Height: >= 4 } sb ? Math.Clamp(sb.Y, 0, height - 1) : (int)(height * 0.15);
        var yEnd = staffBounds is { Height: >= 4 } sb2 ? Math.Clamp(sb2.Bottom, yStart + 1, height) : (int)(height * 0.85);
        var rowStep = Math.Max(1, (yEnd - yStart) / 32);

        var orderedIndices = Enumerable.Range(0, frames.Count)
            .OrderBy(i => timestamps[i])
            .ToList();

        var rawObservations = new List<(double Time, double NormX)>(frames.Count);
        var colDiff = new double[width];
        var cleanPx = cleanedImage.Pixels;
        var stride = cleanedImage.Stride;

        foreach (var idx in orderedIndices)
        {
            var frame = frames[idx];
            if (frame.Width != width || frame.Height != height)
                continue;

            var px = frame.Pixels;
            Array.Clear(colDiff);

            for (var x = 0; x < width; x++)
            {
                var offsetX = x * 3;
                double sum = 0;
                var samples = 0;

                for (var y = yStart; y < yEnd; y += rowStep)
                {
                    var p = y * stride + offsetX;
                    var diff = Math.Max(
                        Math.Abs(px[p] - cleanPx[p]),
                        Math.Max(Math.Abs(px[p + 1] - cleanPx[p + 1]), Math.Abs(px[p + 2] - cleanPx[p + 2])));
                    sum += diff;
                    samples++;
                }

                colDiff[x] = samples > 0 ? sum / samples : 0;
            }

            if (TryFindPlayheadPeakCentroid(colDiff, out var centroidX))
                rawObservations.Add((timestamps[idx], Math.Clamp(centroidX / width, 0.0, 1.0)));
        }

        if (rawObservations.Count < 2)
            return null;

        // Extract the longest left-to-right monotonic playhead pass, tolerating slight 2% jitter.
        var monotonic = SelectLongestMonotonicRun(rawObservations, backwardTolerance: 0.02);
        if (monotonic.Count < 2)
            return null;

        var xSpan = monotonic[^1].NormX - monotonic[0].NormX;
        var timeSpan = monotonic[^1].Time - monotonic[0].Time;
        if (xSpan < 0.15 || timeSpan <= 0.15)
            return null;

        var refinedStart = Math.Clamp(monotonic[0].Time, segmentStartSeconds, segmentEndSeconds);
        var refinedEnd = Math.Clamp(monotonic[^1].Time, refinedStart + 0.05, Math.Max(segmentEndSeconds, refinedStart + 0.05));
        activeStartSeconds = refinedStart;
        activeEndSeconds = refinedEnd;

        var normalized = new List<TablaturePlayheadKeyframe>(monotonic.Count);
        var denom = Math.Max(0.001, refinedEnd - refinedStart);
        var runningMaxX = 0.0;

        foreach (var (time, normX) in monotonic)
        {
            var relT = Math.Clamp((time - refinedStart) / denom, 0.0, 1.0);
            var clampedX = Math.Clamp(Math.Max(runningMaxX, normX), 0.0, 1.0);
            runningMaxX = clampedX;
            normalized.Add(new TablaturePlayheadKeyframe(Math.Round(relT, 4), Math.Round(clampedX, 4)));
        }

        return SimplifyKeyframes(normalized, _playheadSimplifyEpsilon, _maxPlayheadKeyframes);
    }

    private static bool TryFindPlayheadPeakCentroid(double[] colDiff, out double centroidX)
    {
        centroidX = 0;
        var width = colDiff.Length;
        var maxAllowedRun = Math.Max(4, (int)(width * 0.35));

        var bestStart = -1;
        var bestEnd = -1;
        var bestScore = 0.0;

        var x = 0;
        while (x < width)
        {
            if (colDiff[x] < _playheadColumnDiffThreshold)
            {
                x++;
                continue;
            }

            var runStart = x;
            var gap = 0;
            while (x < width)
            {
                if (colDiff[x] >= _playheadColumnDiffThreshold)
                {
                    gap = 0;
                    x++;
                }
                else if (gap < 2)
                {
                    gap++;
                    x++;
                }
                else
                {
                    break;
                }
            }

            var runEnd = x - gap;
            var runWidth = runEnd - runStart;
            if (runWidth < 1 || runWidth > maxAllowedRun)
                continue;

            double energy = 0;
            for (var i = runStart; i < runEnd; i++)
                energy += colDiff[i];

            if (energy > bestScore)
            {
                bestScore = energy;
                bestStart = runStart;
                bestEnd = runEnd;
            }
        }

        if (bestStart < 0 || bestScore <= 0)
            return false;

        double weightedSum = 0;
        double weightTotal = 0;
        for (var i = bestStart; i < bestEnd; i++)
        {
            var w = Math.Max(0, colDiff[i] - (_playheadColumnDiffThreshold * 0.5));
            weightedSum += (i + 0.5) * w;
            weightTotal += w;
        }

        if (weightTotal <= 0)
            return false;

        centroidX = weightedSum / weightTotal;
        return true;
    }

    private static List<(double Time, double NormX)> SelectLongestMonotonicRun(
        List<(double Time, double NormX)> points,
        double backwardTolerance)
    {
        var n = points.Count;
        var dp = new int[n];
        var prev = new int[n];
        var bestEnd = 0;

        for (var i = 0; i < n; i++)
        {
            dp[i] = 1;
            prev[i] = -1;

            for (var j = 0; j < i; j++)
            {
                if (points[i].Time <= points[j].Time)
                    continue;

                if (points[i].NormX + backwardTolerance < points[j].NormX)
                    continue;

                if (dp[j] + 1 > dp[i])
                {
                    dp[i] = dp[j] + 1;
                    prev[i] = j;
                }
            }

            if (dp[i] > dp[bestEnd])
                bestEnd = i;
        }

        var result = new List<(double Time, double NormX)>(dp[bestEnd]);
        for (var cur = bestEnd; cur >= 0; cur = prev[cur])
            result.Add(points[cur]);

        result.Reverse();
        return result;
    }

    private static List<TablaturePlayheadKeyframe> SimplifyKeyframes(
        List<TablaturePlayheadKeyframe> points,
        double epsilon,
        int maxPoints)
    {
        if (points.Count <= 2)
            return points;

        var keep = new bool[points.Count];
        keep[0] = true;
        keep[^1] = true;
        SimplifyRecursive(points, 0, points.Count - 1, epsilon, keep);

        var simplified = new List<TablaturePlayheadKeyframe>();
        for (var i = 0; i < points.Count; i++)
        {
            if (keep[i])
                simplified.Add(points[i]);
        }

        if (simplified.Count <= maxPoints)
            return simplified;

        var decimated = new List<TablaturePlayheadKeyframe>(maxPoints);
        for (var i = 0; i < maxPoints; i++)
        {
            var srcIdx = (int)Math.Round((double)i * (simplified.Count - 1) / (maxPoints - 1));
            decimated.Add(simplified[srcIdx]);
        }

        return decimated;
    }

    private static void SimplifyRecursive(
        List<TablaturePlayheadKeyframe> points,
        int start,
        int end,
        double epsilon,
        bool[] keep)
    {
        if (end <= start + 1)
            return;

        var a = points[start];
        var b = points[end];
        var dt = b.RelativeTime - a.RelativeTime;
        var maxDist = 0.0;
        var bestIdx = -1;

        for (var i = start + 1; i < end; i++)
        {
            var expectedX = dt > 1e-6
                ? a.NormalizedX + (b.NormalizedX - a.NormalizedX) * ((points[i].RelativeTime - a.RelativeTime) / dt)
                : a.NormalizedX;

            var dist = Math.Abs(points[i].NormalizedX - expectedX);
            if (dist > maxDist)
            {
                maxDist = dist;
                bestIdx = i;
            }
        }

        if (bestIdx >= 0 && maxDist > epsilon)
        {
            keep[bestIdx] = true;
            SimplifyRecursive(points, start, bestIdx, epsilon, keep);
            SimplifyRecursive(points, bestIdx, end, epsilon, keep);
        }
    }
}
