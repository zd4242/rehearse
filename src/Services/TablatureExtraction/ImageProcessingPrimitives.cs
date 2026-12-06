using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Services.TablatureExtraction;

/// <summary>
/// Pure C# image processing helpers operating on packed BGR24 and grayscale buffers.
/// </summary>
public static class ImageProcessingPrimitives
{
    public static byte[] ToGrayscale(BgrImage image)
    {
        var pixelCount = image.Width * image.Height;
        var gray = new byte[pixelCount];
        var src = image.Pixels;

        for (int i = 0, s = 0; i < pixelCount; i++, s += 3)
        {
            var b = src[s];
            var g = src[s + 1];
            var r = src[s + 2];
            gray[i] = (byte)((77 * r + 150 * g + 29 * b) >> 8);
        }

        return gray;
    }

    public static byte[] DownsampleGray(
        ReadOnlySpan<byte> gray,
        int width,
        int height,
        int maxWidth,
        out int outWidth,
        out int outHeight)
    {
        if (width <= maxWidth)
        {
            outWidth = width;
            outHeight = height;
            return gray.ToArray();
        }

        var scale = (double)maxWidth / width;
        outWidth = Math.Max(1, maxWidth);
        outHeight = Math.Max(1, (int)Math.Round(height * scale));
        var dst = new byte[outWidth * outHeight];

        var xRatio = (double)width / outWidth;
        var yRatio = (double)height / outHeight;

        for (var y = 0; y < outHeight; y++)
        {
            var srcY0 = (int)(y * yRatio);
            var srcY1 = Math.Min(height, Math.Max(srcY0 + 1, (int)((y + 1) * yRatio)));

            for (var x = 0; x < outWidth; x++)
            {
                var srcX0 = (int)(x * xRatio);
                var srcX1 = Math.Min(width, Math.Max(srcX0 + 1, (int)((x + 1) * xRatio)));

                var sum = 0;
                var count = 0;
                for (var sy = srcY0; sy < srcY1; sy++)
                {
                    var rowOffset = sy * width;
                    for (var sx = srcX0; sx < srcX1; sx++)
                    {
                        sum += gray[rowOffset + sx];
                        count++;
                    }
                }

                dst[y * outWidth + x] = (byte)(count > 0 ? sum / count : 0);
            }
        }

        return dst;
    }

    /// <summary>
    /// Computes per-row horizontal ridge energy that peaks directly on 1-2px horizontal lines
    /// (both dark-on-light and light-on-dark) while suppressing vertical edges and textured noise.
    /// </summary>
    public static double[] ComputeHorizontalLineProfile(
        ReadOnlySpan<byte> gray,
        int width,
        int height,
        int xStart,
        int xEnd,
        double verticalPenalty = 0.75)
    {
        xStart = Math.Clamp(xStart, 1, Math.Max(1, width - 2));
        xEnd = Math.Clamp(xEnd, xStart, Math.Max(xStart, width - 1));
        var spanWidth = Math.Max(1, xEnd - xStart);
        var profile = new double[height];

        for (var y = 2; y < height - 2; y++)
        {
            var row = y * width;
            var up1 = (y - 1) * width;
            var dn1 = (y + 1) * width;
            var up2 = (y - 2) * width;
            var dn2 = (y + 2) * width;

            double sum = 0;
            for (var x = xStart; x < xEnd; x++)
            {
                var center = gray[row + x];
                var ridge1 = Math.Abs(center - ((gray[up1 + x] + gray[dn1 + x]) * 0.5));
                var ridge2 = Math.Abs(center - ((gray[up2 + x] + gray[dn2 + x]) * 0.5));
                var ridge = Math.Max(ridge1, ridge2);

                var horizGrad = Math.Abs(gray[row + x + 1] - gray[row + x - 1]) * 0.5;
                var response = ridge - verticalPenalty * horizGrad;
                if (response > 4.0)
                    sum += response;
            }

            profile[y] = sum / spanWidth;
        }

        return profile;
    }

    /// <summary>
    /// Computes a binary mask of horizontal gradients (vertical/curved ink strokes such as fret
    /// digits, note stems, and barlines). Horizontal staff lines have near-zero horizontal gradient
    /// and naturally vanish, making this mask ideal for detecting tab line switches while ignoring
    /// moving playheads.
    /// </summary>
    public static byte[] ComputeInkStrokeMask(
        ReadOnlySpan<byte> gray,
        int width,
        int height,
        int threshold = 24)
    {
        var mask = new byte[width * height];

        for (var y = 1; y < height - 1; y++)
        {
            var row = y * width;
            for (var x = 1; x < width - 1; x++)
            {
                var dx = Math.Abs(gray[row + x + 1] - gray[row + x - 1]);
                if (dx >= threshold)
                    mask[row + x] = 1;
            }
        }

        return mask;
    }

