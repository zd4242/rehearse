using System.Threading;
using Rehearse.Services.TablatureExtraction.Contracts;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Services.TablatureExtraction;

/// <summary>
/// Classical CV tablature region detector using periodic 6-line horizontal staff comb detection,
/// 5-line standard notation pairing, and fretboard distractor rejection (flat-background dominance,
/// zero-slope verification, and temporal spatial lock).
/// </summary>
public sealed class StaffCombRegionDetector : ITablatureRegionDetector
{
    private const double _minFlatBackgroundRatio = 0.62;
    private const double _minHorizontalSpanRatio = 0.40;
    private const double _minSpacingJitterPx = 1.8;
    private const double _minPeakRidgeEnergy = 4.5;
    private const double _minActiveColumnRidge = 7.0;
    private const double _minAverageRowEnergy = 6.0;

    public Task<TablatureRegionProposal> DetectAsync(
        IReadOnlyList<VideoFrame> sampleFrames,
        CancellationToken cancellationToken = default)
    {
        if (sampleFrames.Count == 0)
            return Task.FromResult(TablatureRegionProposal.NotFound);

        var detectionsPerFrame = new List<(int FrameIndex, double Timestamp, List<StaffBand> TabBands, List<StaffBand> NotationBands)>();

        for (var i = 0; i < sampleFrames.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var frame = sampleFrames[i];
            var gray = ImageProcessingPrimitives.ToGrayscale(frame.Image);
            var tabBands = DetectStaffBandsInFrame(gray, frame.Image.Width, frame.Image.Height, lineCount: 6, minSpanRatio: _minHorizontalSpanRatio);
            var notationBands = tabBands.Count > 0
                ? DetectStaffBandsInFrame(gray, frame.Image.Width, frame.Image.Height, lineCount: 5, minSpanRatio: _minHorizontalSpanRatio * 0.85)
                : [];

            if (tabBands.Count > 0)
                detectionsPerFrame.Add((i, frame.TimestampSeconds, tabBands, notationBands));
        }

        if (detectionsPerFrame.Count == 0)
            return Task.FromResult(TablatureRegionProposal.NotFound);

        var frameWidth = sampleFrames[0].Image.Width;
        var frameHeight = sampleFrames[0].Image.Height;

        var clusters = ClusterTabBandsAcrossTime(detectionsPerFrame);
        if (clusters.Count == 0)
            return Task.FromResult(TablatureRegionProposal.NotFound);

        // Sort clusters by temporal support & confidence, then keep up to 2 vertically distinct slots.
        var minRequiredSupport = sampleFrames.Count >= 4 ? 2 : 1;
        var persistentClusters = clusters
            .Where(c => c.Occurrences.Count >= minRequiredSupport)
            .OrderByDescending(c => c.TotalScore)
            .ToList();

        if (persistentClusters.Count == 0)
            persistentClusters = [clusters.OrderByDescending(c => c.TotalScore).First()];

        var primaryCluster = persistentClusters[0];
        BandCluster? secondaryCluster = null;

        foreach (var candidate in persistentClusters.Skip(1))
        {
            var overlapY = VerticalOverlapRatio(primaryCluster.MedianTabRect, candidate.MedianTabRect);
            var spacingRatio = Math.Min(primaryCluster.MedianSpacing, candidate.MedianSpacing)
                               / Math.Max(0.1, Math.Max(primaryCluster.MedianSpacing, candidate.MedianSpacing));
            var widthRatio = (double)Math.Min(primaryCluster.MedianTabRect.Width, candidate.MedianTabRect.Width)
                             / Math.Max(1, Math.Max(primaryCluster.MedianTabRect.Width, candidate.MedianTabRect.Width));

            if (overlapY < 0.25
                && spacingRatio >= 0.78
                && widthRatio >= 0.75
                && candidate.Occurrences.Count >= Math.Max(1, primaryCluster.Occurrences.Count / 2))
            {
                secondaryCluster = candidate;
                break;
            }
        }

        // Order slots top-to-bottom when two alternating lines are present.
        if (secondaryCluster != null && secondaryCluster.MedianTabRect.Y < primaryCluster.MedianTabRect.Y)
            (primaryCluster, secondaryCluster) = (secondaryCluster, primaryCluster);

        var primaryTabRect = PadTabRect(primaryCluster.MedianTabRect, primaryCluster.MedianSpacing, frameWidth, frameHeight);
        var primaryFullRect = BuildPairedFullSystemRect(primaryCluster, primaryTabRect, detectionsPerFrame, frameWidth, frameHeight);

        ImageRect? secondaryTabRect = null;
        ImageRect? secondaryFullRect = null;
        var layoutMode = TablatureLayoutMode.SingleLine;

        if (secondaryCluster != null)
        {
            layoutMode = TablatureLayoutMode.DualAlternating;
            secondaryTabRect = PadTabRect(secondaryCluster.MedianTabRect, secondaryCluster.MedianSpacing, frameWidth, frameHeight);
            secondaryFullRect = BuildPairedFullSystemRect(secondaryCluster, secondaryTabRect.Value, detectionsPerFrame, frameWidth, frameHeight);
        }

        var bestOccurrence = primaryCluster.Occurrences
            .OrderByDescending(o => o.Band.Confidence)
            .First();

        var confidence = Math.Clamp(primaryCluster.AverageConfidence, 0.0, 1.0);

        return Task.FromResult(new TablatureRegionProposal(
            Found: true,
            LayoutMode: layoutMode,
            TabOnlyRect: primaryTabRect,
            FullSystemRect: primaryFullRect,
            SecondaryTabRect: secondaryTabRect,
            SecondaryFullSystemRect: secondaryFullRect,
            BestPreviewTimestampSeconds: bestOccurrence.Timestamp,
            BestPreviewFrameIndex: bestOccurrence.FrameIndex,
            Confidence: confidence));
    }

