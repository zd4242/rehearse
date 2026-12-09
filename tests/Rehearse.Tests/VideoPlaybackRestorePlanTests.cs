using Rehearse.Features.Shared;
using Rehearse.Models;

namespace Rehearse.Tests;

public class VideoPlaybackRestorePlanTests
{
    [Fact]
    public void ActiveLoopSnapsStartPositionToLoopStart()
    {
        var intro = new LoopSection { Name = "Intro", StartTime = TimeSpan.FromSeconds(10), EndTime = TimeSpan.FromSeconds(25) };
        var chorus = new LoopSection { Name = "Chorus", StartTime = TimeSpan.FromSeconds(45), EndTime = TimeSpan.FromSeconds(65) };

        var saved = new VideoMediaState
        {
            PositionSeconds = 52.3,
            PlaybackRate = 0.75,
            Volume = 40,
            LoopingActive = true,
            SelectedLoopSectionIds = [chorus.Id],
            PlayLoopIntroTicks = true,
            NumLoopIntroTicks = 4
        };

        var plan = VideoPlaybackRestorePlan.Resolve(
            saved,
            new AppSettings { AutoplayOnSongOpen = false, DefaultPlaybackSpeed = 1.0 },
            [intro, chorus],
            defaultVolume: 5,
            isInitiallySelectedTab: true);

        Assert.True(plan.LoopingActive);
        Assert.Equal([chorus], plan.SelectedSections);
        Assert.Equal(TimeSpan.FromSeconds(45), plan.ResolveStartPosition(TimeSpan.FromMinutes(3)));
        Assert.Equal(0.75, plan.PlaybackRate);
        Assert.Equal(40, plan.Volume);
        Assert.True(plan.PlayLoopIntroTicks);
        Assert.Equal(4, plan.NumLoopIntroTicks);
        Assert.False(plan.Autoplay);
    }

    [Fact]
    public void NonLoopingRestoresExactTimestampUnlessNearEnd()
    {
        var savedMid = new VideoMediaState { PositionSeconds = 95.5, LoopingActive = false };
        var planMid = VideoPlaybackRestorePlan.Resolve(
            savedMid,
            new AppSettings(),
            [],
            defaultVolume: 100,
            isInitiallySelectedTab: true);

        Assert.Equal(TimeSpan.FromSeconds(95.5), planMid.ResolveStartPosition(TimeSpan.FromSeconds(180)));

        var savedNearEnd = new VideoMediaState { PositionSeconds = 178.5, LoopingActive = false };
        var planNearEnd = VideoPlaybackRestorePlan.Resolve(
            savedNearEnd,
            new AppSettings(),
            [],
            defaultVolume: 100,
            isInitiallySelectedTab: true);

        Assert.Equal(TimeSpan.Zero, planNearEnd.ResolveStartPosition(TimeSpan.FromSeconds(180)));
    }

    [Fact]
    public void DeletedLoopSectionsDisableLoopingAndDoNotThrow()
    {
        var existing = new LoopSection { Name = "Verse", StartTime = TimeSpan.FromSeconds(5), EndTime = TimeSpan.FromSeconds(15) };
        var saved = new VideoMediaState
        {
            PositionSeconds = 30,
            LoopingActive = true,
            SelectedLoopSectionIds = [Guid.NewGuid()]
        };

        var plan = VideoPlaybackRestorePlan.Resolve(
            saved,
            new AppSettings(),
            [existing],
            defaultVolume: 5,
            isInitiallySelectedTab: true);

        Assert.Empty(plan.SelectedSections);
        Assert.False(plan.LoopingActive);
        Assert.Equal(TimeSpan.FromSeconds(30), plan.ResolveStartPosition(TimeSpan.FromSeconds(120)));
    }

    [Fact]
    public void FallsBackToSettingsDefaultsWhenNoSavedState()
    {
        var first = new LoopSection { Name = "First", StartTime = TimeSpan.FromSeconds(2), EndTime = TimeSpan.FromSeconds(8) };
        var settings = new AppSettings { DefaultPlaybackSpeed = 0.85, AutoplayOnSongOpen = true };

        var activePlan = VideoPlaybackRestorePlan.Resolve(
            savedState: null,
            settings,
            [first],
            defaultVolume: 5,
            isInitiallySelectedTab: true);

        Assert.Equal([first], activePlan.SelectedSections);
        Assert.False(activePlan.LoopingActive);
        Assert.Equal(0.85, activePlan.PlaybackRate);
        Assert.Equal(5, activePlan.Volume);
        Assert.True(activePlan.Autoplay);
        Assert.Equal(TimeSpan.Zero, activePlan.ResolveStartPosition(TimeSpan.FromSeconds(60)));

        var backgroundPlan = VideoPlaybackRestorePlan.Resolve(
            savedState: null,
            settings,
            [first],
            defaultVolume: 5,
            isInitiallySelectedTab: false);

        Assert.False(backgroundPlan.Autoplay);
    }

    [Fact]
    public void MultiSectionLoopSnapsToEarliestSelectedStart()
    {
        var s1 = new LoopSection { Name = "A", StartTime = TimeSpan.FromSeconds(20), EndTime = TimeSpan.FromSeconds(30) };
        var s2 = new LoopSection { Name = "B", StartTime = TimeSpan.FromSeconds(30), EndTime = TimeSpan.FromSeconds(45) };

        var saved = new VideoMediaState
        {
            PositionSeconds = 38,
            LoopingActive = true,
            MultiLoopSectionModeActive = true,
            SelectedLoopSectionIds = [s2.Id, s1.Id]
        };

        var plan = VideoPlaybackRestorePlan.Resolve(
            saved,
            new AppSettings(),
            [s1, s2],
            defaultVolume: 100,
            isInitiallySelectedTab: true);

        Assert.True(plan.LoopingActive);
        Assert.True(plan.MultiLoopSectionModeActive);
        Assert.Equal(2, plan.SelectedSections.Count);
        Assert.Equal(TimeSpan.FromSeconds(20), plan.ResolveStartPosition(TimeSpan.FromSeconds(120)));
    }

    [Fact]
    public void ResolveRespectsCustomMaxVolume()
    {
        var saved = new VideoMediaState { Volume = 165 };

        var nominalPlan = VideoPlaybackRestorePlan.Resolve(
            saved,
            new AppSettings(),
            [],
            defaultVolume: 100,
            isInitiallySelectedTab: true);

        var boostedPlan = VideoPlaybackRestorePlan.Resolve(
            saved,
            new AppSettings(),
            [],
            defaultVolume: 100,
            isInitiallySelectedTab: true,
            maxVolume: 200);

        Assert.Equal(100, nominalPlan.Volume);
        Assert.Equal(165, boostedPlan.Volume);
    }

    [Fact]
    public void ResolveRespectsCustomMaxPlaybackRate()
    {
        var saved = new VideoMediaState { PlaybackRate = 3.25 };

        var nominalPlan = VideoPlaybackRestorePlan.Resolve(
            saved,
            new AppSettings(),
            [],
            defaultVolume: 100,
            isInitiallySelectedTab: true);

        var boostedPlan = VideoPlaybackRestorePlan.Resolve(
            saved,
            new AppSettings(),
            [],
            defaultVolume: 100,
            isInitiallySelectedTab: true,
            maxPlaybackRate: PlaybackDefaults.BoostedMaxPlaybackRate);

        Assert.Equal(PlaybackDefaults.NominalMaxPlaybackRate, nominalPlan.PlaybackRate);
        Assert.Equal(3.25, boostedPlan.PlaybackRate);
    }
}
