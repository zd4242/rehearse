using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Services.TablatureExtraction;

/// <summary>
/// Compares cleaned tablature lines after subtracting the shared horizontal staff template,
/// then classifies repeats using sequence-aware rules (consecutive repeats, repeated playthrough
/// blocks such as a Slow Version, and isolated musical repeats).
/// </summary>
public sealed class TablatureDeduplicator
{
    private const int _compareMaxWidth = 480;
    private const int _staffConsistencyTolerance = 24;
    private const int _contentDiffThreshold = 26;
    private const double _globalMatchThreshold = 0.84;
    private const double _quarterMatchThreshold = 0.74;
    private const double _quarterNccThreshold = 0.72;
    private const double _occludedSpanRatioThreshold = 0.85;
    private const double _occludedSubSpanIoUThreshold = 0.88;
    private const double _occludedSubSpanNccThreshold = 0.85;
    private const int _maxShiftX = 4;
    private const int _maxShiftY = 2;

    public IReadOnlyList<DeduplicatedTabLine> Deduplicate(IReadOnlyList<CleanedTabLine> lines)
    {
        if (lines.Count == 0)
            return [];

        if (lines.Count == 1)
        {
            return
            [
                new DeduplicatedTabLine(
                    Line: lines[0],
                    MatchGroupId: 0,
                    MatchesLineIndex: null,
                    MatchConfidence: 1.0,
                    Classification: DuplicateClassification.Unique,
                    DefaultIncluded: true)
            ];
        }

        var normalized = BuildNormalizedContentMasks(lines);
        var (groupIds, firstOccurrenceIndex, matchConfidences) = GroupSimilarLines(normalized);
        var classifications = ClassifySequenceRepeats(groupIds, lines.Count);
        MarkOccludedAdjacentDuplicates(lines, normalized, groupIds, firstOccurrenceIndex, matchConfidences, classifications);

        var results = new List<DeduplicatedTabLine>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var classification = classifications[i];
            var defaultIncluded = classification is DuplicateClassification.Unique or DuplicateClassification.MusicalRepeat;
            var matchesIndex = firstOccurrenceIndex[i] == i ? (int?)null : firstOccurrenceIndex[i];

            results.Add(new DeduplicatedTabLine(
                Line: lines[i],
                MatchGroupId: groupIds[i],
                MatchesLineIndex: matchesIndex,
                MatchConfidence: matchConfidences[i],
                Classification: classification,
                DefaultIncluded: defaultIncluded));
        }

