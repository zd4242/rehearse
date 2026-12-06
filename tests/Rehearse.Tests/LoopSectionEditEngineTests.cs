using Rehearse.Features.Shared;
using Rehearse.Models;

namespace Rehearse.Tests;

public class LoopSectionEditEngineTests
{
    private static readonly TimeSpan _minDur = LoopSection.MinDuration;

    private static LoopSection MakeSection(string name, double startSec, double endSec) => new()
    {
        Name = name,
        StartTime = TimeSpan.FromSeconds(startSec),
        EndTime = TimeSpan.FromSeconds(endSec),
    };

    [Fact]
    public void RippleEndLengtheningShiftsAllSubsequentSectionsAndPreservesGaps()
    {
        var s1 = MakeSection("S1", 0, 10);
        var s2 = MakeSection("S2", 10, 20);
        var s3 = MakeSection("S3", 25, 35); // intentional 5s gap after S2
        var snap = LoopSectionEditEngine.CaptureSnapshot([s1, s2, s3]);

        var result = LoopSectionEditEngine.ComputeRippleEnd(
            snap, s1, TimeSpan.FromSeconds(13), TimeSpan.FromSeconds(60), _minDur);
        LoopSectionEditEngine.ApplyResultTimes(result);

        Assert.Empty(result.OverflowSections);
        Assert.Equal(TimeSpan.FromSeconds(0), s1.StartTime);
        Assert.Equal(TimeSpan.FromSeconds(13), s1.EndTime);
        Assert.Equal(TimeSpan.FromSeconds(13), s2.StartTime);
        Assert.Equal(TimeSpan.FromSeconds(23), s2.EndTime);
        Assert.Equal(TimeSpan.FromSeconds(28), s3.StartTime);
        Assert.Equal(TimeSpan.FromSeconds(38), s3.EndTime);
    }

    [Fact]
    public void RippleEndPastDurationClipsAndReportsOverflowAndRestoresOnDragBack()
    {
        var s1 = MakeSection("S1", 0, 10);
        var s2 = MakeSection("S2", 10, 20);
        var s3 = MakeSection("S3", 20, 30);
        var dur = TimeSpan.FromSeconds(30);
        var snap = LoopSectionEditEngine.CaptureSnapshot([s1, s2, s3]);

        // Drag S1 end +12s -> S2 clips at 30s (22..30), S3 overflows completely past 30s.
        var pushed = LoopSectionEditEngine.ComputeRippleEnd(snap, s1, TimeSpan.FromSeconds(22), dur, _minDur);
        LoopSectionEditEngine.ApplyResultTimes(pushed);

        Assert.Single(pushed.OverflowSections);
        Assert.Same(s3, pushed.OverflowSections[0]);
        Assert.Equal(TimeSpan.FromSeconds(22), s2.StartTime);
        Assert.Equal(TimeSpan.FromSeconds(30), s2.EndTime);

        // Dragging back left during the same drag restores S3 from the original snapshot.
        var pulledBack = LoopSectionEditEngine.ComputeRippleEnd(snap, s1, TimeSpan.FromSeconds(10), dur, _minDur);
        LoopSectionEditEngine.ApplyResultTimes(pulledBack);

        Assert.Empty(pulledBack.OverflowSections);
        Assert.Equal(TimeSpan.FromSeconds(20), s3.StartTime);
        Assert.Equal(TimeSpan.FromSeconds(30), s3.EndTime);
    }

    [Fact]
    public void RippleStartShiftsAncestorsWhenHeadroomExistsThenRollsSharedSeamAtZero()
    {
        var s1 = MakeSection("S1", 5, 15);
        var s2 = MakeSection("S2", 15, 25);
        var s3 = MakeSection("S3", 25, 35);
        var dur = TimeSpan.FromSeconds(60);
        var snap = LoopSectionEditEngine.CaptureSnapshot([s1, s2, s3]);

        // Moving S2 start left by 3s uses S1's 5s headroom, preserving S1's 10s length.
        var withinHeadroom = LoopSectionEditEngine.ComputeRippleStart(snap, s2, TimeSpan.FromSeconds(12), dur, _minDur);
        LoopSectionEditEngine.ApplyResultTimes(withinHeadroom);
        Assert.Equal(TimeSpan.FromSeconds(2), s1.StartTime);
        Assert.Equal(TimeSpan.FromSeconds(12), s1.EndTime);
        Assert.Equal(TimeSpan.FromSeconds(12), s2.StartTime);
        Assert.Equal(TimeSpan.FromSeconds(25), s2.EndTime);

        // Moving S2 start left by 8s exceeds 5s headroom -> S1 anchors at 0:00 and rolls seam to 7s.
        var pastZero = LoopSectionEditEngine.ComputeRippleStart(snap, s2, TimeSpan.FromSeconds(7), dur, _minDur);
        LoopSectionEditEngine.ApplyResultTimes(pastZero);
        Assert.Equal(TimeSpan.Zero, s1.StartTime);
        Assert.Equal(TimeSpan.FromSeconds(7), s1.EndTime);
        Assert.Equal(TimeSpan.FromSeconds(7), s2.StartTime);
        Assert.Equal(TimeSpan.FromSeconds(25), s2.EndTime);
        // S3 remains untouched.
        Assert.Equal(TimeSpan.FromSeconds(25), s3.StartTime);
        Assert.Equal(TimeSpan.FromSeconds(35), s3.EndTime);
    }

