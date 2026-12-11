using Rehearse.Models;
using Rehearse.Services.TablatureExtraction;
using Rehearse.Services.TablatureExtraction.Models;
using SkiaSharp;

namespace Rehearse.Tests.TablatureExtraction;

public class TablaturePageStitcherTests
{
    private readonly TemporalPlayheadCleaner _cleaner = new(new StaffCombRegionDetector());
    private readonly TablaturePageStitcher _stitcher = new();

    [Fact]
    public void StitchPages_RespectsLinesPerPageAndManualPageBreakAndProducesValidPngs()
    {
        var lines = CreateCleanedLines(count: 6, darkMode: false);
        var options = new PageStitchOptions(
            LinesPerPage: 4,
            LineSpacingPx: 16,
            PagePaddingPx: 20,
            ManualPageBreakBeforeIndices: new HashSet<int> { 2 });

        var alternates = new Dictionary<int, List<TablatureTimeRange>>
        {
            [0] = [new TablatureTimeRange(100.0, 110.0)]
        };

        var pages = _stitcher.StitchPages(lines, options, alternates);

        // Manual break before index 2 -> Page 1: [0, 1], Page 2: [2, 3, 4, 5]
        Assert.Equal(2, pages.Count);
        Assert.Equal(2, pages[0].LineSyncInfos.Count);
        Assert.Equal(4, pages[1].LineSyncInfos.Count);
        Assert.Single(pages[0].LineSyncInfos[0].AlternateOccurrences!);

        // Shorter page (2 lines) matches full page (4 lines) dimensions so carousel widths stay uniform.
        Assert.Equal(pages[1].Width, pages[0].Width);
        Assert.Equal(pages[1].Height, pages[0].Height);

        foreach (var page in pages)
        {
            using var decoded = SKBitmap.Decode(page.PngBytes);
            Assert.NotNull(decoded);
            Assert.Equal(page.Width, decoded.Width);
            Assert.Equal(page.Height, decoded.Height);

            foreach (var sync in page.LineSyncInfos)
            {
                Assert.InRange(sync.NormalizedTopY, 0.0, 1.0);
                Assert.InRange(sync.NormalizedBottomY, sync.NormalizedTopY, 1.0);
            }
        }
    }

    [Fact]
    public void StitchPages_DarkModeNormalizedToLight_FlipsCanvasToBrightBackground()
    {
        var lines = CreateCleanedLines(count: 2, darkMode: true);
        var pages = _stitcher.StitchPages(lines, new PageStitchOptions(
            LinesPerPage: 5,
            ColorMode: TablatureColorMode.Light,
            Sharpen: true));

        Assert.Single(pages);

        using var decoded = SKBitmap.Decode(pages[0].PngBytes);
        Assert.NotNull(decoded);
        var corner = decoded.GetPixel(2, 2);
        var luma = 0.299 * corner.Red + 0.587 * corner.Green + 0.114 * corner.Blue;
        Assert.True(luma > 200, $"Expected inverted light-mode background luma > 200, got {luma:F1}");
    }

    [Fact]
    public void StitchPages_SharedTrailingMarginAcrossIncludedLines_TrimsDeadWhitespaceAndPreservesSyncBounds()
    {
        var bg = new RgbColor(250, 250, 250);
        var line1 = CreatePaddedTabLine(index: 0, canvasWidth: 720, contentWidth: 500, height: 100, bg);
        var line2 = CreatePaddedTabLine(index: 1, canvasWidth: 720, contentWidth: 560, height: 100, bg);

        var options = new PageStitchOptions(LinesPerPage: 1, PagePaddingPx: 20);
        var pages = _stitcher.StitchPages([line1, line2], options);

        Assert.Equal(2, pages.Count);
        Assert.Equal(pages[1].Width, pages[0].Width);
        // Widest content is 560px (+8px horizontal trim padding on each side = ~576px, + 40px page padding = ~616px),
        // well below the untrimmed 720 + 40 = 760px width.
        Assert.True(pages[0].Width < 640, $"Expected shared trailing whitespace to be trimmed, got width {pages[0].Width}");
        Assert.True(pages[0].Width >= 560 + 2 * options.PagePaddingPx);

        var firstSync = pages[0].LineSyncInfos[0];
        var secondSync = pages[1].LineSyncInfos[0];
        Assert.NotNull(firstSync.NormalizedRightX);
        Assert.NotNull(secondSync.NormalizedRightX);
        Assert.True(firstSync.NormalizedRightX.Value < secondSync.NormalizedRightX.Value);
        Assert.InRange(secondSync.NormalizedRightX.Value, 0.90, 1.0);
    }

    private static CleanedTabLine CreatePaddedTabLine(
        int index,
        int canvasWidth,
        int contentWidth,
        int height,
        RgbColor bg)
    {
        var pixels = new byte[canvasWidth * height * 3];
        for (var i = 0; i < pixels.Length; i += 3)
        {
            pixels[i] = bg.B;
            pixels[i + 1] = bg.G;
            pixels[i + 2] = bg.R;
        }

        // Draw a dark border/bar across [0, contentWidth) inside y=[20..80].
        for (var y = 20; y <= 80; y += 12)
        {
            var row = y * canvasWidth * 3;
            for (var x = 0; x < contentWidth; x++)
            {
                pixels[row + x * 3] = 20;
                pixels[row + x * 3 + 1] = 20;
                pixels[row + x * 3 + 2] = 20;
            }
        }

        var img = new BgrImage(canvasWidth, height, pixels);
        return new CleanedTabLine(
            Index: index,
            SlotIndex: 0,
            StartSeconds: index * 8.0,
            EndSeconds: (index + 1) * 8.0,
            CleanedImage: img,
            RawImage: img,
            IsDarkMode: false,
            BackgroundColor: bg,
            StaffRows: [20, 32, 44, 56, 68, 80],
            StaffBounds: new ImageRect(0, 20, contentWidth, 61));
    }

    private IReadOnlyList<CleanedTabLine> CreateCleanedLines(int count, bool darkMode)
    {
        var crop = new ImageRect(40, 368, 720, 114);
        IReadOnlyList<SyntheticTabFrameBuilder.FretNote>[] patterns =
        [
            SyntheticTabFrameBuilder.PatternA,
            SyntheticTabFrameBuilder.PatternB,
            SyntheticTabFrameBuilder.PatternC,
            SyntheticTabFrameBuilder.PatternD
        ];

        var segments = new List<ExtractedLineSegment>(count);
        for (var i = 0; i < count; i++)
        {
            var img = SyntheticTabFrameBuilder
                .RenderTutorialFrame(800, 540, darkMode, patterns[i % patterns.Length], includeFretboardDistractor: false, includeStandardNotation: false)
                .Crop(crop);

            segments.Add(new ExtractedLineSegment(
                SlotIndex: 0,
                StartSeconds: i * 8.0,
                EndSeconds: (i + 1) * 8.0,
                ActiveStartSeconds: i * 8.0,
                ActiveEndSeconds: (i + 1) * 8.0,
                Frames: [img]));
        }

        return _cleaner.CleanSegments(segments);
    }
}
