using Rehearse.Models;
using Rehearse.Services.TablatureExtraction.Models;
using SkiaSharp;

namespace Rehearse.Services.TablatureExtraction;

/// <summary>
/// Composites cleaned tablature lines into uniform-width, multi-page lossless PNG sheets using
/// SkiaSharp, applying optional sharpening and Light/Dark polarity normalization and emitting
/// normalized vertical sync metadata for each line.
/// </summary>
public sealed class TablaturePageStitcher
{
    public IReadOnlyList<StitchedTablaturePage> StitchPages(
        IReadOnlyList<CleanedTabLine> includedLines,
        PageStitchOptions? options = null,
        IReadOnlyDictionary<int, List<TablatureTimeRange>>? alternateOccurrencesByLineIndex = null)
    {
        if (includedLines.Count == 0)
            return [];

        var opts = options ?? new PageStitchOptions();
        var normalizedLines = TemporalPlayheadCleaner.TrimConsistently(includedLines);
        var linesPerPage = Math.Clamp(opts.LinesPerPage, 1, 20);
        var pageGroups = PartitionIntoPages(normalizedLines, linesPerPage, opts.ManualPageBreakBeforeIndices);

        // Normalize all pages to the same width and height (matching the tallest page, like printed
        // sheet music) so shorter final pages align flush and render at the exact same scale in the carousel.
        var targetLineWidth = normalizedLines.Max(l => l.CleanedImage.Width);
        var uniformPageHeight = pageGroups.Max(group => ComputeNaturalPageHeight(group, targetLineWidth, opts));
        var pages = new List<StitchedTablaturePage>(pageGroups.Count);

        foreach (var group in pageGroups)
        {
            var page = RenderSinglePage(group, targetLineWidth, uniformPageHeight, opts, alternateOccurrencesByLineIndex);
            pages.Add(page);
        }

        return pages;
    }

    private static int ComputeNaturalPageHeight(List<CleanedTabLine> pageLines, int targetLineWidth, PageStitchOptions opts)
    {
        var totalLineHeight = 0;
        foreach (var line in pageLines)
        {
            var scale = (double)targetLineWidth / line.CleanedImage.Width;
            totalLineHeight += Math.Max(1, (int)Math.Round(line.CleanedImage.Height * scale));
        }

        return 2 * opts.PagePaddingPx
               + totalLineHeight
               + Math.Max(0, pageLines.Count - 1) * opts.LineSpacingPx;
    }

    public static List<List<CleanedTabLine>> PartitionIntoPages(
        IReadOnlyList<CleanedTabLine> lines,
        int linesPerPage,
        IReadOnlySet<int>? manualBreakBeforeIndices)
    {
        var pages = new List<List<CleanedTabLine>>();
        var current = new List<CleanedTabLine>();

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var hasManualBreak = i > 0
                                 && manualBreakBeforeIndices != null
                                 && manualBreakBeforeIndices.Contains(line.Index);

            if (current.Count > 0 && (hasManualBreak || current.Count >= linesPerPage))
            {
                pages.Add(current);
                current = [];
            }

            current.Add(line);
        }

        if (current.Count > 0)
            pages.Add(current);

