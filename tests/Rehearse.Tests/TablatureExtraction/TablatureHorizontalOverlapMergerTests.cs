using Rehearse.Services.TablatureExtraction;
using Rehearse.Services.TablatureExtraction.Models;
using SkiaSharp;

namespace Rehearse.Tests.TablatureExtraction;

public class TablatureHorizontalOverlapMergerTests
{
    private readonly StaffCombRegionDetector _detector = new();
    private readonly TemporalPlayheadCleaner _cleaner;
    private readonly TablatureHorizontalOverlapMerger _merger = new();

    public TablatureHorizontalOverlapMergerTests()
    {
        _cleaner = new TemporalPlayheadCleaner(_detector);
    }

    [Fact]
    public void MergeOverlappingLines_DarkModeSlidingWindow_DetectsOverlapStitchesAndRewrapsAtBarlines()
    {
        // Render a continuous 9-measure dark-mode ribbon (9 * 180 = 1620px wide), then slice
        // 3 overlapping 720px windows (each advancing by 450px -> 270px exact overlap, like Lumière).
        var ribbon = RenderContinuousDarkRibbon(measureCount: 9, measureWidth: 180, height: 112);
        var win1 = ribbon.Crop(new ImageRect(0, 0, 720, 112));
        var win2 = ribbon.Crop(new ImageRect(450, 0, 720, 112));
        var win3 = ribbon.Crop(new ImageRect(900, 0, 720, 112));

        var cleaned = _cleaner.CleanSegments([
            new ExtractedLineSegment(0, 0, 9, 0, 9, [win1]),
            new ExtractedLineSegment(0, 9, 18, 9, 18, [win2]),
            new ExtractedLineSegment(0, 18, 29, 18, 29, [win3])
        ]);

        var match12 = TablatureHorizontalOverlapMerger.FindHorizontalOverlap(cleaned[0], cleaned[1]);
        var match23 = TablatureHorizontalOverlapMerger.FindHorizontalOverlap(cleaned[1], cleaned[2]);

        Assert.True(match12.Found);
        Assert.True(match23.Found);
        // Each window advances by exactly 450px along the ribbon.
        Assert.InRange(match12.LeftContentEndX - match12.OverlapPixels - match12.RightContentStartX, 446, 454);
        Assert.InRange(match23.LeftContentEndX - match23.OverlapPixels - match23.RightContentStartX, 446, 454);

        var merged = _merger.MergeOverlappingLines(cleaned);

        // 9 measures at 180px = 1620px total -> wraps cleanly at barlines into 3 non-overlapping
        // lines of 3-4 measures (total width <= 720 each, uniform 720px canvas width), and consecutive
        // merged lines no longer overlap each other.
        Assert.InRange(merged.Count, 2, 3);
        Assert.All(merged, line => Assert.Equal(cleaned[0].CleanedImage.Width, line.CleanedImage.Width));
        Assert.Equal(0, merged[0].StartSeconds);
        Assert.Equal(29, merged[^1].EndSeconds);

        for (var i = 0; i < merged.Count - 1; i++)
        {
            var residualOverlap = TablatureHorizontalOverlapMerger.FindHorizontalOverlapPixels(merged[i], merged[i + 1]);
            Assert.Equal(0, residualOverlap);
        }
    }

    [Fact]
    public void MergeOverlappingLines_NonOverlappingPageFlipLines_ReturnsUntouched()
    {
        var crop = new ImageRect(40, 368, 720, 114);
        var lineA = SyntheticTabFrameBuilder
            .RenderTutorialFrame(800, 540, false, SyntheticTabFrameBuilder.PatternA, includeFretboardDistractor: false, includeStandardNotation: false)
            .Crop(crop);
        var lineB = SyntheticTabFrameBuilder
            .RenderTutorialFrame(800, 540, false, SyntheticTabFrameBuilder.PatternB, includeFretboardDistractor: false, includeStandardNotation: false)
            .Crop(crop);
        var lineC = SyntheticTabFrameBuilder
            .RenderTutorialFrame(800, 540, false, SyntheticTabFrameBuilder.PatternC, includeFretboardDistractor: false, includeStandardNotation: false)
            .Crop(crop);

        var cleaned = _cleaner.CleanSegments([
            new ExtractedLineSegment(0, 0, 10, 0, 10, [lineA]),
            new ExtractedLineSegment(0, 10, 20, 10, 20, [lineB]),
            new ExtractedLineSegment(0, 20, 30, 20, 30, [lineC])
        ]);

        var merged = _merger.MergeOverlappingLines(cleaned);

        Assert.Same(cleaned, merged);
    }

