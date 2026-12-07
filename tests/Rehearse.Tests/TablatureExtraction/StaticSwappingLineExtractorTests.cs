using Rehearse.Services.TablatureExtraction;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Tests.TablatureExtraction;

public class StaticSwappingLineExtractorTests
{
    private readonly StaffCombRegionDetector _detector = new();
    private readonly StaticSwappingLineExtractor _extractor;

    public StaticSwappingLineExtractorTests()
    {
        _extractor = new StaticSwappingLineExtractor(_detector);
    }

    [Fact]
    public async Task ExtractSegmentsAsync_LightModeMovingPlayhead_GroupsSameLineAndSplitsOnChange()
    {
        var crop = new ImageRect(40, 368, 720, 114);
        var frames = new List<VideoFrame>
        {
            // Line A with playhead sweeping across 4 positions
            new(0.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, false, SyntheticTabFrameBuilder.PatternA, includeFretboardDistractor: false, includeStandardNotation: false, verticalPlayheadXRatio: 0.15)),
            new(1.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, false, SyntheticTabFrameBuilder.PatternA, includeFretboardDistractor: false, includeStandardNotation: false, verticalPlayheadXRatio: 0.40)),
            new(2.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, false, SyntheticTabFrameBuilder.PatternA, includeFretboardDistractor: false, includeStandardNotation: false, verticalPlayheadXRatio: 0.65)),
            new(3.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, false, SyntheticTabFrameBuilder.PatternA, includeFretboardDistractor: false, includeStandardNotation: false, verticalPlayheadXRatio: 0.85)),
            // Single glitch/transition frame (Pattern C) that should be debounced out
            new(3.5, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, false, SyntheticTabFrameBuilder.PatternC, includeFretboardDistractor: false, includeStandardNotation: false)),
            // Line B with playhead sweeping across 3 positions
            new(4.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, false, SyntheticTabFrameBuilder.PatternB, includeFretboardDistractor: false, includeStandardNotation: false, verticalPlayheadXRatio: 0.20)),
            new(5.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, false, SyntheticTabFrameBuilder.PatternB, includeFretboardDistractor: false, includeStandardNotation: false, verticalPlayheadXRatio: 0.55)),
            new(6.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, false, SyntheticTabFrameBuilder.PatternB, includeFretboardDistractor: false, includeStandardNotation: false, verticalPlayheadXRatio: 0.85))
        };

        var segments = await _extractor.ExtractSegmentsAsync(ToAsyncEnumerable(frames), [crop]);

        Assert.Equal(2, segments.Count);
        Assert.Equal(0.0, segments[0].StartSeconds);
        Assert.Equal(3.0, segments[0].EndSeconds);
        Assert.Equal(4, segments[0].Frames.Count);

        Assert.Equal(4.0, segments[1].StartSeconds);
        Assert.Equal(6.0, segments[1].EndSeconds);
        Assert.Equal(3, segments[1].Frames.Count);
    }

    [Fact]
    public async Task ExtractSegmentsAsync_DarkModeMeasureBoxAndNonTabInterlude_SegmentsCleanly()
    {
        var crop = new ImageRect(40, 368, 720, 114);
        var frames = new List<VideoFrame>
        {
            new(0.0, SyntheticTabFrameBuilder.RenderNonTabFrame(800, 540, seed: 10)),
            new(1.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, true, SyntheticTabFrameBuilder.PatternA, includeFretboardDistractor: false, includeStandardNotation: false, highlightedMeasureIndex: 0)),
            new(2.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, true, SyntheticTabFrameBuilder.PatternA, includeFretboardDistractor: false, includeStandardNotation: false, highlightedMeasureIndex: 1)),
            new(3.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, true, SyntheticTabFrameBuilder.PatternA, includeFretboardDistractor: false, includeStandardNotation: false, highlightedMeasureIndex: 2)),
            new(4.0, SyntheticTabFrameBuilder.RenderNonTabFrame(800, 540, seed: 20)),
            new(5.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, true, SyntheticTabFrameBuilder.PatternB, includeFretboardDistractor: false, includeStandardNotation: false, highlightedMeasureIndex: 0)),
            new(6.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, true, SyntheticTabFrameBuilder.PatternB, includeFretboardDistractor: false, includeStandardNotation: false, highlightedMeasureIndex: 2))
        };

        var segments = await _extractor.ExtractSegmentsAsync(ToAsyncEnumerable(frames), [crop]);

        Assert.Equal(2, segments.Count);
        Assert.Equal(1.0, segments[0].StartSeconds);
        Assert.Equal(3.0, segments[0].EndSeconds);
        Assert.Equal(5.0, segments[1].StartSeconds);
        Assert.Equal(6.0, segments[1].EndSeconds);
    }

    [Fact]
    public async Task ExtractSegmentsAsync_DualAlternatingSlots_OrdersByPlayheadActivity()
    {
        var topSlot = new ImageRect(40, 48, 720, 114);
        var bottomSlot = new ImageRect(40, 208, 720, 114);

        var frames = new List<VideoFrame>
        {
            // Top slot plays PatternA while bottom slot pre-loads PatternB
            new(0.0, SyntheticTabFrameBuilder.RenderDualAlternatingFrame(800, 380, false, SyntheticTabFrameBuilder.PatternA, SyntheticTabFrameBuilder.PatternB, topPlayheadRatio: 0.2)),
            new(1.0, SyntheticTabFrameBuilder.RenderDualAlternatingFrame(800, 380, false, SyntheticTabFrameBuilder.PatternA, SyntheticTabFrameBuilder.PatternB, topPlayheadRatio: 0.5)),
            new(2.0, SyntheticTabFrameBuilder.RenderDualAlternatingFrame(800, 380, false, SyntheticTabFrameBuilder.PatternA, SyntheticTabFrameBuilder.PatternB, topPlayheadRatio: 0.8)),
            // Now bottom slot plays PatternB while top slot swaps to PatternC
            new(3.0, SyntheticTabFrameBuilder.RenderDualAlternatingFrame(800, 380, false, SyntheticTabFrameBuilder.PatternC, SyntheticTabFrameBuilder.PatternB, bottomPlayheadRatio: 0.2)),
            new(4.0, SyntheticTabFrameBuilder.RenderDualAlternatingFrame(800, 380, false, SyntheticTabFrameBuilder.PatternC, SyntheticTabFrameBuilder.PatternB, bottomPlayheadRatio: 0.6)),
            new(5.0, SyntheticTabFrameBuilder.RenderDualAlternatingFrame(800, 380, false, SyntheticTabFrameBuilder.PatternC, SyntheticTabFrameBuilder.PatternB, bottomPlayheadRatio: 0.85)),
            // Now top slot plays PatternC
            new(6.0, SyntheticTabFrameBuilder.RenderDualAlternatingFrame(800, 380, false, SyntheticTabFrameBuilder.PatternC, SyntheticTabFrameBuilder.PatternD, topPlayheadRatio: 0.3)),
            new(7.0, SyntheticTabFrameBuilder.RenderDualAlternatingFrame(800, 380, false, SyntheticTabFrameBuilder.PatternC, SyntheticTabFrameBuilder.PatternD, topPlayheadRatio: 0.7))
        };

        var segments = await _extractor.ExtractSegmentsAsync(ToAsyncEnumerable(frames), [topSlot, bottomSlot]);

        // Expected chronological playback order: Slot 0 (PatternA) -> Slot 1 (PatternB) -> Slot 0 (PatternC) -> Slot 1 (PatternD)
        Assert.Equal(4, segments.Count);
        Assert.Equal(0, segments[0].SlotIndex);
        Assert.Equal(1, segments[1].SlotIndex);
        Assert.Equal(0, segments[2].SlotIndex);
        Assert.Equal(1, segments[3].SlotIndex);
    }

    [Fact]
    public async Task ExtractSegmentsAsync_SameRhythmDifferentFrets_SplitsIntoDistinctSegments()
    {
        // Reproduces consecutive lines with identical beat/chord positions (e.g. waltz systems)
        // that differ in fret digits: must split into 2 segments rather than merging into 1.
        var crop = new ImageRect(40, 368, 720, 114);
        var frames = new List<VideoFrame>
        {
            new(0.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, false, SyntheticTabFrameBuilder.PatternA, includeFretboardDistractor: false, includeStandardNotation: false, verticalPlayheadXRatio: 0.2)),
            new(1.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, false, SyntheticTabFrameBuilder.PatternA, includeFretboardDistractor: false, includeStandardNotation: false, verticalPlayheadXRatio: 0.6)),
            new(2.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, false, SyntheticTabFrameBuilder.PatternAWithOneChangedDigit, includeFretboardDistractor: false, includeStandardNotation: false, verticalPlayheadXRatio: 0.2)),
            new(3.0, SyntheticTabFrameBuilder.RenderTutorialFrame(800, 540, false, SyntheticTabFrameBuilder.PatternAWithOneChangedDigit, includeFretboardDistractor: false, includeStandardNotation: false, verticalPlayheadXRatio: 0.6))
        };

        var segments = await _extractor.ExtractSegmentsAsync(ToAsyncEnumerable(frames), [crop]);

        Assert.Equal(2, segments.Count);
        Assert.Equal(0.0, segments[0].StartSeconds);
        Assert.Equal(2.0, segments[1].StartSeconds);
    }

    private static async IAsyncEnumerable<VideoFrame> ToAsyncEnumerable(IEnumerable<VideoFrame> items)
    {
        foreach (var item in items)
        {
            yield return item;
            await Task.Yield();
        }
    }
}