    /// <summary>
    /// Fast presence check for Stage 2 cropped frames: verifies that a 6-line (or 5-line) staff
    /// comb on a locally flat background is still visible in the frame.
    /// </summary>
    public double EvaluateTabPresenceConfidence(ReadOnlySpan<byte> gray, int width, int height)
    {
        var bands = DetectStaffBandsInFrame(gray, width, height, lineCount: 6, minSpanRatio: 0.50);
        if (bands.Count > 0)
            return bands[0].Confidence;

        return 0.0;
    }

    /// <summary>
    /// Returns a one-line diagnostic explaining why a cropped frame did or did not pass 6-line
    /// presence detection. Used only for debug logging when extraction yields zero segments.
    /// </summary>
    public string DiagnosePresence(ReadOnlySpan<byte> gray, int width, int height)
    {
        var profile = ImageProcessingPrimitives.ComputeHorizontalLineProfile(gray, width, height, 1, width - 1);
        var peaks = FindProfilePeaks(profile);
        if (peaks.Count < 6)
            return $"only {peaks.Count} peaks (maxProfile={profile.DefaultIfEmpty().Max():F1}) in {width}x{height}";

        var minSpacing = Math.Max(4.0, height * 0.008);
        var maxSpacing = Math.Max(14.0, (height - 4.0) / 5.0);
        var combsFound = 0;
        var lastRejection = "no 6-peak comb";

        for (var i = 0; i < peaks.Count; i++)
        {
            for (var j = i + 5; j < peaks.Count; j++)
            {
                var d = (double)(peaks[j] - peaks[i]) / 5.0;
                if (d < minSpacing)
                    continue;

                if (d > maxSpacing)
                    break;

                var maxJitter = Math.Max(_minSpacingJitterPx, d * 0.09);
                var rows = new int[6];
                rows[0] = peaks[i];
                rows[5] = peaks[j];
                var ok = true;
                for (var k = 1; k < 5; k++)
                {
                    var p = FindClosestPeak(peaks, peaks[i] + k * d, maxJitter);
                    if (p < 0 || p <= rows[k - 1])
                    {
                        ok = false;
                        break;
                    }

                    rows[k] = p;
                }

                if (!ok || rows[4] >= rows[5])
                    continue;

                combsFound++;
                lastRejection = ExplainBandRejection(gray, width, height, rows, d, 0.50);
                if (lastRejection == "valid")
                    return $"valid comb d={d:F1} rows=[{string.Join(',', rows)}]";
            }
        }

        return $"peaks={peaks.Count} [{string.Join(',', peaks.Take(12))}], combs={combsFound}, spacingRange=[{minSpacing:F1}..{maxSpacing:F1}], reason={lastRejection}";
    }

