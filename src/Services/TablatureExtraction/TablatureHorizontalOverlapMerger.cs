using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Services.TablatureExtraction;

/// <summary>
/// Detects sliding-window tablature videos where the end of one line reappears at the start of
/// the next line (e.g. horizontal scroll-by-page layouts), stitches overlapping runs into a
/// seamless ribbon, and re-wraps them cleanly at vertical measure barlines so no measure is
/// repeated or cut in half. Non-overlapping page-flip lines pass through untouched.
/// </summary>
public sealed class TablatureHorizontalOverlapMerger
{
    private const int _compareMaxWidth = 480;
    private const double _minOverlapWidthRatio = 0.10;
    private const double _maxOverlapWidthRatio = 0.65;
    private const double _minOverlapNcc = 0.80;
    private const double _minOverlapIoU = 0.78;
    private const int _contentThreshold = 26;
    private const double _barlineMinRowCoverage = 0.78;
    private const int _minBarlineSpacingPx = 36;

    public readonly record struct OverlapMatch(int OverlapPixels, int LeftContentEndX, int RightContentStartX)
    {
        public bool Found => OverlapPixels > 0;
    }

    public IReadOnlyList<CleanedTabLine> MergeOverlappingLines(IReadOnlyList<CleanedTabLine> lines)
    {
        if (lines.Count < 2)
            return lines;

        var overlaps = new OverlapMatch[lines.Count - 1];
        var anyOverlap = false;

        for (var i = 0; i < lines.Count - 1; i++)
        {
            if (lines[i].CleanedImage.Width != lines[i + 1].CleanedImage.Width
                || lines[i].CleanedImage.Height != lines[i + 1].CleanedImage.Height)
            {
                continue;
            }

            var match = FindHorizontalOverlap(lines[i], lines[i + 1]);
            overlaps[i] = match;
            if (match.Found)
                anyOverlap = true;
        }

        if (!anyOverlap)
            return lines;

        var result = new List<CleanedTabLine>();
        var idx = 0;

        while (idx < lines.Count)
        {
            var runEnd = idx;
            while (runEnd < lines.Count - 1 && overlaps[runEnd].Found)
                runEnd++;

            if (runEnd == idx)
            {
                result.Add(lines[idx]);
                idx++;
                continue;
            }

            var runLines = new List<CleanedTabLine>(runEnd - idx + 1);
            var runOverlaps = new List<OverlapMatch>(runEnd - idx);
            for (var k = idx; k <= runEnd; k++)
            {
                runLines.Add(lines[k]);
                if (k < runEnd)
                    runOverlaps.Add(overlaps[k]);
            }

            result.AddRange(StitchAndRewrapRun(runLines, runOverlaps));
            idx = runEnd + 1;
        }

        return result
            .Select((line, newIdx) => line with { Index = newIdx })
            .ToList();
    }

    public static int FindHorizontalOverlapPixels(CleanedTabLine leftLine, CleanedTabLine rightLine) =>
        FindHorizontalOverlap(leftLine, rightLine).OverlapPixels;

    public static OverlapMatch FindHorizontalOverlap(CleanedTabLine leftLine, CleanedTabLine rightLine)
    {
        var w = leftLine.CleanedImage.Width;
        var h = leftLine.CleanedImage.Height;
        if (w < 60 || h < 16 || rightLine.CleanedImage.Width != w || rightLine.CleanedImage.Height != h)
            return default;

        var (leftStartFull, leftEndFull) = FindHorizontalContentBounds(leftLine.CleanedImage, leftLine.BackgroundColor);
        var (rightStartFull, rightEndFull) = FindHorizontalContentBounds(rightLine.CleanedImage, rightLine.BackgroundColor);
        if (leftEndFull - leftStartFull < 40 || rightEndFull - rightStartFull < 40)
            return default;

        var sigA = BuildStaffMaskedSignature(leftLine);
        var sigB = BuildStaffMaskedSignature(rightLine);

        var compW = sigA.Width;
        var scaleToComp = (double)compW / w;
        var compLeftEnd = Math.Clamp((int)Math.Round(leftEndFull * scaleToComp), 1, compW);
        var compRightStart = Math.Clamp((int)Math.Round(rightStartFull * scaleToComp), 0, compW - 1);

        var maxPossibleOv = Math.Min(compLeftEnd, compW - compRightStart);
        var minOv = Math.Max(12, (int)Math.Round(compW * _minOverlapWidthRatio));
        var maxOv = Math.Min(maxPossibleOv, (int)Math.Round(compW * _maxOverlapWidthRatio));
        if (minOv >= maxOv)
            return default;

        var bestOv = -1;
        var bestScore = 0.0;

        // Coarse scan (step 2px) anchored to actual ink bounds (ignoring blank outer margins).
        for (var ov = minOv; ov <= maxOv; ov += 2)
        {
            var (ncc, iou) = EvaluateOverlap(sigA, sigB, compLeftEnd, compRightStart, ov);
            if (ncc >= _minOverlapNcc && iou >= _minOverlapIoU)
            {
                var score = 0.5 * ncc + 0.5 * iou;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestOv = ov;
                }
            }
        }