        return pages;
    }

    private static StitchedTablaturePage RenderSinglePage(
        List<CleanedTabLine> pageLines,
        int targetLineWidth,
        int uniformPageHeight,
        PageStitchOptions opts,
        IReadOnlyDictionary<int, List<TablatureTimeRange>>? alternateOccurrencesByLineIndex)
    {
        var processedImages = new List<(CleanedTabLine Line, BgrImage Image, int ScaledHeight)>(pageLines.Count);

        foreach (var line in pageLines)
        {
            var img = line.CleanedImage;

            if (opts.Sharpen)
                img = ImageProcessingPrimitives.ApplyLuminanceSharpen(img);

            var shouldInvert = (opts.ColorMode == TablatureColorMode.Light && line.IsDarkMode)
                               || (opts.ColorMode == TablatureColorMode.Dark && !line.IsDarkMode);
            if (shouldInvert)
                img = ImageProcessingPrimitives.InvertLightness(img);

            var scale = (double)targetLineWidth / img.Width;
            var scaledHeight = Math.Max(1, (int)Math.Round(img.Height * scale));
            processedImages.Add((line, img, scaledHeight));
        }

        var pageWidth = targetLineWidth + 2 * opts.PagePaddingPx;
        var naturalHeight = 2 * opts.PagePaddingPx
                            + processedImages.Sum(p => p.ScaledHeight)
                            + Math.Max(0, processedImages.Count - 1) * opts.LineSpacingPx;
        var pageHeight = Math.Max(naturalHeight, uniformPageHeight);

        var pageBg = ResolvePageBackground(pageLines[0], opts.ColorMode);

        using var surface = SKSurface.Create(new SKImageInfo(pageWidth, pageHeight, SKColorType.Bgra8888, SKAlphaType.Opaque));
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(pageBg.R, pageBg.G, pageBg.B));

        var syncInfos = new List<TablatureLineSyncInfo>(processedImages.Count);
        var currentY = opts.PagePaddingPx;

        using var paint = new SKPaint
        {
            IsAntialias = true,
            FilterQuality = SKFilterQuality.High
        };

        foreach (var (line, img, scaledHeight) in processedImages)
        {
            using var lineBitmap = CreateSkBitmapFromBgr(img);
            var destRect = new SKRect(
                opts.PagePaddingPx,
                currentY,
                opts.PagePaddingPx + targetLineWidth,
                currentY + scaledHeight);

            canvas.DrawBitmap(lineBitmap, destRect, paint);

            List<TablatureTimeRange>? alternates = null;
            if (alternateOccurrencesByLineIndex != null
                && alternateOccurrencesByLineIndex.TryGetValue(line.Index, out var foundAlternates)
                && foundAlternates.Count > 0)
            {
                alternates = foundAlternates;
            }

            var leftPx = opts.PagePaddingPx;
            var rightPx = opts.PagePaddingPx + targetLineWidth;
            if (line.StaffBounds is { Width: > 0 } sb && img.Width > 0)
            {
                var scaleX = (double)targetLineWidth / img.Width;
                leftPx = opts.PagePaddingPx + (int)Math.Round(sb.X * scaleX);
                rightPx = opts.PagePaddingPx + (int)Math.Round(sb.Right * scaleX);
            }

            var normLeftX = Math.Round(Math.Clamp((double)leftPx / pageWidth, 0.0, 1.0), 4);
            var normRightX = Math.Round(Math.Clamp((double)rightPx / pageWidth, normLeftX + 0.01, 1.0), 4);

            List<TablaturePlayheadKeyframe>? pageKeyframes = null;
            if (line.PlayheadKeyframes is { Count: >= 2 } kfs)
            {
                // Remap keyframes from full CleanedImage X to the active content span [normLeftX..normRightX] if narrower.
                if (line.StaffBounds is { Width: > 0 } sbKf && img.Width > 0 && sbKf.Width < img.Width)
                {
                    pageKeyframes = kfs
                        .Select(k => new TablaturePlayheadKeyframe(
                            k.RelativeTime,
                            Math.Round(Math.Clamp((k.NormalizedX * img.Width - sbKf.X) / sbKf.Width, 0.0, 1.0), 4)))
                        .ToList();
                }
                else
                {
                    pageKeyframes = [.. kfs];
                }
            }

            syncInfos.Add(new TablatureLineSyncInfo(
                StartSeconds: line.StartSeconds,
                EndSeconds: line.EndSeconds,
                NormalizedTopY: Math.Round((double)currentY / pageHeight, 4),
                NormalizedBottomY: Math.Round((double)(currentY + scaledHeight) / pageHeight, 4),
                AlternateOccurrences: alternates,
                ActiveStartSeconds: line.ActiveStartSeconds > 0 ? Math.Round(line.ActiveStartSeconds, 3) : null,
                ActiveEndSeconds: line.ActiveEndSeconds is { } ae ? Math.Round(ae, 3) : null,
                NormalizedLeftX: normLeftX,
                NormalizedRightX: normRightX,
                PlayheadKeyframes: pageKeyframes));

            currentY += scaledHeight + opts.LineSpacingPx;
        }

        using var snapshot = surface.Snapshot();
        using var data = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        return new StitchedTablaturePage(data.ToArray(), pageWidth, pageHeight, syncInfos);
    }

    private static RgbColor ResolvePageBackground(CleanedTabLine referenceLine, TablatureColorMode colorMode)
    {
        var shouldInvert = (colorMode == TablatureColorMode.Light && referenceLine.IsDarkMode)
                           || (colorMode == TablatureColorMode.Dark && !referenceLine.IsDarkMode);

        if (!shouldInvert)
            return referenceLine.BackgroundColor;

        var bg = referenceLine.BackgroundColor;
        var luma = bg.Luma;
        var shift = (255.0 - luma) - luma;
        return new RgbColor(
            (byte)Math.Clamp(Math.Round(bg.R + shift), 0, 255),
            (byte)Math.Clamp(Math.Round(bg.G + shift), 0, 255),
            (byte)Math.Clamp(Math.Round(bg.B + shift), 0, 255));
    }

    public static SKBitmap CreateSkBitmapFromBgr(BgrImage image)
    {
        var bitmap = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        var src = image.Pixels;
        var pixelCount = image.Width * image.Height;
        var bgra = new byte[pixelCount * 4];

        for (int s = 0, d = 0; s < pixelCount * 3; s += 3, d += 4)
        {
            bgra[d] = src[s];
            bgra[d + 1] = src[s + 1];
            bgra[d + 2] = src[s + 2];
            bgra[d + 3] = 255;
        }

        System.Runtime.InteropServices.Marshal.Copy(bgra, 0, bitmap.GetPixels(), bgra.Length);
        return bitmap;
    }

    public static BgrImage CreateBgrFromSkBitmap(SKBitmap bitmap)
    {
        using var converted = bitmap.ColorType == SKColorType.Bgra8888
            ? null
            : bitmap.Copy(SKColorType.Bgra8888);
        var source = converted ?? bitmap;

        var width = source.Width;
        var height = source.Height;
        var bgra = new byte[width * height * 4];
        System.Runtime.InteropServices.Marshal.Copy(source.GetPixels(), bgra, 0, bgra.Length);

        var bgr = new byte[width * height * 3];
        for (int s = 0, d = 0; s < bgra.Length; s += 4, d += 3)
        {
            bgr[d] = bgra[s];
            bgr[d + 1] = bgra[s + 1];
            bgr[d + 2] = bgra[s + 2];
        }

        return new BgrImage(width, height, bgr);
    }
}
