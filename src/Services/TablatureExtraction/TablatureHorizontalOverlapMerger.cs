using Rehearse.Models;
using Rehearse.Services.Contracts;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Services.TablatureExtraction;

/// <summary>
/// Detects sliding-window tablature videos where the end of one line reappears at the start of
/// the next line (e.g. horizontal scroll-by-page layouts), stitches overlapping runs into a
/// seamless ribbon, and re-wraps them cleanly at vertical measure barlines so no measure is
/// repeated or cut in half. Non-overlapping page-flip lines pass through untouched.
/// </summary>
public sealed class TablatureHorizontalOverlapMerger(ILoggingService? loggingService = null)
{
    private const int _compareMaxWidth = 720;
    private const double _minOverlapWidthRatio = 0.10;
    private const double _maxOverlapWidthRatio = 0.65;
    private const double _minOverlapNcc = 0.84;
    private const double _minOverlapIoU = 0.80;
    private const int _minOverlapSymbolClusters = 3;
    private const int _contentThreshold = 24;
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

            var match = FindHorizontalOverlap(lines[i], lines[i + 1], out var bestNcc, out var bestIoU);
            overlaps[i] = match;
            if (match.Found)
                anyOverlap = true;

            loggingService?.Debug(
                $"[TabExtract] Overlap {i + 1}->{i + 2}: found={match.Found}, ov={match.OverlapPixels}px, ncc={bestNcc:F2}, iou={bestIoU:F2}, bounds=({match.LeftContentEndX},{match.RightContentStartX})");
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

    public static OverlapMatch FindHorizontalOverlap(CleanedTabLine leftLine, CleanedTabLine rightLine) =>
        FindHorizontalOverlap(leftLine, rightLine, out _, out _);

