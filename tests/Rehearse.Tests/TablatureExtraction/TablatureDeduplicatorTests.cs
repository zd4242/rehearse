using Rehearse.Services.TablatureExtraction;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Tests.TablatureExtraction;

public class TablatureDeduplicatorTests
{
    private readonly StaffCombRegionDetector _detector = new();
    private readonly TemporalPlayheadCleaner _cleaner;
    private readonly TablatureDeduplicator _deduplicator = new();

    public TablatureDeduplicatorTests()
    {
        _cleaner = new TemporalPlayheadCleaner(_detector);
    }

    [Fact]
    public void Deduplicate_LinesDifferingInSingleMeasure_AreNotMerged()
    {
        var lines = BuildCleanedLines([
            SyntheticTabFrameBuilder.PatternA,
            SyntheticTabFrameBuilder.PatternAWithOneChangedDigit,
            SyntheticTabFrameBuilder.PatternB,
            SyntheticTabFrameBuilder.PatternC
        ]);

        var results = _deduplicator.Deduplicate(lines);

        Assert.Equal(4, results.Count);
        Assert.NotEqual(results[0].MatchGroupId, results[1].MatchGroupId);
        Assert.All(results, r =>
        {
            Assert.Equal(DuplicateClassification.Unique, r.Classification);
            Assert.True(r.DefaultIncluded);
        });
    }

    [Fact]
    public void Deduplicate_NormalSpeedFollowedBySlowVersionBlock_UnchecksRepeatedBlock()
    {
        // Normal playthrough: A, B, C, D followed by Slow Version playthrough: A, B, C, D
        var lines = BuildCleanedLines([
            SyntheticTabFrameBuilder.PatternA,
            SyntheticTabFrameBuilder.PatternB,
            SyntheticTabFrameBuilder.PatternC,
            SyntheticTabFrameBuilder.PatternD,
            SyntheticTabFrameBuilder.PatternA,
            SyntheticTabFrameBuilder.PatternB,
            SyntheticTabFrameBuilder.PatternC,
            SyntheticTabFrameBuilder.PatternD
        ]);

        var results = _deduplicator.Deduplicate(lines);

        Assert.Equal(8, results.Count);

        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(DuplicateClassification.Unique, results[i].Classification);
            Assert.True(results[i].DefaultIncluded);
        }