    /// <summary>
    /// Like <see cref="ComputeInkStrokeMask"/> but scales the threshold to the frame's strongest
    /// edges, so the faint edges of a translucent playhead or measure highlight fall below it while
    /// digits and barlines stay above it whatever the video's contrast.
    /// </summary>
    public static byte[] ComputeAdaptiveInkStrokeMask(
        ReadOnlySpan<byte> gray,
        int width,
        int height,
        double relativeThreshold = 0.4,
        int minThreshold = 24,
        int maxThreshold = 96)
    {
        var strongest = 0;
        for (var y = 1; y < height - 1; y++)
        {
            var row = y * width;
            for (var x = 1; x < width - 1; x++)
            {
                var dx = Math.Abs(gray[row + x + 1] - gray[row + x - 1]);
                if (dx > strongest)
                    strongest = dx;
            }
        }

        var threshold = Math.Clamp((int)Math.Round(strongest * relativeThreshold), minThreshold, maxThreshold);
        return ComputeInkStrokeMask(gray, width, height, threshold);
    }

    /// <summary>
    /// Clears columns that are ink for most of their height: barlines, and any playhead or highlight
    /// edge that survived thresholding. They are the same on every line (or sweep the line), so
    /// keeping them would make unrelated lines look alike.
    /// </summary>
    public static void SuppressTallVerticalLines(Span<byte> mask, int width, int height, double minHeightFraction = 0.4)
    {
        var minRows = Math.Max(1, (int)Math.Ceiling(height * minHeightFraction));

        for (var x = 0; x < width; x++)
        {
            var count = 0;
            for (var y = 0; y < height; y++)
            {
                if (mask[y * width + x] != 0)
                    count++;
            }

            if (count < minRows)
                continue;

            for (var y = 0; y < height; y++)
                mask[y * width + x] = 0;
        }
    }

    public static byte[] DilateBinaryMask(ReadOnlySpan<byte> mask, int width, int height, int radius = 1)
    {
        if (radius <= 0)
            return mask.ToArray();

        var dst = new byte[width * height];

        for (var y = 0; y < height; y++)
        {
            var y0 = Math.Max(0, y - radius);
            var y1 = Math.Min(height - 1, y + radius);
            var dstRow = y * width;

            for (var x = 0; x < width; x++)
            {
                if (mask[dstRow + x] != 0)
                {
                    dst[dstRow + x] = 1;
                    continue;
                }

                var x0 = Math.Max(0, x - radius);
                var x1 = Math.Min(width - 1, x + radius);
                var found = false;

                for (var sy = y0; sy <= y1 && !found; sy++)
                {
                    var srcRow = sy * width;
                    for (var sx = x0; sx <= x1; sx++)
                    {
                        if (mask[srcRow + sx] != 0)
                        {
                            found = true;
                            break;
                        }
                    }
                }

                if (found)
                    dst[dstRow + x] = 1;
            }
        }

        return dst;
    }

    /// <summary>
    /// Computes symmetric dilated IoU between two binary masks: how much of A is covered by
    /// dilated(B) and vice versa. Tolerates 1px compression jitter without losing digit sensitivity.
    /// </summary>
    public static double ComputeDilatedMaskIoU(
        ReadOnlySpan<byte> maskA,
        ReadOnlySpan<byte> dilatedA,
        ReadOnlySpan<byte> maskB,
        ReadOnlySpan<byte> dilatedB,
        int width,
        int height,
        int shiftX = 0,
        int shiftY = 0)
    {
        var countA = 0;
        var countB = 0;
        var hitA = 0;
        var hitB = 0;

        var yStart = Math.Max(0, -shiftY);
        var yEnd = Math.Min(height, height - shiftY);
        var xStart = Math.Max(0, -shiftX);
        var xEnd = Math.Min(width, width - shiftX);

        for (var y = yStart; y < yEnd; y++)
        {
            var rowA = y * width;
            var rowB = (y + shiftY) * width;

            for (var x = xStart; x < xEnd; x++)
            {
                var idxA = rowA + x;
                var idxB = rowB + x + shiftX;

                if (maskA[idxA] != 0)
                {
                    countA++;
                    if (dilatedB[idxB] != 0)
                        hitA++;
                }

                if (maskB[idxB] != 0)
                {
                    countB++;
                    if (dilatedA[idxA] != 0)
                        hitB++;
                }
            }
        }

        var total = countA + countB;
        if (total == 0)
            return 1.0;

        return (double)(hitA + hitB) / total;
    }