        if (bestOv < 0)
            return default;

        // Fine 1px refinement around the coarse winner.
        var refineStart = Math.Max(minOv, bestOv - 3);
        var refineEnd = Math.Min(maxOv, bestOv + 3);
        for (var ov = refineStart; ov <= refineEnd; ov++)
        {
            var (ncc, iou) = EvaluateOverlap(sigA, sigB, compLeftEnd, compRightStart, ov);
            if (ncc >= _minOverlapNcc && iou >= _minOverlapIoU)
            {
                var score = 0.5 * ncc + 0.5 * iou;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestOv = ov;
                }
            }
        }

        // Convert to full-resolution pixels and refine to exact 1px alignment.
        var scaleToFull = (double)w / compW;
        var approxFullOv = Math.Clamp((int)Math.Round(bestOv * scaleToFull), 1, Math.Min(leftEndFull, w - rightStartFull));
        var exactOv = RefineOverlapFullResolution(leftLine, rightLine, leftEndFull, rightStartFull, approxFullOv);
        return new OverlapMatch(exactOv, leftEndFull, rightStartFull);
    }

    private static (int StartX, int EndX) FindHorizontalContentBounds(BgrImage image, RgbColor bg)
    {
        var w = image.Width;
        var h = image.Height;
        var px = image.Pixels;
        var stride = image.Stride;
        var minX = w;
        var maxX = -1;

        for (var y = 0; y < h; y += 2)
        {
            var row = y * stride;
            for (var x = 0; x < w; x++)
            {
                var i = row + x * 3;
                var diff = Math.Max(
                    Math.Abs(px[i] - bg.B),
                    Math.Max(Math.Abs(px[i + 1] - bg.G), Math.Abs(px[i + 2] - bg.R)));

                if (diff >= 20)
                {
                    if (x < minX)
                        minX = x;

                    if (x > maxX)
                        maxX = x;
                }
            }
        }

        if (maxX < minX)
            return (0, w);

        return (minX, maxX + 1);
    }

    private static int RefineOverlapFullResolution(
        CleanedTabLine leftLine,
        CleanedTabLine rightLine,
        int leftEndX,
        int rightStartX,
        int approxOv)
    {
        var w = leftLine.CleanedImage.Width;
        var h = leftLine.CleanedImage.Height;
        var pxA = leftLine.CleanedImage.Pixels;
        var pxB = rightLine.CleanedImage.Pixels;
        var stride = leftLine.CleanedImage.Stride;

        var maxAllowedOv = Math.Min(leftEndX, w - rightStartX);
        var searchMin = Math.Max(1, approxOv - 6);
        var searchMax = Math.Min(maxAllowedOv, approxOv + 6);
        var bestOv = Math.Clamp(approxOv, 1, maxAllowedOv);
        var bestMad = double.MaxValue;

        for (var ov = searchMin; ov <= searchMax; ov++)
        {
            // Sample interior of the overlap strip (avoiding outer clipped-edge artifacts).
            var uStart = Math.Min(12, ov / 4);
            var uEnd = Math.Max(uStart + 1, ov - uStart);
            var leftStartX = leftEndX - ov;

            long diffSum = 0;
            var samples = 0;

            for (var y = 0; y < h; y += 2)
            {
                var row = y * stride;
                for (var u = uStart; u < uEnd; u += 2)
                {
                    var idxA = row + (leftStartX + u) * 3;
                    var idxB = row + (rightStartX + u) * 3;
                    diffSum += Math.Abs(pxA[idxA] - pxB[idxB])
                               + Math.Abs(pxA[idxA + 1] - pxB[idxB + 1])
                               + Math.Abs(pxA[idxA + 2] - pxB[idxB + 2]);
                    samples++;
                }
            }

            if (samples == 0)
                continue;

            var mad = (double)diffSum / (samples * 3);
            if (mad < bestMad)
            {
                bestMad = mad;
                bestOv = ov;
            }
        }

        return bestOv;
    }

    private static List<CleanedTabLine> StitchAndRewrapRun(
        List<CleanedTabLine> runLines,
        List<OverlapMatch> runOverlaps)
    {
        var template = runLines[0];
        var targetLineWidth = template.CleanedImage.Width;
        var height = template.CleanedImage.Height;

        // Compute per-segment horizontal splice bounds [srcX0, srcX1) anchored to content bounds.
        var slices = new List<(CleanedTabLine Line, int SrcX0, int SrcX1)>(runLines.Count);
        var ribbonWidth = 0;

        for (var i = 0; i < runLines.Count; i++)
        {
            var line = runLines[i];
            var srcX0 = i == 0
                ? 0
                : runOverlaps[i - 1].RightContentStartX + (runOverlaps[i - 1].OverlapPixels / 2);

            var srcX1 = i == runLines.Count - 1
                ? targetLineWidth
                : runOverlaps[i].LeftContentEndX - runOverlaps[i].OverlapPixels + (runOverlaps[i].OverlapPixels / 2);

            srcX0 = Math.Clamp(srcX0, 0, targetLineWidth);
            srcX1 = Math.Clamp(srcX1, srcX0, targetLineWidth);
            slices.Add((line, srcX0, srcX1));
            ribbonWidth += srcX1 - srcX0;
        }

        if (ribbonWidth <= 0)
            return runLines;

        var ribbonPixels = new byte[ribbonWidth * height * 3];
        var ribbonStride = ribbonWidth * 3;
        var columnRanges = new List<(int StartX, int EndX, double StartSeconds, double EndSeconds)>(runLines.Count);

        var writeX = 0;
        foreach (var (line, srcX0, srcX1) in slices)
        {
            var copyWidth = srcX1 - srcX0;
            if (copyWidth <= 0)
                continue;

            CopyHorizontalSlice(line.CleanedImage, srcX0, copyWidth, ribbonPixels, ribbonStride, writeX);
            columnRanges.Add((writeX, writeX + copyWidth, line.StartSeconds, line.EndSeconds));
            writeX += copyWidth;
        }

        var effectiveRibbonW = Math.Max(1, writeX);
        var ribbonImage = new BgrImage(ribbonWidth, height, ribbonPixels);
        if (effectiveRibbonW < ribbonWidth)
            ribbonImage = ribbonImage.Crop(new ImageRect(0, 0, effectiveRibbonW, height));

        var barlines = DetectVerticalBarlines(ribbonImage, template.BackgroundColor, template.StaffRows);

        var wrapped = new List<CleanedTabLine>();
        var cursorX = 0;

        while (cursorX < ribbonImage.Width)
        {
            int sliceEndX;
            int nextCursorX;

            if (ribbonImage.Width - cursorX <= targetLineWidth)
            {
                sliceEndX = ribbonImage.Width;
                nextCursorX = ribbonImage.Width;
            }
            else
            {
                var minCutX = cursorX + (int)(targetLineWidth * 0.45);
                var maxCutX = cursorX + targetLineWidth - 2;
                var bestBar = barlines.LastOrDefault(b => b >= minCutX && b <= maxCutX);

                if (bestBar > 0)
                {
                    sliceEndX = Math.Min(ribbonImage.Width, bestBar + 2);
                    nextCursorX = Math.Max(cursorX + 1, bestBar - 1);
                }
                else
                {
                    sliceEndX = Math.Min(ribbonImage.Width, cursorX + targetLineWidth);
                    nextCursorX = sliceEndX;
                }
            }

            var sliceWidth = sliceEndX - cursorX;
            if (sliceWidth <= 12)
                break;

            var lineImg = ExtractAndPadToWidth(ribbonImage, cursorX, sliceWidth, targetLineWidth, template.BackgroundColor);
            var (startSec, endSec) = ResolveTimeRange(columnRanges, cursorX, sliceEndX, template.StartSeconds, template.EndSeconds);

            wrapped.Add(template with
            {
                StartSeconds = startSec,
                EndSeconds = endSec,
                ActiveStartSeconds = startSec,
                CleanedImage = lineImg,
                RawImage = lineImg,
                StaffBounds = new ImageRect(0, template.StaffBounds?.Y ?? 0, sliceWidth, template.StaffBounds?.Height ?? height)
            });

            if (nextCursorX <= cursorX)
                break;

            cursorX = nextCursorX;
        }

        return wrapped;
    }

    public static List<int> DetectVerticalBarlines(BgrImage ribbon, RgbColor bgColor, IReadOnlyList<int> staffRows)
    {
        var w = ribbon.Width;
        var h = ribbon.Height;
        var staffTop = staffRows.Count >= 2 ? staffRows[0] : (int)(h * 0.15);
        var staffBottom = staffRows.Count >= 2 ? staffRows[^1] : (int)(h * 0.85);

        if (staffBottom - staffTop < 10)
            return [];

        var staffRowSet = new HashSet<int>();
        foreach (var r in staffRows)
        {
            staffRowSet.Add(r - 1);
            staffRowSet.Add(r);
            staffRowSet.Add(r + 1);
        }

        var checkRows = new List<int>();
        for (var y = staffTop; y <= staffBottom; y++)
        {
            if (!staffRowSet.Contains(y))
                checkRows.Add(y);
        }

        if (checkRows.Count < 4)
            return [];

        var gray = ImageProcessingPrimitives.ToGrayscale(ribbon);
        var bgLuma = (int)Math.Round(bgColor.Luma);
        var rawCols = new List<int>();

        for (var x = 2; x < w - 2; x++)
        {
            var inkHits = 0;
            foreach (var y in checkRows)
            {
                if (Math.Abs(gray[y * w + x] - bgLuma) >= 28)
                    inkHits++;
            }

            if ((double)inkHits / checkRows.Count >= _barlineMinRowCoverage)
                rawCols.Add(x);
        }

        if (rawCols.Count == 0)
            return [];

        // Cluster adjacent barline columns (e.g. 2px barlines or double barlines) into centers.
        var merged = new List<int>();
        var clusterStart = rawCols[0];
        var clusterEnd = rawCols[0];

        for (var i = 1; i < rawCols.Count; i++)
        {
            if (rawCols[i] - clusterEnd <= 6)
            {
                clusterEnd = rawCols[i];
            }
            else
            {
                AddBarlineIfSpaced(merged, (clusterStart + clusterEnd) / 2);
                clusterStart = clusterEnd = rawCols[i];
            }
        }

        AddBarlineIfSpaced(merged, (clusterStart + clusterEnd) / 2);
        return merged;
    }

    private static void AddBarlineIfSpaced(List<int> barlines, int candidateX)
    {
        if (barlines.Count == 0 || candidateX - barlines[^1] >= _minBarlineSpacingPx)
            barlines.Add(candidateX);
    }

    private static BgrImage ExtractAndPadToWidth(BgrImage ribbon, int startX, int sliceWidth, int targetWidth, RgbColor bg)
    {
        var h = ribbon.Height;
        var dst = new byte[targetWidth * h * 3];
        var dstStride = targetWidth * 3;

        // Fill with background color.
        for (var i = 0; i < dst.Length; i += 3)
        {
            dst[i] = bg.B;
            dst[i + 1] = bg.G;
            dst[i + 2] = bg.R;
        }

        var copyW = Math.Min(sliceWidth, targetWidth);
        CopyHorizontalSlice(ribbon, startX, copyW, dst, dstStride, dstX: 0);
        return new BgrImage(targetWidth, h, dst);
    }

    private static void CopyHorizontalSlice(
        BgrImage src,
        int srcX,
        int copyWidth,
        byte[] dstPixels,
        int dstStride,
        int dstX)
    {
        var copyBytes = copyWidth * 3;
        var srcOffsetX = srcX * 3;
        var dstOffsetX = dstX * 3;

        for (var y = 0; y < src.Height; y++)
        {
            Buffer.BlockCopy(
                src.Pixels,
                y * src.Stride + srcOffsetX,
                dstPixels,
                y * dstStride + dstOffsetX,
                copyBytes);
        }
    }

    private static (double StartSeconds, double EndSeconds) ResolveTimeRange(
        List<(int StartX, int EndX, double StartSeconds, double EndSeconds)> ranges,
        int sliceStartX,
        int sliceEndX,
        double fallbackStart,
        double fallbackEnd)
    {
        var minStart = double.MaxValue;
        var maxEnd = double.MinValue;

        foreach (var r in ranges)
        {
            if (r.EndX <= sliceStartX || r.StartX >= sliceEndX)
                continue;

            if (r.StartSeconds < minStart)
                minStart = r.StartSeconds;

            if (r.EndSeconds > maxEnd)
                maxEnd = r.EndSeconds;
        }

        if (minStart == double.MaxValue)
            return (fallbackStart, fallbackEnd);

        return (minStart, maxEnd);
    }

    private static OverlapSignature BuildStaffMaskedSignature(CleanedTabLine line)
    {
        var gray = ImageProcessingPrimitives.ToGrayscale(line.CleanedImage);
        var small = ImageProcessingPrimitives.DownsampleGray(
            gray, line.CleanedImage.Width, line.CleanedImage.Height, _compareMaxWidth, out var sw, out var sh);

        var bgLuma = (byte)Math.Clamp(Math.Round(line.BackgroundColor.Luma), 0, 255);
        var contrast = new byte[sw * sh];
        var mask = new byte[sw * sh];

        for (var i = 0; i < small.Length; i++)
        {
            var diff = (byte)Math.Abs(small[i] - bgLuma);
            contrast[i] = diff;
            if (diff >= _contentThreshold)
                mask[i] = 1;
        }

        // Suppress continuous horizontal staff rows so only fret numbers & barlines drive overlap matching.
        if (line.StaffRows.Count > 0 && line.CleanedImage.Height > 0)
        {
            var scaleY = (double)sh / line.CleanedImage.Height;
            foreach (var srcRow in line.StaffRows)
            {
                var cy = (int)Math.Round(srcRow * scaleY);
                for (var dy = -1; dy <= 1; dy++)
                {
                    var y = cy + dy;
                    if (y < 0 || y >= sh)
                        continue;

                    var row = y * sw;
                    for (var x = 1; x < sw - 1; x++)
                    {
                        var horizGrad = Math.Abs(small[row + x + 1] - small[row + x - 1]);
                        if (horizGrad < 18)
                        {
                            contrast[row + x] = 0;
                            mask[row + x] = 0;
                        }
                    }
                }
            }
        }

        var dilated = ImageProcessingPrimitives.DilateBinaryMask(mask, sw, sh, radius: 1);
        return new OverlapSignature(sw, sh, contrast, mask, dilated);
    }

    private static (double Ncc, double IoU) EvaluateOverlap(
        OverlapSignature a,
        OverlapSignature b,
        int leftEndX,
        int rightStartX,
        int ov)
    {
        var w = a.Width;
        var h = a.Height;
        var leftStartX = leftEndX - ov;

        // Inset slightly at the outer borders so half-clipped edge digits never break a match.
        var edgeInset = Math.Min(4, ov / 6);
        var uStart = edgeInset;
        var uEnd = ov - edgeInset;
        if (uEnd <= uStart)
            return (0, 0);

        double dot = 0;
        double normA = 0;
        double normB = 0;
        var countA = 0;
        var countB = 0;
        var hitA = 0;
        var hitB = 0;

        for (var y = 0; y < h; y++)
        {
            var row = y * w;
            for (var u = uStart; u < uEnd; u++)
            {
                var idxA = row + leftStartX + u;
                var idxB = row + rightStartX + u;

                var actA = a.Mask[idxA] != 0;
                var actB = b.Mask[idxB] != 0;

                if (actA)
                {
                    countA++;
                    if (b.DilatedMask[idxB] != 0)
                        hitA++;
                }

                if (actB)
                {
                    countB++;
                    if (a.DilatedMask[idxA] != 0)
                        hitB++;
                }

                if (actA || actB)
                {
                    double va = a.Contrast[idxA];
                    double vb = b.Contrast[idxB];
                    dot += va * vb;
                    normA += va * va;
                    normB += vb * vb;
                }
            }
        }

        // Require enough fret/barline content in the overlap so blank margins never falsely match.
        var totalActive = countA + countB;
        if (totalActive < 28)
            return (0, 0);

        var iou = (double)(hitA + hitB) / totalActive;
        var denom = Math.Sqrt(normA * normB);
        var ncc = denom > 1e-6 ? dot / denom : 0;
        return (ncc, iou);
    }

    private sealed record OverlapSignature(int Width, int Height, byte[] Contrast, byte[] Mask, byte[] DilatedMask);
}