    private static string ExplainBandRejection(
        ReadOnlySpan<byte> gray,
        int width,
        int height,
        int[] lineRows,
        double spacing,
        double minSpanRatio)
    {
        if (lineRows[0] < 2 || lineRows[^1] >= height - 2)
            return $"edge-clipped top={lineRows[0]} bottom={lineRows[^1]} h={height}";

        var minActiveRows = Math.Max(3, (int)Math.Ceiling(lineRows.Length * 0.66));
        var activeCols = new bool[width];
        for (var x = 1; x < width - 1; x++)
        {
            var hits = 0;
            for (var r = 0; r < lineRows.Length; r++)
            {
                var y = lineRows[r];
                var center = gray[y * width + x];
                var r1 = Math.Abs(center - ((gray[(y - 1) * width + x] + gray[(y + 1) * width + x]) * 0.5));
                var r2 = Math.Abs(center - ((gray[(y - 2) * width + x] + gray[(y + 2) * width + x]) * 0.5));
                if (Math.Max(r1, r2) >= _minActiveColumnRidge)
                    hits++;
            }

            if (hits >= minActiveRows)
                activeCols[x] = true;
        }

        var (xLeft, xRight) = FindLongestHorizontalRun(activeCols, Math.Max(12, (int)Math.Round(spacing * 3.0)));
        var spanWidth = xRight - xLeft + 1;
        var spanRatio = (double)spanWidth / width;
        if (spanRatio < minSpanRatio)
            return $"spanRatio={spanRatio:F2} < {minSpanRatio:F2}";

        var rowEnergySum = 0.0;
        for (var r = 0; r < lineRows.Length; r++)
            rowEnergySum += ComputeRowSpanRidge(gray, width, lineRows[r], xLeft, xRight);

        var gapEnergySum = 0.0;
        for (var r = 0; r < lineRows.Length - 1; r++)
            gapEnergySum += ComputeRowSpanRidge(gray, width, (lineRows[r] + lineRows[r + 1]) / 2, xLeft, xRight);

        var avgRowEnergy = rowEnergySum / lineRows.Length;
        var avgGapEnergy = gapEnergySum / (lineRows.Length - 1);
        var peakToValley = avgRowEnergy / Math.Max(1.0, avgGapEnergy);
        if (avgRowEnergy < _minAverageRowEnergy || peakToValley < 2.1)
            return $"rowEnergy={avgRowEnergy:F1}, peakToValley={peakToValley:F2}";

        var third = Math.Max(1, spanWidth / 3);
        var minLineBalance = 1.0;
        for (var r = 0; r < lineRows.Length; r++)
        {
            var leftE = ComputeRowSpanRidge(gray, width, lineRows[r], xLeft, xLeft + third);
            var rightE = ComputeRowSpanRidge(gray, width, lineRows[r], xRight - third, xRight);
            minLineBalance = Math.Min(minLineBalance, Math.Min(leftE, rightE) / Math.Max(1.0, Math.Max(leftE, rightE)));
        }

        if (minLineBalance < 0.55)
            return $"minLineBalance={minLineBalance:F2}";

        var flatRatio = ComputeFlatBackgroundRatio(gray, width, lineRows, xLeft, xRight);
        if (flatRatio < _minFlatBackgroundRatio)
            return $"flatRatio={flatRatio:F2}";

        var smoothness = ComputeInterLineSmoothnessRatio(gray, width, lineRows, xLeft, xRight);
        if (smoothness < 0.72)
            return $"smoothness={smoothness:F2}";

        var clutter = ComputeFullHeightVerticalEdgeRatio(gray, width, lineRows, xLeft, xRight);
        if (clutter > 0.14)
            return $"verticalClutter={clutter:F2}";

        return "valid";
    }