    public static RgbColor EstimateBackgroundColor(BgrImage image)
    {
        var borderR = new List<byte>();
        var borderG = new List<byte>();
        var borderB = new List<byte>();

        var stepX = Math.Max(1, image.Width / 80);
        var stepY = Math.Max(1, image.Height / 20);
        var stride = image.Stride;
        var px = image.Pixels;

        // Top and bottom 2 rows
        int[] sampleRows = [0, Math.Min(1, image.Height - 1), Math.Max(0, image.Height - 2), image.Height - 1];
        foreach (var y in sampleRows)
        {
            var row = y * stride;
            for (var x = 0; x < image.Width; x += stepX)
            {
                var i = row + x * 3;
                borderB.Add(px[i]);
                borderG.Add(px[i + 1]);
                borderR.Add(px[i + 2]);
            }
        }

        // Left and right edges
        int[] sampleCols = [0, image.Width - 1];
        foreach (var x in sampleCols)
        {
            for (var y = 0; y < image.Height; y += stepY)
            {
                var i = y * stride + x * 3;
                borderB.Add(px[i]);
                borderG.Add(px[i + 1]);
                borderR.Add(px[i + 2]);
            }
        }

        return new RgbColor(
            MedianByte(borderR),
            MedianByte(borderG),
            MedianByte(borderB));
    }

    public static byte MedianByte(List<byte> values)
    {
        if (values.Count == 0)
            return 0;

        values.Sort();
        return values[values.Count / 2];
    }

    public static byte MedianByte(Span<byte> values)
    {
        if (values.Length == 0)
            return 0;

        values.Sort();
        return values[values.Length / 2];
    }

    /// <summary>
    /// Applies luminance-only unsharp masking to restore fret-digit crispness without color fringing.
    /// </summary>
    public static BgrImage ApplyLuminanceSharpen(BgrImage image, double amount = 0.45)
    {
        var w = image.Width;
        var h = image.Height;
        var src = image.Pixels;
        var dst = new byte[src.Length];
        Buffer.BlockCopy(src, 0, dst, 0, src.Length);

        var luma = ToGrayscale(image);

        for (var y = 1; y < h - 1; y++)
        {
            var row = y * w;
            var up = (y - 1) * w;
            var dn = (y + 1) * w;

            for (var x = 1; x < w - 1; x++)
            {
                var blur = (
                    luma[up + x - 1] + 2 * luma[up + x] + luma[up + x + 1] +
                    2 * luma[row + x - 1] + 4 * luma[row + x] + 2 * luma[row + x + 1] +
                    luma[dn + x - 1] + 2 * luma[dn + x] + luma[dn + x + 1]) / 16.0;

                var delta = (luma[row + x] - blur) * amount;
                if (Math.Abs(delta) < 1.0)
                    continue;

                var idx = (row + x) * 3;
                dst[idx] = ClampByte(src[idx] + delta);
                dst[idx + 1] = ClampByte(src[idx + 1] + delta);
                dst[idx + 2] = ClampByte(src[idx + 2] + delta);
            }
        }

        return new BgrImage(w, h, dst);
    }

    /// <summary>
    /// Lightness-preserving polarity inversion: flips dark-on-light <-> light-on-dark while keeping
    /// subtle colored accents legible.
    /// </summary>
    public static BgrImage InvertLightness(BgrImage image)
    {
        var src = image.Pixels;
        var dst = new byte[src.Length];

        for (var i = 0; i < src.Length; i += 3)
        {
            var b = src[i];
            var g = src[i + 1];
            var r = src[i + 2];

            var luma = 0.299 * r + 0.587 * g + 0.114 * b;
            var targetLuma = 255.0 - luma;
            var shift = targetLuma - luma;

            dst[i] = ClampByte(b + shift);
            dst[i + 1] = ClampByte(g + shift);
            dst[i + 2] = ClampByte(r + shift);
        }

        return new BgrImage(image.Width, image.Height, dst);
    }

    private static byte ClampByte(double value)
    {
        if (value <= 0)
            return 0;

        if (value >= 255)
            return 255;

        return (byte)Math.Round(value);
    }
}
