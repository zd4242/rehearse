using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services;

namespace Rehearse.Tests;

public class MediaLinkServiceTests
{
    private readonly MediaLinkService _linkService = new();

    [Fact]
    public void LinkSharesItemsBetweenVideos()
    {
        var (song, primary, secondary) = CreateSongWithTwoVideos();

        _linkService.Link(primary, secondary);

        Assert.Same(primary.Items, secondary.Items);
    }

    [Fact]
    public void UnlinkLeavesVideosWithIndependentSections()
    {
        var (song, primary, secondary) = CreateSongWithTwoVideos();
        _linkService.Link(primary, secondary);

        _linkService.Unlink(secondary, song);

        var primarySection = Assert.IsType<LoopSection>(primary.Items[0]);
        var secondarySection = Assert.IsType<LoopSection>(secondary.Items[0]);
        var primaryGroup = Assert.IsType<LoopSectionGroup>(primary.Items[1]);
        var secondaryGroup = Assert.IsType<LoopSectionGroup>(secondary.Items[1]);

        Assert.NotSame(primarySection, secondarySection);
        Assert.NotSame(primaryGroup.Sections, secondaryGroup.Sections);
        Assert.NotSame(primaryGroup.Sections[0], secondaryGroup.Sections[0]);

        secondarySection.EndTime = TimeSpan.FromSeconds(99);
        secondaryGroup.Sections.Clear();

        Assert.Equal(TimeSpan.FromSeconds(2), primarySection.EndTime);
        Assert.Single(primaryGroup.Sections);
        Assert.Null(primary.LinkedMediaId);
        Assert.Null(secondary.LinkedMediaId);
    }

    private static (Song Song, VideoMediaBase Primary, VideoMediaBase Secondary) CreateSongWithTwoVideos()
    {
        var primary = new YouTubeVideoMedia();
        primary.Items.Add(new LoopSection { Name = "Riff", StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(2) });

        var group = new LoopSectionGroup { Name = "Solo" };
        group.Sections.Add(new LoopSection { Name = "Bend", StartTime = TimeSpan.FromSeconds(3), EndTime = TimeSpan.FromSeconds(4) });
        primary.Items.Add(group);

        var secondary = new LocalVideoMedia { VideoId = Guid.NewGuid() };

        var song = new Song { Title = "Linked" };
        song.Media.Add(primary);
        song.Media.Add(secondary);

        return (song, primary, secondary);
    }
}
