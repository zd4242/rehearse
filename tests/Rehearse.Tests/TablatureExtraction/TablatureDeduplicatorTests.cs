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
