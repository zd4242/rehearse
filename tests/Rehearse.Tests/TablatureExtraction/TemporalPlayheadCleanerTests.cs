using Rehearse.Services.TablatureExtraction;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Tests.TablatureExtraction;

public class TemporalPlayheadCleanerTests
{
    private readonly TemporalPlayheadCleaner _cleaner = new(new StaffCombRegionDetector());

    [Fact]
    public void ComputePlayheadFreeComposite_MovingBlueBar_ErasesCursorCompletely()
    {
        var crop = new ImageRect(40, 368, 720, 114);
        var groundTruth = SyntheticTabFrameBuilder
            .RenderTutorialFrame(800, 540, darkMode: false, SyntheticTabFrameBuilder.PatternA, includeFretboardDistractor: false, includeStandardNotation: false)
            .Crop(crop);

        double[] ratios = [0.12, 0.30, 0.50, 0.70, 0.88];
        var frames = ratios
            .Select(r => SyntheticTabFrameBuilder
                .RenderTutorialFrame(800, 540, darkMode: false, SyntheticTabFrameBuilder.PatternA, includeFretboardDistractor: false, includeStandardNotation: false, verticalPlayheadXRatio: r)
                .Crop(crop))
            .ToList();

        var bg = ImageProcessingPrimitives.EstimateBackgroundColor(groundTruth);
        var cleaned = _cleaner.ComputePlayheadFreeComposite(frames, bg);

        var meanAbsError = ComputeMeanAbsDiff(groundTruth, cleaned);
        Assert.True(meanAbsError < 1.0, $"Expected playhead to be erased cleanly, but mean pixel error was {meanAbsError:F2}");
    }

    [Fact]
    public void ComputePlayheadFreeComposite_DarkModeMeasureBoxDwellingOver60Percent_StillErasesHighlight()
    {
        var crop = new ImageRect(40, 368, 720, 114);
        var groundTruth = SyntheticTabFrameBuilder
            .RenderTutorialFrame(800, 540, darkMode: true, SyntheticTabFrameBuilder.PatternA, includeFretboardDistractor: false, includeStandardNotation: false)
            .Crop(crop);

        // Measure 2 is highlighted in 5 out of 8 frames (62.5% dwell!) — naive median would leave the highlight;
        // chroma-tint column exclusion must still erase it using the 3 untinted frames.
        int[] highlightedMeasures = [0, 1, 2, 2, 2, 2, 2, 3];
        var frames = highlightedMeasures
            .Select(m => SyntheticTabFrameBuilder
                .RenderTutorialFrame(800, 540, darkMode: true, SyntheticTabFrameBuilder.PatternA, includeFretboardDistractor: false, includeStandardNotation: false, highlightedMeasureIndex: m)
                .Crop(crop))
            .ToList();

        var bg = ImageProcessingPrimitives.EstimateBackgroundColor(groundTruth);
        var cleaned = _cleaner.ComputePlayheadFreeComposite(frames, bg);

        var meanAbsError = ComputeMeanAbsDiff(groundTruth, cleaned);
        Assert.True(meanAbsError < 1.0, $"Expected dark-mode measure highlight to be erased despite 62.5% dwell, got error {meanAbsError:F2}");
    }

    private static double ComputeMeanAbsDiff(BgrImage a, BgrImage b)
    {
        Assert.Equal(a.Width, b.Width);
        Assert.Equal(a.Height, b.Height);

        long total = 0;
        for (var i = 0; i < a.Pixels.Length; i++)
            total += Math.Abs(a.Pixels[i] - b.Pixels[i]);

        return (double)total / a.Pixels.Length;
    }
}