    public static OverlapMatch FindHorizontalOverlap(
        CleanedTabLine leftLine,
        CleanedTabLine rightLine,
        out double peakNcc,
        out double peakIoU)
    {
        peakNcc = 0;
        peakIoU = 0;

        var w = leftLine.CleanedImage.Width;
        var h = leftLine.CleanedImage.Height;
        if (w < 60 || h < 16 || rightLine.CleanedImage.Width != w || rightLine.CleanedImage.Height != h)
            return default;

        var sharedStaffRows = MergeStaffRows(leftLine.StaffRows, rightLine.StaffRows);
        var sigA = BuildStaffMaskedSignature(leftLine, sharedStaffRows);
        var sigB = BuildStaffMaskedSignature(rightLine, sharedStaffRows);

        var compW = sigA.Width;
        var (compLeftStart, compLeftEnd) = FindStaffMaskedInkBounds(sigA);
        var (compRightStart, compRightEnd) = FindStaffMaskedInkBounds(sigB);
        if (compLeftEnd - compLeftStart < 20 || compRightEnd - compRightStart < 20)
            return default;

        var maxPossibleOv = Math.Min(compLeftEnd, compW - compRightStart);
        var minOv = Math.Max(12, (int)Math.Round(compW * _minOverlapWidthRatio));
        var maxOv = Math.Min(maxPossibleOv, (int)Math.Round(compW * _maxOverlapWidthRatio));
        if (minOv >= maxOv)
            return default;

        var bestOv = -1;
        var bestScore = 0.0;

        // Scan every 1px overlap width: thin fret digits create razor-sharp 1px alignment peaks
        // that a 2px stride can step right over.
        for (var ov = minOv; ov <= maxOv; ov++)
        {
            var (ncc, iou) = EvaluateOverlap(sigA, sigB, compLeftEnd, compRightStart, ov);
            if (ncc > peakNcc)
            {
                peakNcc = ncc;
                peakIoU = iou;
            }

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

        // Convert ink-anchored bounds and overlap to full-resolution pixels, then refine to 1px.
        var scaleToFull = (double)w / compW;
        var leftEndFull = Math.Clamp((int)Math.Round(compLeftEnd * scaleToFull), 1, w);
        var rightStartFull = Math.Clamp((int)Math.Round(compRightStart * scaleToFull), 0, w - 1);
        var approxFullOv = Math.Clamp((int)Math.Round(bestOv * scaleToFull), 1, Math.Min(leftEndFull, w - rightStartFull));
        var exactOv = RefineOverlapFullResolution(leftLine, rightLine, leftEndFull, rightStartFull, approxFullOv);
        return new OverlapMatch(exactOv, leftEndFull, rightStartFull);
    }

    private static List<int> MergeStaffRows(IReadOnlyList<int> rowsA, IReadOnlyList<int> rowsB)
    {
        var merged = new HashSet<int>(rowsA.Count + rowsB.Count);
        foreach (var r in rowsA)
            merged.Add(r);

        foreach (var r in rowsB)
            merged.Add(r);

        return [.. merged];
    }

    private static (int StartX, int EndX) FindStaffMaskedInkBounds(OverlapSignature sig)
    {
        var w = sig.Width;
        var h = sig.Height;
        var minX = w;
        var maxX = -1;

        for (var x = 0; x < w; x++)
        {
            var activeCount = 0;
            for (var y = 0; y < h; y++)
            {
                if (sig.IsStaffBandRow[y])
                    continue;

                if (sig.Mask[y * w + x] != 0)
                    activeCount++;
            }

            // Require at least 2 non-staff ink pixels in a column so horizontal staff endpoints
            // and isolated 1px compression specks never anchor the overlap in empty staff space.
            if (activeCount >= 2)
            {
                if (x < minX)
                    minX = x;

                if (x > maxX)
                    maxX = x;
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
        var ribbonPlayheadPoints = new List<(double TimeSeconds, double RibbonX)>();

        var writeX = 0;
        foreach (var (line, srcX0, srcX1) in slices)
        {
            var copyWidth = srcX1 - srcX0;
            if (copyWidth <= 0)
                continue;

            CopyHorizontalSlice(line.CleanedImage, srcX0, copyWidth, ribbonPixels, ribbonStride, writeX);
            var activeStart = line.ActiveStartSeconds > 0 ? line.ActiveStartSeconds : line.StartSeconds;
            var activeEnd = line.ActiveEndSeconds ?? line.EndSeconds;
            if (activeEnd < activeStart)
                activeEnd = activeStart;

            columnRanges.Add((writeX, writeX + copyWidth, activeStart, activeEnd));

            if (line.PlayheadKeyframes is { Count: > 0 } keyframes && line.CleanedImage.Width > 0)
            {
                var lineSpan = Math.Max(0.001, activeEnd - activeStart);
                foreach (var kf in keyframes)
                {
                    var srcX = kf.NormalizedX * line.CleanedImage.Width;
                    if (srcX < srcX0 || srcX > srcX1)
                        continue;

                    var ribbonX = writeX + (srcX - srcX0);
                    var timeSec = activeStart + kf.RelativeTime * lineSpan;
                    ribbonPlayheadPoints.Add((timeSec, ribbonX));
                }
            }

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
            var sliceKeyframes = ExtractSliceKeyframes(ribbonPlayheadPoints, cursorX, sliceEndX, targetLineWidth, startSec, endSec);

            wrapped.Add(template with
            {
                StartSeconds = startSec,
                EndSeconds = endSec,
                ActiveStartSeconds = startSec,
                ActiveEndSeconds = endSec,
                CleanedImage = lineImg,
                RawImage = lineImg,
                StaffBounds = new ImageRect(0, template.StaffBounds?.Y ?? 0, sliceWidth, template.StaffBounds?.Height ?? height),
                PlayheadKeyframes = sliceKeyframes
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

            var rangeWidth = Math.Max(1, r.EndX - r.StartX);
            var overlapStart = Math.Max(r.StartX, sliceStartX);
            var overlapEnd = Math.Min(r.EndX, sliceEndX);

            var fracStart = (double)(overlapStart - r.StartX) / rangeWidth;
            var fracEnd = (double)(overlapEnd - r.StartX) / rangeWidth;
            var interpStart = r.StartSeconds + (r.EndSeconds - r.StartSeconds) * fracStart;
            var interpEnd = r.StartSeconds + (r.EndSeconds - r.StartSeconds) * fracEnd;

            if (interpStart < minStart)
                minStart = interpStart;

            if (interpEnd > maxEnd)
                maxEnd = interpEnd;
        }

        if (minStart == double.MaxValue)
            return (fallbackStart, fallbackEnd);

        return (minStart, Math.Max(minStart, maxEnd));
    }

    private static IReadOnlyList<TablaturePlayheadKeyframe>? ExtractSliceKeyframes(
        List<(double TimeSeconds, double RibbonX)> ribbonPoints,
        int sliceStartX,
        int sliceEndX,
        int targetLineWidth,
        double sliceStartSeconds,
        double sliceEndSeconds)
    {
        if (ribbonPoints.Count < 2 || targetLineWidth <= 0)
            return null;

        var sliceDuration = sliceEndSeconds - sliceStartSeconds;
        if (sliceDuration <= 0.05)
            return null;

        var matched = ribbonPoints
            .Where(p => p.RibbonX >= sliceStartX && p.RibbonX <= sliceEndX)
            .OrderBy(p => p.TimeSeconds)
            .Select(p => new TablaturePlayheadKeyframe(
                Math.Round(Math.Clamp((p.TimeSeconds - sliceStartSeconds) / sliceDuration, 0.0, 1.0), 4),
                Math.Round(Math.Clamp((p.RibbonX - sliceStartX) / targetLineWidth, 0.0, 1.0), 4)))
            .ToList();

        return matched.Count >= 2 ? matched : null;
    }

    private static OverlapSignature BuildStaffMaskedSignature(CleanedTabLine line, IReadOnlyList<int> sharedStaffRows)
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

        // Suppress horizontal staff lines identically across both lines using the union of their
        // detected staff rows so ±1px row detection jitter never anti-correlates two matching lines.
        var isStaffBandRow = new bool[sh];
        if (sharedStaffRows.Count > 0 && line.CleanedImage.Height > 0)
        {
            var scaleY = (double)sh / line.CleanedImage.Height;
            foreach (var srcRow in sharedStaffRows)
            {
                var cy = (int)Math.Round(srcRow * scaleY);
                for (var dy = -1; dy <= 1; dy++)
                {
                    var y = cy + dy;
                    if (y < 0 || y >= sh)
                        continue;

                    isStaffBandRow[y] = true;
                    var row = y * sw;
                    for (var x = 0; x < sw; x++)
                    {
                        var xPrev = Math.Max(0, x - 1);
                        var xNext = Math.Min(sw - 1, x + 1);
                        var horizGrad = Math.Abs(small[row + xNext] - small[row + xPrev]);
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
        var blurredContrast = BlurContrast3x3(contrast, sw, sh);
        return new OverlapSignature(sw, sh, blurredContrast, mask, dilated, isStaffBandRow);
    }

    private static byte[] BlurContrast3x3(byte[] src, int w, int h)
    {
        var tmp = new byte[w * h];
        var dst = new byte[w * h];

        // Horizontal [1, 2, 1] / 4 pass
        for (var y = 0; y < h; y++)
        {
            var row = y * w;
            for (var x = 0; x < w; x++)
            {
                var l = src[row + Math.Max(0, x - 1)];
                var c = src[row + x];
                var r = src[row + Math.Min(w - 1, x + 1)];
                tmp[row + x] = (byte)((l + (c << 1) + r + 2) >> 2);
            }
        }

        // Vertical [1, 2, 1] / 4 pass
        for (var y = 0; y < h; y++)
        {
            var rowPrev = Math.Max(0, y - 1) * w;
            var rowCur = y * w;
            var rowNext = Math.Min(h - 1, y + 1) * w;
            for (var x = 0; x < w; x++)
            {
                var t = tmp[rowPrev + x];
                var c = tmp[rowCur + x];
                var b = tmp[rowNext + x];
                dst[rowCur + x] = (byte)((t + (c << 1) + b + 2) >> 2);
            }
        }

        return dst;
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

                if (actA || actB || a.DilatedMask[idxA] != 0 || b.DilatedMask[idxB] != 0)
                {
                    double va = a.Contrast[idxA];
                    double vb = b.Contrast[idxB];
                    dot += va * vb;
                    normA += va * va;
                    normB += vb * vb;
                }
            }
        }

        // Require enough fret/barline content and at least 3 distinct horizontal symbol clusters
        // (e.g. a barline + notes, or 3+ notes) so blank margins or 1-2 coincidentally aligned
        // digits never trigger a false overlap.
        var totalActive = countA + countB;
        if (totalActive < 28)
            return (0, 0);

        if (CountHorizontalSymbolClusters(a, leftStartX + uStart, uEnd - uStart) < _minOverlapSymbolClusters)
            return (0, 0);

        var iou = (double)(hitA + hitB) / totalActive;
        var denom = Math.Sqrt(normA * normB);
        var ncc = denom > 1e-6 ? dot / denom : 0;
        return (ncc, iou);
    }

    private static int CountHorizontalSymbolClusters(OverlapSignature sig, int startX, int width)
    {
        var w = sig.Width;
        var h = sig.Height;
        var clusters = 0;
        var gapColumns = 5;

        for (var x = startX; x < startX + width; x++)
        {
            var colActive = false;
            for (var y = 0; y < h; y++)
            {
                if (sig.IsStaffBandRow[y])
                    continue;

                if (sig.Mask[y * w + x] != 0)
                {
                    colActive = true;
                    break;
                }
            }

            if (colActive)
            {
                // Merge gaps <= 4px so multi-digit fret numbers (e.g. "10", "12") count as one symbol.
                if (gapColumns > 4)
                    clusters++;

                gapColumns = 0;
            }
            else
            {
                gapColumns++;
            }
        }

        return clusters;
    }

    private sealed record OverlapSignature(
        int Width,
        int Height,
        byte[] Contrast,
        byte[] Mask,
        byte[] DilatedMask,
        bool[] IsStaffBandRow);
}