    [Fact]
    public void RollingSeamAdjustsOnlyAdjacentPair()
    {
        var s1 = MakeSection("S1", 0, 10);
        var s2 = MakeSection("S2", 10, 20);
        var s3 = MakeSection("S3", 20, 30);
        var snap = LoopSectionEditEngine.CaptureSnapshot([s1, s2, s3]);

        var result = LoopSectionEditEngine.ComputeRollingSeam(
            snap, s1, BoundaryEdge.End, TimeSpan.FromSeconds(14), TimeSpan.FromSeconds(60), _minDur);
        LoopSectionEditEngine.ApplyResultTimes(result);

        Assert.Equal(TimeSpan.FromSeconds(14), s1.EndTime);
        Assert.Equal(TimeSpan.FromSeconds(14), s2.StartTime);
        Assert.Equal(TimeSpan.FromSeconds(20), s2.EndTime);
        Assert.Equal(TimeSpan.FromSeconds(20), s3.StartTime);
    }

    [Fact]
    public void GenerateSectionsTilesCleanlyAndAbsorbsTinyTrailingSliver()
    {
        // 24.2s with 8s chunks -> 0..8, 8..16, 16..24.2 (0.2s sliver < 0.5s MinDuration absorbed).
        var sections = LoopSectionEditEngine.GenerateSections(
            TimeSpan.Zero,
            TimeSpan.FromSeconds(24.2),
            TimeSpan.FromSeconds(8),
            _minDur);

        Assert.Equal(3, sections.Count);
        Assert.Equal(TimeSpan.FromSeconds(0), sections[0].StartTime);
        Assert.Equal(TimeSpan.FromSeconds(8), sections[0].EndTime);
        Assert.Equal(TimeSpan.FromSeconds(16), sections[2].StartTime);
        Assert.Equal(TimeSpan.FromSeconds(24.2), sections[2].EndTime);
    }

    [Fact]
    public void InsertGapSlidesFollowingOrPrecedingSectionsCleanly()
    {
        var s1 = MakeSection("S1", 5, 15);
        var s2 = MakeSection("S2", 15, 25);
        var s3 = MakeSection("S3", 25, 35);
        var dur = TimeSpan.FromSeconds(60);
        var snap = LoopSectionEditEngine.CaptureSnapshot([s1, s2, s3]);

        var fwd = LoopSectionEditEngine.ComputeInsertGap(
            snap, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(4), GapDirection.PushFollowingForward, dur, _minDur);
        LoopSectionEditEngine.ApplyResultTimes(fwd);

        Assert.Equal(TimeSpan.FromSeconds(5), s1.StartTime);
        Assert.Equal(TimeSpan.FromSeconds(15), s1.EndTime);
        Assert.Equal(TimeSpan.FromSeconds(19), s2.StartTime);
        Assert.Equal(TimeSpan.FromSeconds(29), s2.EndTime);
        Assert.Equal(TimeSpan.FromSeconds(29), s3.StartTime);
        Assert.Equal(TimeSpan.FromSeconds(39), s3.EndTime);

        var snap2 = LoopSectionEditEngine.CaptureSnapshot([s1, s2, s3]);
        var bwd = LoopSectionEditEngine.ComputeInsertGap(
            snap2, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(3), GapDirection.PushPrecedingBackward, dur, _minDur);
        LoopSectionEditEngine.ApplyResultTimes(bwd);

        Assert.Equal(TimeSpan.FromSeconds(2), s1.StartTime);
        Assert.Equal(TimeSpan.FromSeconds(12), s1.EndTime);
        Assert.Equal(TimeSpan.FromSeconds(19), s2.StartTime);
    }

    [Fact]
    public void SplitAndMergeProduceExactContiguousBoundaries()
    {
        var s1 = MakeSection("Verse", 10, 30);
        var right = LoopSectionEditEngine.SplitSection(s1, TimeSpan.FromSeconds(18), _minDur, "Verse 2");

        Assert.NotNull(right);
        Assert.Equal(TimeSpan.FromSeconds(10), s1.StartTime);
        Assert.Equal(TimeSpan.FromSeconds(18), s1.EndTime);
        Assert.Equal(TimeSpan.FromSeconds(18), right!.StartTime);
        Assert.Equal(TimeSpan.FromSeconds(30), right.EndTime);

        var merged = LoopSectionEditEngine.ComputeMergedSpan([s1, right]);
        Assert.True(merged.HasValue);
        Assert.Equal(TimeSpan.FromSeconds(10), merged!.Value.Start);
        Assert.Equal(TimeSpan.FromSeconds(30), merged.Value.End);
    }
}
