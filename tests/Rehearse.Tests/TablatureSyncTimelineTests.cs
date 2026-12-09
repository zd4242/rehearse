using Rehearse.Features.SongDetail.Tabs.TablatureDisplay;
using Rehearse.Models;

namespace Rehearse.Tests;

public class TablatureSyncTimelineTests
{
    [Fact]
    public void ResolveAt_FindsActiveAndNextSegmentsAcrossPages_AndRespectsPageReordering()
    {
        var page1Id = Guid.NewGuid();
        var page2Id = Guid.NewGuid();

        var metadata = new TablatureExtractionMetadata(
            SourceVideoMediaId: Guid.NewGuid(),
            SourceYouTubeUrl: null,
            Pages:
            [
                new TablaturePageSyncInfo(page1Id,
                [
                    new TablatureLineSyncInfo(0, 10, 0.05, 0.45),
                    new TablatureLineSyncInfo(10, 20, 0.50, 0.90)
                ]),
                new TablaturePageSyncInfo(page2Id,
                [
                    new TablatureLineSyncInfo(20, 30, 0.05, 0.45)
                ])
            ]);

        // Reorder pages so page2 is at display index 0 and page1 is at display index 1.
        var timeline = TablatureSyncTimeline.Build([page2Id, page1Id], metadata);

        var at5 = timeline.ResolveAt(5.0);
        Assert.NotNull(at5);
        Assert.Equal(1, at5!.Active.PageIndex);
        Assert.Equal(0, at5.Active.LineIndex);
        Assert.Equal(0.5, at5.Progress, precision: 3);
        Assert.NotNull(at5.Next);
        Assert.Equal(1, at5.Next!.LineIndex);

        var at25 = timeline.ResolveAt(25.0);
        Assert.NotNull(at25);
        Assert.Equal(0, at25!.Active.PageIndex);
        Assert.Equal(0, at25.Active.LineIndex);
        Assert.Equal(0.5, at25.Progress, precision: 3);
    }

    [Fact]
    public void ResolveAt_SplitsOverlappingLegacyTwoLineAlternatingWindowsCleanly()
    {
        var pageId = Guid.NewGuid();
        // Legacy 2-line alternating extraction: line 1 stays visible until 14s while line 2 appears at 6s.
        var metadata = new TablatureExtractionMetadata(
            SourceVideoMediaId: Guid.NewGuid(),
            SourceYouTubeUrl: null,
            Pages:
            [
                new TablaturePageSyncInfo(pageId,
                [
                    new TablatureLineSyncInfo(0, 14, 0.05, 0.45),
                    new TablatureLineSyncInfo(6, 20, 0.50, 0.90)
                ])
            ]);

        var timeline = TablatureSyncTimeline.Build([pageId], metadata);

        // Overlap [6..14] splits at midpoint 10s.
        var at9 = timeline.ResolveAt(9.0);
        var at11 = timeline.ResolveAt(11.0);

        Assert.NotNull(at9);
        Assert.Equal(0, at9!.Active.LineIndex);
        Assert.Equal(10.0, at9.Active.EffectiveEndSeconds, precision: 3);

        Assert.NotNull(at11);
        Assert.Equal(1, at11!.Active.LineIndex);
        Assert.Equal(10.0, at11.Active.EffectiveStartSeconds, precision: 3);
    }

    [Fact]
    public void ResolveAt_JumpsToDeduplicatedAlternateOccurrencesAndReusesKeyframes()
    {
        var pageId = Guid.NewGuid();
        var keyframes = new List<TablaturePlayheadKeyframe>
        {
            new(0.0, 0.05),
            new(0.5, 0.70),
            new(1.0, 0.95)
        };

        var metadata = new TablatureExtractionMetadata(
            SourceVideoMediaId: Guid.NewGuid(),
            SourceYouTubeUrl: null,
            Pages:
            [
                new TablaturePageSyncInfo(pageId,
                [
                    new TablatureLineSyncInfo(
                        StartSeconds: 10,
                        EndSeconds: 20,
                        NormalizedTopY: 0.1,
                        NormalizedBottomY: 0.3,
                        AlternateOccurrences: [new TablatureTimeRange(60, 70)],
                        ActiveStartSeconds: 10,
                        ActiveEndSeconds: 20,
                        NormalizedLeftX: 0.04,
                        NormalizedRightX: 0.96,
                        PlayheadKeyframes: keyframes)
                ])
            ]);

        var timeline = TablatureSyncTimeline.Build([pageId], metadata);

        var repeat = timeline.ResolveAt(65.0);
        Assert.NotNull(repeat);
        Assert.True(repeat!.Active.IsAlternateOccurrence);
        Assert.Equal(0, repeat.Active.LineIndex);
        Assert.Equal(0.5, repeat.Progress, precision: 3);

        var normX = TablatureSyncTimeline.EvaluatePlayheadNormalizedX(repeat.Progress, repeat.Active.PlayheadKeyframes);
        Assert.Equal(0.70, normX, precision: 3);
    }

    [Fact]
    public void EvaluatePlayheadNormalizedX_FallsBackToLinearWhenKeyframesMissing()
    {
        Assert.Equal(0.0, TablatureSyncTimeline.EvaluatePlayheadNormalizedX(-0.2, null), precision: 4);
        Assert.Equal(0.35, TablatureSyncTimeline.EvaluatePlayheadNormalizedX(0.35, null), precision: 4);
        Assert.Equal(1.0, TablatureSyncTimeline.EvaluatePlayheadNormalizedX(1.4, null), precision: 4);
    }

    [Fact]
    public void HitTestLine_ReturnsPrimaryAndAllAlternateSeekTimestamps()
    {
        var pageId = Guid.NewGuid();
        var metadata = new TablatureExtractionMetadata(
            SourceVideoMediaId: Guid.NewGuid(),
            SourceYouTubeUrl: null,
            Pages:
            [
                new TablaturePageSyncInfo(pageId,
                [
                    new TablatureLineSyncInfo(
                        StartSeconds: 10,
                        EndSeconds: 20,
                        NormalizedTopY: 0.10,
                        NormalizedBottomY: 0.30,
                        AlternateOccurrences: [new TablatureTimeRange(55, 65), new TablatureTimeRange(95, 105)],
                        ActiveStartSeconds: 12,
                        ActiveEndSeconds: 19)
                ])
            ]);

        var timeline = TablatureSyncTimeline.Build([pageId], metadata);
        var hit = timeline.HitTestLine(pageIndex: 0, normalizedY: 0.20);

        Assert.NotNull(hit);
        Assert.Equal(12.0, hit!.PrimarySeekSeconds);
        Assert.Equal([12.0, 55.0, 95.0], hit.AllSeekTimestamps);
    }
}
