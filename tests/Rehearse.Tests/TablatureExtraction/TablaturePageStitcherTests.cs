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