    /// <summary>
    /// Detects all valid N-line horizontal staff bands in a single grayscale frame.
    /// </summary>
    public List<StaffBand> DetectStaffBandsInFrame(
        ReadOnlySpan<byte> gray,
        int width,
        int height,
        int lineCount,
        double minSpanRatio)
    {
        var profile = ImageProcessingPrimitives.ComputeHorizontalLineProfile(gray, width, height, 1, width - 1);
        var peaks = FindProfilePeaks(profile);
        if (peaks.Count < lineCount)
            return [];

        var intervals = Math.Max(1, lineCount - 1);
        var minSpacing = Math.Max(4.0, height * 0.008);
        // A tightly cropped N-line staff spans (N - 1) intervals across almost the full crop height.
        var maxSpacing = Math.Max(14.0, (height - 4.0) / intervals);

        var candidates = new List<StaffBand>();

        // Pair first and last peaks and interpolate intermediate lines so fractional pixel spacing
        // (e.g. 9.6px or 23.6px) never accumulates integer rounding drift across the staff.
        for (var i = 0; i < peaks.Count; i++)
        {
            for (var j = i + intervals; j < peaks.Count; j++)
            {
                var d = (double)(peaks[j] - peaks[i]) / intervals;
                if (d < minSpacing)
                    continue;

                if (d > maxSpacing)
                    break;

                var maxJitter = Math.Max(_minSpacingJitterPx, d * 0.09);
                var matchedRows = new int[lineCount];
                matchedRows[0] = peaks[i];
                matchedRows[intervals] = peaks[j];

                var allMatched = true;
                double totalJitter = 0;

                for (var k = 1; k < intervals; k++)
                {
                    var expectedY = peaks[i] + k * d;
                    var bestPeak = FindClosestPeak(peaks, expectedY, maxJitter);
                    if (bestPeak < 0 || bestPeak <= matchedRows[k - 1])
                    {
                        allMatched = false;
                        break;
                    }

                    totalJitter += Math.Abs(bestPeak - expectedY);
                    matchedRows[k] = bestPeak;
                }

                if (!allMatched || matchedRows[intervals - 1] >= matchedRows[intervals])
                    continue;

                if (!TryValidateStaffBand(gray, width, height, matchedRows, d, totalJitter, minSpanRatio, out var band))
                    continue;

                candidates.Add(band);
            }
        }

        return SuppressOverlappingBands(candidates);
    }

    private static List<int> FindProfilePeaks(double[] profile)
    {
        var peaks = new List<int>();
        if (profile.Length < 5)
            return peaks;

        var maxVal = 0.0;
        for (var y = 2; y < profile.Length - 2; y++)
        {
            if (profile[y] > maxVal)
                maxVal = profile[y];
        }

        if (maxVal < _minPeakRidgeEnergy)
            return peaks;

        var threshold = Math.Max(_minPeakRidgeEnergy, maxVal * 0.22);

        for (var y = 2; y < profile.Length - 2; y++)
        {
            var v = profile[y];
            if (v < threshold)
                continue;

            if (v >= profile[y - 1] && v >= profile[y + 1] && v >= profile[y - 2] && v >= profile[y + 2])
            {
                // Merge adjacent flat-top peaks (e.g. 2px thick line) into their center.
                if (peaks.Count > 0 && y - peaks[^1] <= 2)
                {
                    if (v > profile[peaks[^1]])
                        peaks[^1] = y;
                }
                else
                {
                    peaks.Add(y);
                }
            }
        }

        return peaks;
    }

    private static int FindClosestPeak(List<int> peaks, double expectedY, double maxDeviation)
    {
        var best = -1;
        var bestDist = maxDeviation + 0.001;

        for (var i = 0; i < peaks.Count; i++)
        {
            var dist = Math.Abs(peaks[i] - expectedY);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = peaks[i];
            }
        }

