using Avalonia;
using Rehearse.Features.Shared.MediaControls.Timeline;
using Rehearse.Models;

namespace Rehearse.Tests;

public class TimelineSectionLayoutTests
{
    private static LoopSection MakeSection(string name, double startSec, double endSec) => new()
    {
        Name = name,
        StartTime = TimeSpan.FromSeconds(startSec),
        EndTime = TimeSpan.FromSeconds(endSec),
    };

    [Fact]
    public void NonOverlappingSectionsShareSingleLane()
    {
        var sections = new List<LoopSection>
        {
            MakeSection("Intro", 0, 15),
            MakeSection("Verse", 20, 45),
            MakeSection("Chorus", 45, 75),
        };

        var (lanes, laneCount) = TimelineSectionLayout.AssignLanes(sections);

        Assert.Equal(1, laneCount);
        Assert.All(sections, s => Assert.Equal(0, lanes[s]));
    }

    [Fact]
    public void NestedOverlapAnchorsLongerSectionOnLaneZero()
    {
        var fullSolo = MakeSection("Full Solo", 60, 120);
        var fastLick = MakeSection("Fast Lick", 60, 80);

        // Pass shorter section first to ensure sorting puts longer enclosing section on Lane 0.
        var (lanes, laneCount) = TimelineSectionLayout.AssignLanes([fastLick, fullSolo]);

        Assert.Equal(2, laneCount);
        Assert.Equal(0, lanes[fullSolo]);
        Assert.Equal(1, lanes[fastLick]);
    }

    [Fact]
    public void PartialOverlapPacksIntoTwoLanesAndReusesLaneAfterEnd()
    {
        var a = MakeSection("A", 10, 30);
        var b = MakeSection("B", 20, 40);
        var c = MakeSection("C", 35, 55);

        var (lanes, laneCount) = TimelineSectionLayout.AssignLanes([a, b, c]);

        Assert.Equal(2, laneCount);
        Assert.Equal(0, lanes[a]);
        Assert.Equal(1, lanes[b]);
        Assert.Equal(0, lanes[c]);
    }

    [Fact]
    public void SimultaneousOverlapsCapAtMaxLanes()
    {
        var sections = new List<LoopSection>
        {
            MakeSection("S1", 10, 50),
            MakeSection("S2", 12, 48),
            MakeSection("S3", 14, 46),
            MakeSection("S4", 16, 44),
        };

        var (lanes, laneCount) = TimelineSectionLayout.AssignLanes(sections);

        Assert.Equal(TimelineSectionLayout.MaxLanes, laneCount);
        Assert.All(sections, s => Assert.InRange(lanes[s], 0, TimelineSectionLayout.MaxLanes - 1));
    }

    [Fact]
    public void TouchingSegmentsReceiveDividerGap()
    {
        var a = MakeSection("A", 0, 50);
        var b = MakeSection("B", 50, 100);
        var (lanes, laneCount) = TimelineSectionLayout.AssignLanes([a, b]);
        var projection = new TimelineProjection(0, 1000, 0, 100);
        var metrics = TimelineSectionLayout.ComputeTrackMetrics(laneCount, 30, hoverT: 1.0);

        var placements = TimelineSectionLayout.ComputePlacements([a, b], lanes, metrics, projection);

        Assert.Equal(2, placements.Count);
        var first = placements.Single(p => ReferenceEquals(p.Section, a));
        var second = placements.Single(p => ReferenceEquals(p.Section, b));
        Assert.Equal(TimelineSectionLayout.AdjacentGapPx, second.X0 - first.X1, precision: 3);
    }

