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

        var overlap12 = TablatureHorizontalOverlapMerger.FindHorizontalOverlapPixels(cleaned[0], cleaned[1]);
        var overlap23 = TablatureHorizontalOverlapMerger.FindHorizontalOverlapPixels(cleaned[1], cleaned[2]);

        Assert.InRange(overlap12, 266, 274);
        Assert.InRange(overlap23, 266, 274);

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
        Assert.InRange(match.OverlapPixels, 232, 248);

        var merged = _merger.MergeOverlappingLines(cleaned);
        Assert.Equal(2, merged.Count);
        Assert.Equal(0, TablatureHorizontalOverlapMerger.FindHorizontalOverlapPixels(merged[0], merged[1]));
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