        return best;
    }

    private static bool TryValidateStaffBand(
        ReadOnlySpan<byte> gray,
        int width,
        int height,
        int[] lineRows,
        double spacing,
        double totalJitter,
        double minSpanRatio,
        out StaffBand band)
    {
        band = default!;

        var topY = lineRows[0];
        var bottomY = lineRows[^1];
        if (topY < 2 || bottomY >= height - 2)
            return false;

        // 1. Find horizontal span [xLeft, xRight] where at least ~2/3 of the staff rows carry ridge energy.
        var minActiveRows = Math.Max(3, (int)Math.Ceiling(lineRows.Length * 0.66));
        var activeCols = new bool[width];

        for (var x = 1; x < width - 1; x++)
        {
            var hits = 0;
            for (var r = 0; r < lineRows.Length; r++)
            {
                var y = lineRows[r];
                var center = gray[y * width + x];
                var r1 = Math.Abs(center - ((gray[(y - 1) * width + x] + gray[(y + 1) * width + x]) * 0.5));
                var r2 = Math.Abs(center - ((gray[(y - 2) * width + x] + gray[(y + 2) * width + x]) * 0.5));
                if (Math.Max(r1, r2) >= _minActiveColumnRidge)
                    hits++;
            }

            if (hits >= minActiveRows)
                activeCols[x] = true;
        }

        var maxGap = Math.Max(12, (int)Math.Round(spacing * 3.0));
        var (xLeft, xRight) = FindLongestHorizontalRun(activeCols, maxGap);
        var spanWidth = xRight - xLeft + 1;
        var spanRatio = (double)spanWidth / width;

        if (spanRatio < minSpanRatio)
            return false;

        // 2. Peak-to-valley ratio: staff rows must be much stronger than mid-gap rows.
        var rowEnergySum = 0.0;
        var gapEnergySum = 0.0;

        for (var r = 0; r < lineRows.Length; r++)
            rowEnergySum += ComputeRowSpanRidge(gray, width, lineRows[r], xLeft, xRight);

        for (var r = 0; r < lineRows.Length - 1; r++)
        {
            var midY = (lineRows[r] + lineRows[r + 1]) / 2;
            gapEnergySum += ComputeRowSpanRidge(gray, width, midY, xLeft, xRight);
        }

        var avgRowEnergy = rowEnergySum / lineRows.Length;
        var avgGapEnergy = gapEnergySum / (lineRows.Length - 1);
        var peakToValley = avgRowEnergy / Math.Max(1.0, avgGapEnergy);

        if (avgRowEnergy < _minAverageRowEnergy || peakToValley < 2.1)
            return false;

        // 3. Per-line zero-slope check (rejects tilted/tapered guitar strings on a fretboard):
        //    every individual staff row must be strong on BOTH the left third and right third of the span.
        var third = Math.Max(1, spanWidth / 3);
        var leftEnd = xLeft + third;
        var rightStart = xRight - third;
        var minLineBalance = 1.0;

        for (var r = 0; r < lineRows.Length; r++)
        {
            var leftE = ComputeRowSpanRidge(gray, width, lineRows[r], xLeft, leftEnd);
            var rightE = ComputeRowSpanRidge(gray, width, lineRows[r], rightStart, xRight);
            var lineBalance = Math.Min(leftE, rightE) / Math.Max(1.0, Math.Max(leftE, rightE));
            if (lineBalance < minLineBalance)
                minLineBalance = lineBalance;
        }

        if (minLineBalance < 0.55)
            return false;

        // 4. Flat-background dominance + local smoothness (rejects textured wooden guitar fretboards):
        var flatRatio = ComputeFlatBackgroundRatio(gray, width, lineRows, xLeft, xRight);
        if (flatRatio < _minFlatBackgroundRatio)
            return false;

        var smoothnessRatio = ComputeInterLineSmoothnessRatio(gray, width, lineRows, xLeft, xRight);
        if (smoothnessRatio < 0.72)
            return false;

        // 5. Vertical fret clutter rejection: guitar necks have dense full-height vertical edges
        //    (metal frets + finger edges) across the inter-line gaps; tabs only have sparse barlines.
        var verticalClutter = ComputeFullHeightVerticalEdgeRatio(gray, width, lineRows, xLeft, xRight);
        if (verticalClutter > 0.14)
            return false;

        var spacingScore = Math.Clamp(1.0 - (totalJitter / (lineRows.Length * 2.0)), 0.0, 1.0);
        var contrastScore = Math.Clamp((peakToValley - 1.5) / 6.0, 0.0, 1.0);
        var confidence = Math.Clamp(
            0.30 * spanRatio +
            0.25 * flatRatio +
            0.25 * contrastScore +
            0.20 * spacingScore,
            0.0,
            1.0);

        var rect = new ImageRect(xLeft, topY, spanWidth, bottomY - topY + 1);
        band = new StaffBand(rect, lineRows, spacing, confidence, lineRows.Length);
        return true;
    }

    private static (int Left, int Right) FindLongestHorizontalRun(bool[] activeCols, int maxGap)
    {
        var bestLeft = 0;
        var bestRight = -1;
        var curLeft = -1;
        var lastActive = -1;

        for (var x = 0; x < activeCols.Length; x++)
        {
            if (activeCols[x])
            {
                if (curLeft < 0)
                    curLeft = x;

                lastActive = x;
                if (lastActive - curLeft > bestRight - bestLeft)
                {
                    bestLeft = curLeft;
                    bestRight = lastActive;
                }
            }
            else if (curLeft >= 0 && x - lastActive > maxGap)
            {
                curLeft = -1;
            }
        }

        return (bestLeft, bestRight);
    }

    private static double ComputeRowSpanRidge(ReadOnlySpan<byte> gray, int width, int y, int xLeft, int xRight)
    {
        var row = y * width;
        var up1 = (y - 1) * width;
        var dn1 = (y + 1) * width;
        var up2 = (y - 2) * width;
        var dn2 = (y + 2) * width;

        double sum = 0;
        var count = 0;

        for (var x = xLeft; x <= xRight; x++)
        {
            var c = gray[row + x];
            var r1 = Math.Abs(c - ((gray[up1 + x] + gray[dn1 + x]) * 0.5));
            var r2 = Math.Abs(c - ((gray[up2 + x] + gray[dn2 + x]) * 0.5));
            sum += Math.Max(r1, r2);
            count++;
        }

        return count > 0 ? sum / count : 0;
    }

    private static double ComputeFlatBackgroundRatio(
        ReadOnlySpan<byte> gray,
        int width,
        int[] lineRows,
        int xLeft,
        int xRight)
    {
        Span<int> histogram = stackalloc int[32];
        var total = 0;

        for (var r = 0; r < lineRows.Length - 1; r++)
        {
            var yStart = lineRows[r] + 2;
            var yEnd = lineRows[r + 1] - 2;
            if (yStart > yEnd)
                yStart = yEnd = (lineRows[r] + lineRows[r + 1]) / 2;

            for (var y = yStart; y <= yEnd; y++)
            {
                var row = y * width;
                for (var x = xLeft; x <= xRight; x += 2)
                {
                    histogram[gray[row + x] >> 3]++;
                    total++;
                }
            }
        }

        if (total == 0)
            return 0;

        var bestWindow = 0;
        for (var b = 0; b < 30; b++)
        {
            var window = histogram[b] + histogram[b + 1] + histogram[b + 2];
            if (window > bestWindow)
                bestWindow = window;
        }

        return (double)bestWindow / total;
    }

    private static double ComputeInterLineSmoothnessRatio(
        ReadOnlySpan<byte> gray,
        int width,
        int[] lineRows,
        int xLeft,
        int xRight)
    {
        var smooth = 0;
        var total = 0;

        for (var r = 0; r < lineRows.Length - 1; r++)
        {
            var midY = (lineRows[r] + lineRows[r + 1]) / 2;
            var row = midY * width;
            for (var x = xLeft + 1; x < xRight; x++)
            {
                if (Math.Abs(gray[row + x] - gray[row + x - 1]) <= 6)
                    smooth++;

                total++;
            }
        }

        return total > 0 ? (double)smooth / total : 0;
    }

    private static double ComputeFullHeightVerticalEdgeRatio(
        ReadOnlySpan<byte> gray,
        int width,
        int[] lineRows,
        int xLeft,
        int xRight)
    {
        var gapCount = lineRows.Length - 1;
        if (gapCount <= 0)
            return 0;

        var fullHeightCols = 0;
        var totalCols = Math.Max(1, xRight - xLeft - 1);

        for (var x = xLeft + 1; x < xRight; x++)
        {
            var activeGaps = 0;
            for (var r = 0; r < gapCount; r++)
            {
                var midY = (lineRows[r] + lineRows[r + 1]) / 2;
                var row = midY * width;
                if (Math.Abs(gray[row + x + 1] - gray[row + x - 1]) >= 22)
                    activeGaps++;
            }

            if (activeGaps >= gapCount - 1)
                fullHeightCols++;
        }

        return (double)fullHeightCols / totalCols;
    }

    private static List<StaffBand> SuppressOverlappingBands(List<StaffBand> candidates)
    {
        var kept = new List<StaffBand>();

        foreach (var candidate in candidates.OrderByDescending(c => c.Confidence))
        {
            var overlapsExisting = kept.Any(existing =>
                VerticalOverlapRatio(existing.Bounds, candidate.Bounds) > 0.35);

            if (!overlapsExisting)
                kept.Add(candidate);
        }

        return kept;
    }

    private static double VerticalOverlapRatio(ImageRect a, ImageRect b)
    {
        var top = Math.Max(a.Y, b.Y);
        var bottom = Math.Min(a.Bottom, b.Bottom);
        var overlap = Math.Max(0, bottom - top);
        var minHeight = Math.Max(1, Math.Min(a.Height, b.Height));
        return (double)overlap / minHeight;
    }

    private static List<BandCluster> ClusterTabBandsAcrossTime(
        List<(int FrameIndex, double Timestamp, List<StaffBand> TabBands, List<StaffBand> NotationBands)> detections)
    {
        var clusters = new List<BandCluster>();

        foreach (var (frameIdx, timestamp, tabBands, _) in detections)
        {
            foreach (var band in tabBands)
            {
                var matched = clusters.FirstOrDefault(c =>
                    VerticalOverlapRatio(c.AnchorRect, band.Bounds) > 0.60);

                if (matched == null)
                {
                    matched = new BandCluster(band.Bounds);
                    clusters.Add(matched);
                }

                matched.Occurrences.Add((frameIdx, timestamp, band));
            }
        }

        return clusters;
    }

    private static ImageRect PadTabRect(ImageRect raw, double spacing, int frameWidth, int frameHeight)
    {
        var padY = (int)Math.Round(spacing * 1.15);
        var padX = (int)Math.Round(spacing * 1.0);
        return new ImageRect(
            raw.X - padX,
            raw.Y - padY,
            raw.Width + 2 * padX,
            raw.Height + 2 * padY).Clamp(frameWidth, frameHeight);
    }

    private static ImageRect? BuildPairedFullSystemRect(
        BandCluster tabCluster,
        ImageRect paddedTabRect,
        List<(int FrameIndex, double Timestamp, List<StaffBand> TabBands, List<StaffBand> NotationBands)> detections,
        int frameWidth,
        int frameHeight)
    {
        var pairedNotationRects = new List<ImageRect>();
        var maxVerticalGap = Math.Max(paddedTabRect.Height * 2.2, tabCluster.MedianSpacing * 14.0);

        foreach (var occurrence in tabCluster.Occurrences)
        {
            var frameDetection = detections.FirstOrDefault(d => d.FrameIndex == occurrence.FrameIndex);
            if (frameDetection.NotationBands == null)
                continue;

            foreach (var notation in frameDetection.NotationBands)
            {
                var verticalGap = occurrence.Band.Bounds.Y - notation.Bounds.Bottom;
                if (verticalGap < 0 || verticalGap > maxVerticalGap)
                    continue;

                var horizOverlap = Math.Max(0, Math.Min(occurrence.Band.Bounds.Right, notation.Bounds.Right) - Math.Max(occurrence.Band.Bounds.X, notation.Bounds.X));
                var minWidth = Math.Max(1, Math.Min(occurrence.Band.Bounds.Width, notation.Bounds.Width));
                if ((double)horizOverlap / minWidth < 0.65)
                    continue;

                var padTop = (int)Math.Round(notation.LineSpacing * 2.8);
                var paddedNotation = new ImageRect(
                    notation.Bounds.X,
                    notation.Bounds.Y - padTop,
                    notation.Bounds.Width,
                    notation.Bounds.Height + padTop).Clamp(frameWidth, frameHeight);

                pairedNotationRects.Add(paddedNotation);
                break;
            }
        }

        if (pairedNotationRects.Count == 0)
            return null;

        var medianNotation = MedianRect(pairedNotationRects);
        return ImageRect.Union(medianNotation, paddedTabRect).Clamp(frameWidth, frameHeight);
    }

    private static ImageRect MedianRect(List<ImageRect> rects)
    {
        var xs = rects.Select(r => r.X).OrderBy(v => v).ToList();
        var ys = rects.Select(r => r.Y).OrderBy(v => v).ToList();
        var rights = rects.Select(r => r.Right).OrderBy(v => v).ToList();
        var bottoms = rects.Select(r => r.Bottom).OrderBy(v => v).ToList();
        var mid = rects.Count / 2;
        return new ImageRect(xs[mid], ys[mid], rights[mid] - xs[mid], bottoms[mid] - ys[mid]);
    }

    private sealed class BandCluster(ImageRect anchorRect)
    {
        public ImageRect AnchorRect { get; } = anchorRect;
        public List<(int FrameIndex, double Timestamp, StaffBand Band)> Occurrences { get; } = [];

        public double AverageConfidence =>
            Occurrences.Count > 0 ? Occurrences.Average(o => o.Band.Confidence) : 0;

        public double TotalScore => Occurrences.Sum(o => o.Band.Confidence);

        public ImageRect MedianTabRect => MedianRect(Occurrences.Select(o => o.Band.Bounds).ToList());

        public double MedianSpacing
        {
            get
            {
                var spacings = Occurrences.Select(o => o.Band.LineSpacing).OrderBy(v => v).ToList();
                return spacings[spacings.Count / 2];
            }
        }
    }
}