    [Fact]
    public void MergeOverlappingLines_PaddedBlankMarginsOnLeftAndRight_StillDetectsAndStitchesOverlap()
    {
        // Reproduces Lumière lines where Line A has trailing black margin on the right and Line B
        // has leading black margin on the left inside the unified trim box.
        var ribbon = RenderContinuousDarkRibbon(measureCount: 7, measureWidth: 180, height: 112);
        var bg = new RgbColor(14, 14, 18);

        // Line A: measures 0..3 (660px) padded with 60px blank black margin on the right -> 720px.
        var rawA = ribbon.Crop(new ImageRect(0, 0, 660, 112));
        var paddedA = PadHorizontal(rawA, padLeft: 0, padRight: 60, bg);

        // Line B: measures 2.5..6.5 (680px) padded with 40px blank black margin on the left -> 720px.
        // Overlap between rawA (0..660) and rawB (420..1100) is 240px!
        var rawB = ribbon.Crop(new ImageRect(420, 0, 680, 112));
        var paddedB = PadHorizontal(rawB, padLeft: 40, padRight: 0, bg);

        var cleaned = _cleaner.CleanSegments([
            new ExtractedLineSegment(0, 0, 10, 0, 10, [paddedA]),
            new ExtractedLineSegment(0, 10, 20, 10, 20, [paddedB])
        ]);

        var match = TablatureHorizontalOverlapMerger.FindHorizontalOverlap(cleaned[0], cleaned[1]);
        Assert.True(match.Found, "Expected overlap to be found despite asymmetric blank margins");
        // rawA (0..660, padLeft=0) vs rawB (420..1100, padLeft=40) -> horizontal shift is 420 - 40 = 380px.
        Assert.InRange(match.LeftContentEndX - match.OverlapPixels - match.RightContentStartX, 376, 384);

        var merged = _merger.MergeOverlappingLines(cleaned);
        Assert.Equal(2, merged.Count);
        Assert.Equal(0, TablatureHorizontalOverlapMerger.FindHorizontalOverlapPixels(merged[0], merged[1]));
    }

    [Fact]
    public void MergeOverlappingLines_EmptyStaffOverhangAndCutOffRightNotes_DetectsOverlapAndRestoresNotes()
    {
        // Reproduces Lumière Line #4 -> #5:
        // Line A has the final beat of its last measure cut off (replaced by empty trailing staff lines),
        // while Line B begins with empty leading staff lines before the shared measure and includes
        // the complete measure on the right.
        var ribbon = RenderContinuousDarkRibbon(measureCount: 7, measureWidth: 180, height: 112);
        var bg = new RgbColor(14, 14, 18);

        // Line A covers x=0..720, but we erase the last beat (x=670..720) back to bare horizontal staff lines.
        var winA = ribbon.Crop(new ImageRect(0, 0, 720, 112));
        EraseDigitsKeepStaffLines(winA, startX: 670, endX: 720, topY: 20, spacing: 14, bg);

        // Line B covers x=495..1215, with x=0..45 (45px before the measure barline at x=540) erased to bare staff lines.
        var winB = ribbon.Crop(new ImageRect(495, 0, 720, 112));
        EraseDigitsKeepStaffLines(winB, startX: 0, endX: 43, topY: 20, spacing: 14, bg);

        var cleaned = _cleaner.CleanSegments([
            new ExtractedLineSegment(0, 0, 10, 0, 10, [winA]),
            new ExtractedLineSegment(0, 10, 20, 10, 20, [winB])
        ]);

        var match = TablatureHorizontalOverlapMerger.FindHorizontalOverlap(cleaned[0], cleaned[1]);
        Assert.True(match.Found, "Expected overlap to be detected despite empty leading/trailing staff overhangs");
        Assert.InRange(match.LeftContentEndX - match.OverlapPixels - match.RightContentStartX, 491, 499);

        var merged = _merger.MergeOverlappingLines(cleaned);
        Assert.Equal(2, merged.Count);
        Assert.Equal(0, TablatureHorizontalOverlapMerger.FindHorizontalOverlapPixels(merged[0], merged[1]));
    }

    [Fact]
    public void MergeOverlappingLines_StaticFullHeightRightBorderWithShortOverlap_StripsBorderAndMergesWithoutDuplicates()
    {
        // Reproduces Interstellar: a static full-height vertical window border (+ tiny outer speck)
        // at the right edge of every cropped frame with a ~1-measure overlap between consecutive frames.
        var ribbon = RenderContinuousDarkRibbon(measureCount: 7, measureWidth: 180, height: 112);
        var bg = new RgbColor(14, 14, 18);

        var winA = AppendStaticRightBorder(ribbon.Crop(new ImageRect(0, 0, 720, 112)), borderWidth: 6, bg);
        var winB = AppendStaticRightBorder(ribbon.Crop(new ImageRect(520, 0, 720, 112)), borderWidth: 6, bg);

        var cleaned = _cleaner.CleanSegments([
            new ExtractedLineSegment(0, 0, 10, 0, 10, [winA]),
            new ExtractedLineSegment(0, 10, 20, 10, 20, [winB])
        ]);

        // The static full-height border and outer speck should be trimmed off before overlap detection.
        Assert.True(cleaned[0].CleanedImage.Width <= 720, $"Expected static right border to be stripped, got width {cleaned[0].CleanedImage.Width}");

        var match = TablatureHorizontalOverlapMerger.FindHorizontalOverlap(cleaned[0], cleaned[1]);
        Assert.True(match.Found, "Expected ~1-measure overlap to be detected once static right border is stripped");

        var merged = _merger.MergeOverlappingLines(cleaned);
        Assert.Equal(2, merged.Count);
        Assert.Equal(0, TablatureHorizontalOverlapMerger.FindHorizontalOverlapPixels(merged[0], merged[1]));
    }