        return results;
    }

    private static List<LineContentSignature> BuildNormalizedContentMasks(IReadOnlyList<CleanedTabLine> lines)
    {
        // Downsample all lines to a common comparison grid.
        var grayBuffers = new List<(byte[] Gray, int Width, int Height, byte BgLuma)>(lines.Count);
        var targetW = 0;
        var targetH = 0;

        for (var i = 0; i < lines.Count; i++)
        {
            var gray = ImageProcessingPrimitives.ToGrayscale(lines[i].CleanedImage);
            var small = ImageProcessingPrimitives.DownsampleGray(
                gray,
                lines[i].CleanedImage.Width,
                lines[i].CleanedImage.Height,
                _compareMaxWidth,
                out var sw,
                out var sh);

            if (i == 0)
            {
                targetW = sw;
                targetH = sh;
            }
            else if (sw != targetW || sh != targetH)
            {
                small = ResizeGrayNearest(small, sw, sh, targetW, targetH);
            }

            var bgLuma = (byte)Math.Clamp(Math.Round(lines[i].BackgroundColor.Luma), 0, 255);
            grayBuffers.Add((small, targetW, targetH, bgLuma));
        }

        var pixelCount = targetW * targetH;
        var staffTemplate = BuildMasterStaffTemplate(grayBuffers, pixelCount);

        // Also mask out explicit detected staff rows so 2-line edge cases don't over-weight staff lines.
        var signatures = new List<LineContentSignature>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var gray = grayBuffers[i].Gray;
            var bgLuma = grayBuffers[i].BgLuma;
            var contentMask = new byte[pixelCount];

            for (var p = 0; p < pixelCount; p++)
            {
                var templateVal = staffTemplate[p] >= 0 ? staffTemplate[p] : bgLuma;
                if (Math.Abs(gray[p] - templateVal) >= _contentDiffThreshold)
                    contentMask[p] = 1;
            }

            // Mask the 6 horizontal staff line rows unless a fret digit interrupts them (detected via horizontal gradient).
            if (lines[i].StaffRows.Count > 0 && lines[i].CleanedImage.Height > 0)
            {
                var scaleY = (double)targetH / lines[i].CleanedImage.Height;
                foreach (var srcRow in lines[i].StaffRows)
                {
                    var y = Math.Clamp((int)Math.Round(srcRow * scaleY), 0, targetH - 1);
                    var rowOffset = y * targetW;
                    for (var x = 1; x < targetW - 1; x++)
                    {
                        var horizGrad = Math.Abs(gray[rowOffset + x + 1] - gray[rowOffset + x - 1]);
                        if (horizGrad < 18)
                            contentMask[rowOffset + x] = 0;
                    }
                }
            }

            var dilated = ImageProcessingPrimitives.DilateBinaryMask(contentMask, targetW, targetH, radius: 1);
            signatures.Add(new LineContentSignature(targetW, targetH, gray, bgLuma, contentMask, dilated));
        }

        return signatures;
    }

    /// <summary>
    /// Computes the shared static staff template: for each pixel, if >= 75% of lines share nearly
    /// the same luminance (i.e. static horizontal staff lines, TAB clef, or borders), returns that
    /// median luminance; otherwise returns -1 so varying fret digits are preserved relative to background.
    /// </summary>
    private static int[] BuildMasterStaffTemplate(
        List<(byte[] Gray, int Width, int Height, byte BgLuma)> buffers,
        int pixelCount)
    {
        var template = new int[pixelCount];
        var n = buffers.Count;
        Span<byte> col = stackalloc byte[n];

        var lowIdx = (int)Math.Floor(n * 0.15);
        var highIdx = Math.Min(n - 1, (int)Math.Ceiling(n * 0.85) - 1);

        for (var p = 0; p < pixelCount; p++)
        {
            for (var i = 0; i < n; i++)
                col[i] = buffers[i].Gray[p];

            col.Sort();

            if (col[highIdx] - col[lowIdx] <= _staffConsistencyTolerance)
                template[p] = col[n / 2];
            else
                template[p] = -1;
        }

        return template;
    }

    private static (int[] GroupIds, int[] FirstOccurrenceIndex, double[] MatchConfidences) GroupSimilarLines(
        List<LineContentSignature> signatures)
    {
        var n = signatures.Count;
        var groupIds = new int[n];
        var firstOccurrence = new int[n];
        var confidences = new double[n];
        var canonicalIndices = new List<int>();

        for (var i = 0; i < n; i++)
        {
            var bestGroup = -1;
            var bestCanonical = -1;
            var bestScore = 0.0;

            for (var g = 0; g < canonicalIndices.Count; g++)
            {
                var repIdx = canonicalIndices[g];
                var (isMatch, score) = EvaluateLineSimilarity(signatures[repIdx], signatures[i]);
                if (isMatch && score > bestScore)
                {
                    bestScore = score;
                    bestGroup = g;
                    bestCanonical = repIdx;
                }
            }

            if (bestGroup >= 0)
            {
                groupIds[i] = bestGroup;
                firstOccurrence[i] = bestCanonical;
                confidences[i] = bestScore;
            }
            else
            {
                var newGroup = canonicalIndices.Count;
                canonicalIndices.Add(i);
                groupIds[i] = newGroup;
                firstOccurrence[i] = i;
                confidences[i] = 1.0;
            }
        }

        return (groupIds, firstOccurrence, confidences);
    }

    private static (bool IsMatch, double Score) EvaluateLineSimilarity(LineContentSignature a, LineContentSignature b)
    {
        // Always evaluate zero-shift (0, 0) first: dilated IoU can tie at 1.0 across (-1..+1),
        // so starting at (0, 0) prevents a spurious 1px offset from degrading undilated NCC.
        var bestGlobal = ImageProcessingPrimitives.ComputeDilatedMaskIoU(
            a.Mask, a.DilatedMask, b.Mask, b.DilatedMask, a.Width, a.Height, 0, 0);
        var bestDx = 0;
        var bestDy = 0;

        if (bestGlobal < 0.999)
        {
            for (var dy = -_maxShiftY; dy <= _maxShiftY; dy++)
            {
                for (var dx = -_maxShiftX; dx <= _maxShiftX; dx++)
                {
                    if (dx == 0 && dy == 0)
                        continue;

                    var iou = ImageProcessingPrimitives.ComputeDilatedMaskIoU(
                        a.Mask, a.DilatedMask, b.Mask, b.DilatedMask, a.Width, a.Height, dx, dy);

                    if (iou > bestGlobal + 0.005)
                    {
                        bestGlobal = iou;
                        bestDx = dx;
                        bestDy = dy;
                    }
                }
            }
        }

        if (bestGlobal < _globalMatchThreshold)
            return (false, bestGlobal);

        // Verify local consistency across 4 horizontal quarters (both dilated IoU and grayscale NCC
        // on content pixels) so different fret digits at the exact same beat are not merged.
        var (minQuarterIoU, minQuarterNcc) = ComputeMinimumQuarterMetrics(a, b, bestDx, bestDy);
        var isMatch = minQuarterIoU >= _quarterMatchThreshold && minQuarterNcc >= _quarterNccThreshold;
        var combinedScore = 0.50 * bestGlobal + 0.25 * minQuarterIoU + 0.25 * Math.Max(0.0, minQuarterNcc);
        return (isMatch, combinedScore);
    }

    private static (double MinIoU, double MinNcc) ComputeMinimumQuarterMetrics(
        LineContentSignature a,
        LineContentSignature b,
        int shiftX,
        int shiftY)
    {
        var quarters = 4;
        var quarterW = Math.Max(1, a.Width / quarters);
        var minIoU = 1.0;
        var minNcc = 1.0;

        var yStart = Math.Max(0, -shiftY);
        var yEnd = Math.Min(a.Height, a.Height - shiftY);

        for (var q = 0; q < quarters; q++)
        {
            var qx0 = Math.Max(q * quarterW, -shiftX);
            var qx1 = Math.Min(q == quarters - 1 ? a.Width : (q + 1) * quarterW, a.Width - shiftX);

            var countA = 0;
            var countB = 0;
            var hitA = 0;
            var hitB = 0;

            double dot = 0;
            double normA = 0;
            double normB = 0;

            for (var y = yStart; y < yEnd; y++)
            {
                var rowA = y * a.Width;
                var rowB = (y + shiftY) * a.Width;

                for (var x = qx0; x < qx1; x++)
                {
                    var idxA = rowA + x;
                    var idxB = rowB + x + shiftX;

                    var activeA = a.Mask[idxA] != 0;
                    var activeB = b.Mask[idxB] != 0;

                    if (activeA)
                    {
                        countA++;
                        if (b.DilatedMask[idxB] != 0)
                            hitA++;
                    }

                    if (activeB)
                    {
                        countB++;
                        if (a.DilatedMask[idxA] != 0)
                            hitB++;
                    }

                    if (activeA || activeB)
                    {
                        var valA = Math.Abs(a.Gray[idxA] - a.BgLuma);
                        var valB = Math.Abs(b.Gray[idxB] - b.BgLuma);
                        dot += valA * valB;
                        normA += valA * valA;
                        normB += valB * valB;
                    }
                }
            }

            var total = countA + countB;
            if (total < 12)
                continue;

            var qIoU = (double)(hitA + hitB) / total;
            if (qIoU < minIoU)
                minIoU = qIoU;

            var denom = Math.Sqrt(normA * normB);
            var qNcc = denom > 1e-6 ? dot / denom : 1.0;
            if (qNcc < minNcc)
                minNcc = qNcc;
        }

        return (minIoU, minNcc);
    }

    /// <summary>
    /// Sequence-aware duplicate classification:
    /// 1. Consecutive identical lines -> DuplicateConsecutive (unchecked).
    /// 2. Repeated contiguous multi-line playthrough blocks (e.g., Slow Version) -> DuplicateRepeatedBlock (unchecked).
    /// 3. Isolated later repeats (e.g., Chorus 2) -> MusicalRepeat (kept checked with badge).
    /// </summary>
    public static DuplicateClassification[] ClassifySequenceRepeats(int[] groupIds, int count)
    {
        var classifications = new DuplicateClassification[count];
        var seenGroups = new HashSet<int>();

        for (var i = 0; i < count; i++)
        {
            if (i > 0 && groupIds[i] == groupIds[i - 1])
            {
                classifications[i] = DuplicateClassification.DuplicateConsecutive;
            }
            else if (seenGroups.Contains(groupIds[i]))
            {
                classifications[i] = DuplicateClassification.MusicalRepeat;
            }
            else
            {
                classifications[i] = DuplicateClassification.Unique;
                seenGroups.Add(groupIds[i]);
            }
        }

        // Auto-exclude only true video walkthrough repeats:
        //  1) Immediate back-to-back section repeats (prev + len == i, e.g. fast then slow per section), or
        //  2) Full-playthrough repeats (restarting from the start of the song or covering >= 50% of unique lines).
        // Natural multi-line musical repeats (e.g. a 4-line chorus returning after other sections) stay MusicalRepeat.
        var minBlockLength = count < 8 ? 2 : 3;

        for (var i = minBlockLength; i <= count - minBlockLength; i++)
        {
            var bestLen = 0;
            var bestPrev = -1;

            for (var prev = 0; prev <= i - minBlockLength; prev++)
            {
                var len = 0;
                while (prev + len < i
                       && i + len < count
                       && groupIds[prev + len] == groupIds[i + len])
                {
                    len++;
                }

                if (len > bestLen)
                {
                    bestLen = len;
                    bestPrev = prev;
                }
            }

            if (bestLen < minBlockLength)
                continue;

            var isImmediatelyAdjacent = bestPrev + bestLen == i;
            var uniqueLinesBefore = groupIds.Take(i).Distinct().Count();
            var isFullPlaythroughRepeat =
                (bestPrev <= 1 && bestLen >= Math.Max(4, uniqueLinesBefore / 2))
                || (bestLen >= Math.Max(4, (int)Math.Ceiling(uniqueLinesBefore * 0.5)));

            if (isImmediatelyAdjacent || isFullPlaythroughRepeat)
            {
                for (var k = 0; k < bestLen; k++)
                {
                    if (classifications[i + k] != DuplicateClassification.DuplicateConsecutive)
                        classifications[i + k] = DuplicateClassification.DuplicateRepeatedBlock;
                }

                i += bestLen - 1;
            }
        }

        return classifications;
    }

    /// <summary>
    /// Detects adjacent pairs where one line has a truncated horizontal staff span (e.g., an intro
    /// finger-notation box, subscribe popup, or end-screen card covering part of the staff) whose
    /// unoccluded staff region matches its full-width neighbor. Marks the occluded copy as
    /// DuplicateOccluded while keeping the clean full-width line included.
    /// </summary>
    private static void MarkOccludedAdjacentDuplicates(
        IReadOnlyList<CleanedTabLine> lines,
        List<LineContentSignature> signatures,
        int[] groupIds,
        int[] firstOccurrenceIndex,
        double[] matchConfidences,
        DuplicateClassification[] classifications)
    {
        for (var i = 0; i < lines.Count - 1; i++)
        {
            if (groupIds[i] == groupIds[i + 1])
                continue;

            var boundsA = lines[i].StaffBounds;
            var boundsB = lines[i + 1].StaffBounds;
            if (boundsA is not { IsEmpty: false } a || boundsB is not { IsEmpty: false } b)
                continue;

            int shorterIdx;
            int longerIdx;
            ImageRect shorterBounds;

            if (a.Width < b.Width * _occludedSpanRatioThreshold)
            {
                shorterIdx = i;
                longerIdx = i + 1;
                shorterBounds = a;
            }
            else if (b.Width < a.Width * _occludedSpanRatioThreshold)
            {
                shorterIdx = i + 1;
                longerIdx = i;
                shorterBounds = b;
            }
            else
            {
                continue;
            }

            if (classifications[shorterIdx] is DuplicateClassification.DuplicateConsecutive
                or DuplicateClassification.DuplicateRepeatedBlock
                or DuplicateClassification.DuplicateOccluded)
            {
                continue;
            }

            var srcWidth = Math.Max(1, lines[shorterIdx].CleanedImage.Width);
            var sigShorter = signatures[shorterIdx];
            var sigLonger = signatures[longerIdx];
            var scaleX = (double)sigShorter.Width / srcWidth;

            // Inset slightly from the occlusion boundary so popup borders aren't included.
            var x0 = Math.Clamp((int)Math.Round(shorterBounds.X * scaleX) + 4, 0, sigShorter.Width - 1);
            var x1 = Math.Clamp((int)Math.Round(shorterBounds.Right * scaleX) - 4, x0 + 1, sigShorter.Width);
            if (x1 - x0 < sigShorter.Width * 0.30)
                continue;

            var (iou, ncc) = ComputeSubSpanSimilarity(sigShorter, sigLonger, x0, x1);
            if (iou >= _occludedSubSpanIoUThreshold && ncc >= _occludedSubSpanNccThreshold)
            {
                classifications[shorterIdx] = DuplicateClassification.DuplicateOccluded;
                groupIds[shorterIdx] = groupIds[longerIdx];
                firstOccurrenceIndex[shorterIdx] = longerIdx;
                matchConfidences[shorterIdx] = 0.5 * iou + 0.5 * ncc;
            }
        }
    }

    private static (double IoU, double Ncc) ComputeSubSpanSimilarity(
        LineContentSignature a,
        LineContentSignature b,
        int x0,
        int x1)
    {
        var countA = 0;
        var countB = 0;
        var hitA = 0;
        var hitB = 0;
        double dot = 0;
        double normA = 0;
        double normB = 0;

        for (var y = 0; y < a.Height; y++)
        {
            var row = y * a.Width;
            for (var x = x0; x < x1; x++)
            {
                var idx = row + x;
                var activeA = a.Mask[idx] != 0;
                var activeB = b.Mask[idx] != 0;

                if (activeA)
                {
                    countA++;
                    if (b.DilatedMask[idx] != 0)
                        hitA++;
                }

                if (activeB)
                {
                    countB++;
                    if (a.DilatedMask[idx] != 0)
                        hitB++;
                }

                if (activeA || activeB)
                {
                    var valA = Math.Abs(a.Gray[idx] - a.BgLuma);
                    var valB = Math.Abs(b.Gray[idx] - b.BgLuma);
                    dot += valA * valB;
                    normA += valA * valA;
                    normB += valB * valB;
                }
            }
        }

        var total = countA + countB;
        if (total < 16)
            return (0, 0);

        var iou = (double)(hitA + hitB) / total;
        var denom = Math.Sqrt(normA * normB);
        var ncc = denom > 1e-6 ? dot / denom : 0;
        return (iou, ncc);
    }

    private static byte[] ResizeGrayNearest(byte[] src, int srcW, int srcH, int dstW, int dstH)
    {
        var dst = new byte[dstW * dstH];
        for (var y = 0; y < dstH; y++)
        {
            var sy = Math.Min(srcH - 1, (int)((double)y * srcH / dstH));
            var srcRow = sy * srcW;
            var dstRow = y * dstW;
            for (var x = 0; x < dstW; x++)
            {
                var sx = Math.Min(srcW - 1, (int)((double)x * srcW / dstW));
                dst[dstRow + x] = src[srcRow + sx];
            }
        }

        return dst;
    }

    private sealed record LineContentSignature(int Width, int Height, byte[] Gray, byte BgLuma, byte[] Mask, byte[] DilatedMask);
}
