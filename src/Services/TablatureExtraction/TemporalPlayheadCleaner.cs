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
            ActiveStartSeconds: seg.ActiveStartSeconds,
            StaffBounds: staffBounds);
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
    public static List<CleanedTabLine> TrimConsistently(List<CleanedTabLine> lines)
    {
        if (lines.Count == 0)
            return lines;

        // Only unify horizontal trim across lines that share the same source dimensions.
        var refW = lines[0].CleanedImage.Width;
        var refH = lines[0].CleanedImage.Height;
        if (lines.Any(l => l.CleanedImage.Width != refW || l.CleanedImage.Height != refH))
            return lines;

        var minX = refW;
        var maxX = -1;
        var minY = refH;
        var maxY = -1;

        foreach (var line in lines)
        {
            var (lx, rx, ty, by) = FindInkBounds(line.CleanedImage, line.BackgroundColor);
            if (rx < lx || by < ty)
                continue;

            minX = Math.Min(minX, lx);
            maxX = Math.Max(maxX, rx);
            minY = Math.Min(minY, ty);
            maxY = Math.Max(maxY, by);
        }

        if (maxX <= minX || maxY <= minY)
            return lines;

        var trimRect = new ImageRect(
            minX - _horizontalTrimPaddingPx,
            minY - _verticalTrimPaddingPx,
            (maxX - minX + 1) + 2 * _horizontalTrimPaddingPx,
            (maxY - minY + 1) + 2 * _verticalTrimPaddingPx).Clamp(refW, refH);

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

            trimmed.Add(line with
            {
                CleanedImage = line.CleanedImage.Crop(trimRect),
                RawImage = line.RawImage.Crop(trimRect),
                StaffRows = shiftedStaffRows,
                StaffBounds = shiftedStaffBounds
            });
        }

        return trimmed;
    }

    private static (int MinX, int MaxX, int MinY, int MaxY) FindInkBounds(BgrImage image, RgbColor bg)
    {
        var minX = image.Width;
        var maxX = -1;
        var minY = image.Height;
        var maxY = -1;

        var px = image.Pixels;
        var stride = image.Stride;

        for (var y = 0; y < image.Height; y++)
        {
            var row = y * stride;
            for (var x = 0; x < image.Width; x++)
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
}