    [Fact]
    public void HitTestResolvesSpecificOverlappingLane()
    {
        var outer = MakeSection("Outer", 10, 90);
        var inner = MakeSection("Inner", 30, 60);
        var (lanes, laneCount) = TimelineSectionLayout.AssignLanes([outer, inner]);
        var projection = new TimelineProjection(0, 1000, 0, 100);
        var metrics = TimelineSectionLayout.ComputeTrackMetrics(laneCount, 30, hoverT: 1.0);

        var placements = TimelineSectionLayout.ComputePlacements([outer, inner], lanes, metrics, projection);
        var lane0 = placements.Single(p => ReferenceEquals(p.Section, outer));
        var lane1 = placements.Single(p => ReferenceEquals(p.Section, inner));

        var hit0 = TimelineSectionLayout.HitTestSection(placements, new Point(450, lane0.Top + lane0.Height / 2));
        var hit1 = TimelineSectionLayout.HitTestSection(placements, new Point(450, lane1.Top + lane1.Height / 2));

        Assert.Same(outer, hit0);
        Assert.Same(inner, hit1);
    }

    [Fact]
    public void TrackMetricsExpandSmoothlyFromRestToHover()
    {
        var resting = TimelineSectionLayout.ComputeTrackMetrics(1, 30, hoverT: 0.0);
        var hovered = TimelineSectionLayout.ComputeTrackMetrics(1, 30, hoverT: 1.0);

        Assert.True(hovered.TrackHeight > resting.TrackHeight);
        Assert.Equal(30.0, resting.TrackTop + resting.TrackHeight / 2.0, precision: 5);
        Assert.Equal(30.0, hovered.TrackTop + hovered.TrackHeight / 2.0, precision: 5);
    }

    [Fact]
    public void MultiLaneTrackMetricsMaintainDistinctLaneHeightsAndGaps()
    {
        for (int lanes = 2; lanes <= TimelineSectionLayout.MaxLanes; lanes++)
        {
            var resting = TimelineSectionLayout.ComputeTrackMetrics(lanes, 40, hoverT: 0.0);
            var hovered = TimelineSectionLayout.ComputeTrackMetrics(lanes, 40, hoverT: 1.0);

            Assert.True(resting.LaneHeight >= 6.0);
            Assert.True(resting.LaneGap >= 2.5);
            Assert.True(hovered.LaneHeight > resting.LaneHeight);
            Assert.True(hovered.LaneGap > resting.LaneGap);
        }
    }

    [Fact]
    public void NonOverlappingGroupBracketsShareRowZero()
    {
        var g1 = new LoopSectionGroup
        {
            Name = "Verse",
            Sections = [MakeSection("V1", 10, 20), MakeSection("V2", 20, 30)]
        };
        var g2 = new LoopSectionGroup
        {
            Name = "Chorus",
            Sections = [MakeSection("C1", 30, 50)]
        };

        var (placements, rowCount) = TimelineSectionLayout.AssignGroupRows([g1, g2]);

        Assert.Equal(1, rowCount);
        Assert.Equal(2, placements.Count);
        Assert.All(placements, p => Assert.Equal(0, p.Row));
    }

    [Fact]
    public void OverlappingGroupBracketsStackIntoSeparateRowsAndSkipEmptyGroups()
    {
        var g1 = new LoopSectionGroup
        {
            Name = "Group A",
            Sections = [MakeSection("A1", 10, 40)]
        };
        var g2 = new LoopSectionGroup
        {
            Name = "Group B",
            Sections = [MakeSection("B1", 25, 60)]
        };
        var g3 = new LoopSectionGroup
        {
            Name = "Group C",
            Sections = [MakeSection("C1", 45, 70)]
        };
        var empty = new LoopSectionGroup { Name = "Empty" };

        var (placements, rowCount) = TimelineSectionLayout.AssignGroupRows([g2, empty, g1, g3]);

        Assert.Equal(2, rowCount);
        Assert.Equal(3, placements.Count);
        Assert.Equal(0, placements.Single(p => ReferenceEquals(p.Group, g1)).Row);
        Assert.Equal(1, placements.Single(p => ReferenceEquals(p.Group, g2)).Row);
        Assert.Equal(0, placements.Single(p => ReferenceEquals(p.Group, g3)).Row);
    }
}