    private static BgrImage AppendStaticRightBorder(BgrImage src, int borderWidth, RgbColor bg)
    {
        // Append: [borderWidth px full-height bright border] + [8px blank gap] + [1px speck] + [4px blank margin].
        var extra = borderWidth + 13;
        var padded = PadHorizontal(src, padLeft: 0, padRight: extra, bg);
        var borderStartX = src.Width;

        for (var y = 0; y < padded.Height; y++)
        {
            var row = y * padded.Stride;
            for (var x = borderStartX; x < borderStartX + borderWidth; x++)
            {
                var i = row + x * 3;
                padded.Pixels[i] = 240;
                padded.Pixels[i + 1] = 240;
                padded.Pixels[i + 2] = 240;
            }
        }

        // Tiny isolated speck outside the border, like a cropped UI artifact.
        var speckOffset = 8 * padded.Stride + (borderStartX + borderWidth + 8) * 3;
        padded.Pixels[speckOffset] = 220;
        padded.Pixels[speckOffset + 1] = 220;
        padded.Pixels[speckOffset + 2] = 220;

        return padded;
    }

    private static void EraseDigitsKeepStaffLines(BgrImage img, int startX, int endX, int topY, int spacing, RgbColor bg)
    {
        var staffYs = new HashSet<int>();
        for (var s = 0; s < 6; s++)
        {
            staffYs.Add(topY + s * spacing);
            staffYs.Add(topY + s * spacing + 1);
        }

        for (var y = 0; y < img.Height; y++)
        {
            var isStaff = staffYs.Contains(y);
            var row = y * img.Stride;
            for (var x = startX; x < endX && x < img.Width; x++)
            {
                var i = row + x * 3;
                if (isStaff)
                {
                    img.Pixels[i] = 240;
                    img.Pixels[i + 1] = 235;
                    img.Pixels[i + 2] = 235;
                }
                else
                {
                    img.Pixels[i] = bg.B;
                    img.Pixels[i + 1] = bg.G;
                    img.Pixels[i + 2] = bg.R;
                }
            }
        }
    }

    private static BgrImage PadHorizontal(BgrImage src, int padLeft, int padRight, RgbColor bg)
    {
        var newW = src.Width + padLeft + padRight;
        var dst = new byte[newW * src.Height * 3];
        for (var i = 0; i < dst.Length; i += 3)
        {
            dst[i] = bg.B;
            dst[i + 1] = bg.G;
            dst[i + 2] = bg.R;
        }

        for (var y = 0; y < src.Height; y++)
        {
            Buffer.BlockCopy(
                src.Pixels,
                y * src.Stride,
                dst,
                y * (newW * 3) + padLeft * 3,
                src.Stride);
        }

        return new BgrImage(newW, src.Height, dst);
    }

    private static BgrImage RenderContinuousDarkRibbon(int measureCount, int measureWidth, int height)
    {
        var width = measureCount * measureWidth;
        var topY = 20;
        var spacing = 14;
        var bg = new SKColor(14, 14, 18);
        var ink = new SKColor(235, 235, 240);

        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(bg);

        using var linePaint = new SKPaint { Color = ink, StrokeWidth = 1.5f, IsAntialias = false };
        for (var s = 0; s < 6; s++)
            canvas.DrawLine(0, topY + s * spacing, width, topY + s * spacing, linePaint);

        var bottomY = topY + 5 * spacing;
        for (var m = 0; m <= measureCount; m++)
        {
            var bx = Math.Clamp(m * measureWidth, 2, width - 3);
            canvas.DrawLine(bx, topY, bx, bottomY, linePaint);
        }

        using var textPaint = new SKPaint
        {
            Color = ink,
            TextSize = 13f,
            IsAntialias = true,
            FakeBoldText = true,
            TextAlign = SKTextAlign.Center
        };
        using var clearPaint = new SKPaint { Color = bg, Style = SKPaintStyle.Fill };

        // Give every measure a distinct fret pattern so only true horizontal overlap correlates.
        string[] digits = ["0", "1", "2", "3", "4", "5", "7", "8", "9", "10", "12"];
        for (var m = 0; m < measureCount; m++)
        {
            for (var beat = 0; beat < 4; beat++)
            {
                var str = (m * 2 + beat) % 6;
                var digit = digits[(m * 3 + beat * 2) % digits.Length];
                var nx = m * measureWidth + 28 + beat * 38;
                var ny = topY + str * spacing;
                canvas.DrawRect(nx - 8, ny - 6, 16, 12, clearPaint);
                canvas.DrawText(digit, nx, ny + 4.5f, textPaint);
            }
        }

        return TablaturePageStitcher.CreateBgrFromSkBitmap(bitmap);
    }
}