        for (var i = 4; i < 8; i++)
        {
            Assert.Equal(DuplicateClassification.DuplicateRepeatedBlock, results[i].Classification);
            Assert.False(results[i].DefaultIncluded);
            Assert.Equal(i - 4, results[i].MatchesLineIndex);
        }
    }

    [Fact]
    public void Deduplicate_IsolatedMusicalRepeat_KeptIncludedWithBadge()
    {
        // Verse 1 (A) -> Chorus 1 (B) -> Verse 2 (C) -> Chorus 2 (B) -> Outro (D)
        var lines = BuildCleanedLines([
            SyntheticTabFrameBuilder.PatternA,
            SyntheticTabFrameBuilder.PatternB,
            SyntheticTabFrameBuilder.PatternC,
            SyntheticTabFrameBuilder.PatternB,
            SyntheticTabFrameBuilder.PatternD
        ]);

        var results = _deduplicator.Deduplicate(lines);

        Assert.Equal(DuplicateClassification.Unique, results[0].Classification);
        Assert.Equal(DuplicateClassification.Unique, results[1].Classification);
        Assert.Equal(DuplicateClassification.Unique, results[2].Classification);
        Assert.Equal(DuplicateClassification.MusicalRepeat, results[3].Classification);
        Assert.True(results[3].DefaultIncluded);
        Assert.Equal(1, results[3].MatchesLineIndex);
        Assert.Equal(DuplicateClassification.Unique, results[4].Classification);
    }

    [Fact]
    public void Deduplicate_ConsecutiveIdenticalLine_UncheckedAsConsecutiveDuplicate()
    {
        var lines = BuildCleanedLines([
            SyntheticTabFrameBuilder.PatternA,
            SyntheticTabFrameBuilder.PatternA,
            SyntheticTabFrameBuilder.PatternB
        ]);

        var results = _deduplicator.Deduplicate(lines);

        Assert.Equal(DuplicateClassification.Unique, results[0].Classification);
        Assert.Equal(DuplicateClassification.DuplicateConsecutive, results[1].Classification);
        Assert.False(results[1].DefaultIncluded);
        Assert.Equal(0, results[1].MatchesLineIndex);
        Assert.Equal(DuplicateClassification.Unique, results[2].Classification);
    }

    [Fact]
    public void Deduplicate_TemporarilyOccludedLineFollowedByCleanLine_AutoUnchecksOccludedCopy()
    {
        var crop = new ImageRect(40, 368, 720, 114);
        var cleanLineA = SyntheticTabFrameBuilder
            .RenderTutorialFrame(800, 540, false, SyntheticTabFrameBuilder.PatternA, includeFretboardDistractor: false, includeStandardNotation: false)
            .Crop(crop);
        var cleanLineB = SyntheticTabFrameBuilder
            .RenderTutorialFrame(800, 540, false, SyntheticTabFrameBuilder.PatternB, includeFretboardDistractor: false, includeStandardNotation: false)
            .Crop(crop);

        // Paint a red-bordered white overlay box over the right 35% of Line A (simulating a finger-notation popup).
        var occludedPixels = (byte[])cleanLineA.Pixels.Clone();
        var overlayStartX = (int)(cleanLineA.Width * 0.65);
        for (var y = 0; y < cleanLineA.Height; y++)
        {
            for (var x = overlayStartX; x < cleanLineA.Width; x++)
            {
                var idx = (y * cleanLineA.Width + x) * 3;
                var isBorder = x < overlayStartX + 3 || y < 3 || y >= cleanLineA.Height - 3;
                occludedPixels[idx] = isBorder ? (byte)20 : (byte)250;
                occludedPixels[idx + 1] = isBorder ? (byte)20 : (byte)250;
                occludedPixels[idx + 2] = isBorder ? (byte)230 : (byte)250;
            }
        }

        var occludedLineA = new BgrImage(cleanLineA.Width, cleanLineA.Height, occludedPixels);
        var segments = new List<ExtractedLineSegment>
        {
            new(0, 0, 5, 0, 5, [occludedLineA]),
            new(0, 5, 15, 5, 15, [cleanLineA]),
            new(0, 15, 25, 15, 25, [cleanLineB])
        };

        var cleaned = _cleaner.CleanSegments(segments);
        var results = _deduplicator.Deduplicate(cleaned);

        Assert.Equal(DuplicateClassification.DuplicateOccluded, results[0].Classification);
        Assert.False(results[0].DefaultIncluded);
        Assert.Equal(1, results[0].MatchesLineIndex);

        Assert.Equal(DuplicateClassification.Unique, results[1].Classification);
        Assert.True(results[1].DefaultIncluded);

        Assert.Equal(DuplicateClassification.Unique, results[2].Classification);
        Assert.True(results[2].DefaultIncluded);
    }

    [Fact]
    public void Deduplicate_ShortFinalLineWithDifferentNotes_IsNotMarkedOccluded()
    {
        var crop = new ImageRect(40, 368, 720, 114);
        var lineA = SyntheticTabFrameBuilder
            .RenderTutorialFrame(800, 540, false, SyntheticTabFrameBuilder.PatternA, includeFretboardDistractor: false, includeStandardNotation: false)
            .Crop(crop);
        var lineB = SyntheticTabFrameBuilder
            .RenderTutorialFrame(800, 540, false, SyntheticTabFrameBuilder.PatternB, includeFretboardDistractor: false, includeStandardNotation: false)
            .Crop(crop);

        // Blank the right 35% of lineB to simulate a shorter 2-measure final line with different notes.
        var shortFinalPixels = (byte[])lineB.Pixels.Clone();
        var cutX = (int)(lineB.Width * 0.65);
        for (var y = 0; y < lineB.Height; y++)
        {
            for (var x = cutX; x < lineB.Width; x++)
            {
                var idx = (y * lineB.Width + x) * 3;
                shortFinalPixels[idx] = 250;
                shortFinalPixels[idx + 1] = 250;
                shortFinalPixels[idx + 2] = 250;
            }
        }

        var shortFinal = new BgrImage(lineB.Width, lineB.Height, shortFinalPixels);
        var segments = new List<ExtractedLineSegment>
        {
            new(0, 0, 10, 0, 10, [lineA]),
            new(0, 10, 18, 10, 18, [shortFinal])
        };

        var cleaned = _cleaner.CleanSegments(segments);
        var results = _deduplicator.Deduplicate(cleaned);

        Assert.Equal(DuplicateClassification.Unique, results[0].Classification);
        Assert.Equal(DuplicateClassification.Unique, results[1].Classification);
        Assert.True(results[1].DefaultIncluded);
    }

    [Fact]
    public void ClassifySequenceRepeats_MultiLineReturningChorusSeparatedByUniqueLines_StaysMusicalRepeat()
    {
        // Mirrors a real song where a 4-line theme (groups 4,5,6,7) returns later after unique lines 8..13.
        int[] groupIds = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 4, 5, 6, 7, 14];

        var classifications = TablatureDeduplicator.ClassifySequenceRepeats(groupIds, groupIds.Length);

        for (var i = 14; i <= 17; i++)
            Assert.Equal(DuplicateClassification.MusicalRepeat, classifications[i]);

        Assert.Equal(DuplicateClassification.Unique, classifications[18]);
    }

    [Fact]
    public void ClassifySequenceRepeats_FullPlaythroughRepeatAfterBreak_MarkedRepeatedBlock()
    {
        // Full 6-line normal playthrough + 1 transition line + full 6-line slow playthrough.
        int[] groupIds = [0, 1, 2, 3, 4, 5, 6, 0, 1, 2, 3, 4, 5];

        var classifications = TablatureDeduplicator.ClassifySequenceRepeats(groupIds, groupIds.Length);

        for (var i = 7; i <= 12; i++)
            Assert.Equal(DuplicateClassification.DuplicateRepeatedBlock, classifications[i]);
    }

    private IReadOnlyList<CleanedTabLine> BuildCleanedLines(IReadOnlyList<IReadOnlyList<SyntheticTabFrameBuilder.FretNote>> patterns)
    {
        var crop = new ImageRect(40, 368, 720, 114);
        var segments = new List<ExtractedLineSegment>();

        for (var i = 0; i < patterns.Count; i++)
        {
            var img = SyntheticTabFrameBuilder
                .RenderTutorialFrame(800, 540, darkMode: false, patterns[i], includeFretboardDistractor: false, includeStandardNotation: false)
                .Crop(crop);

            segments.Add(new ExtractedLineSegment(
                SlotIndex: 0,
                StartSeconds: i * 10.0,
                EndSeconds: (i + 1) * 10.0,
                ActiveStartSeconds: i * 10.0,
                ActiveEndSeconds: (i + 1) * 10.0,
                Frames: [img]));
        }

        return _cleaner.CleanSegments(segments);
    }
}
