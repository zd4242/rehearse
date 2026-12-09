using System.Text.Json;
using Rehearse.Features.SongDetail;
using Rehearse.Features.SongDetail.Tabs;
using Rehearse.Models;
using Rehearse.Models.Media;

namespace Rehearse.Tests;

public class VideoMediaConversionTests
{
    [Fact]
    public void ConvertYouTubeToLocalPreservesIdentityLoopsAndMetadata()
    {
        var linkedId = Guid.NewGuid();
        var loop = new LoopSection { Name = "Intro", StartTime = TimeSpan.FromSeconds(5), EndTime = TimeSpan.FromSeconds(15) };
        var group = new LoopSectionGroup { Name = "Chorus" };
        group.Sections.Add(new LoopSection { Name = "Part 1", StartTime = TimeSpan.FromSeconds(20), EndTime = TimeSpan.FromSeconds(30) });

        var source = new YouTubeVideoMedia
        {
            Title = "Live Acoustic",
            YouTubeUrl = "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            IsLocked = true,
            IsRippleModeEnabled = true,
            LinkedMediaId = linkedId,
            IsLinkPrimary = true
        };
        source.Items.Add(loop);
        source.Items.Add(group);

        var newVideoId = Guid.NewGuid();
        var converted = VideoMediaConverter.ConvertYouTubeToLocal(
            source,
            newVideoId,
            source.YouTubeUrl!,
            videoTitle: "Acoustic Cover",
            videoQualityLabel: "1080p60",
            videoWidth: 1920,
            videoHeight: 1080,
            frameRate: 60,
            videoCodec: "avc1",
            audioCodec: "mp4a",
            audioBitrateKbps: 128);

        Assert.Equal(source.Id, converted.Id);
        Assert.Equal("Live Acoustic", converted.Title);
        Assert.Equal("Acoustic Cover", converted.VideoTitle);
        Assert.Equal(newVideoId, converted.VideoId);
        Assert.Equal(source.YouTubeUrl, converted.SourceYouTubeUrl);
        Assert.True(converted.HasYouTubeSource);
        Assert.False(converted.UseYouTubePlayer);
        Assert.Same(source.Items, converted.Items);
        Assert.Equal(2, converted.Items.Count);
        Assert.True(converted.IsLocked);
        Assert.True(converted.IsRippleModeEnabled);
        Assert.Equal(linkedId, converted.LinkedMediaId);
        Assert.True(converted.IsLinkPrimary);
        Assert.Equal("1080p60", converted.VideoQualityLabel);
        Assert.Equal(1920, converted.VideoWidth);
        Assert.Equal(1080, converted.VideoHeight);
        Assert.Equal(60, converted.FrameRate);
        Assert.Equal("avc1", converted.VideoCodec);
        Assert.Equal("mp4a", converted.AudioCodec);
        Assert.Equal(128, converted.AudioBitrateKbps);
    }

    [Theory]
    [InlineData(null, "Video")]
    [InlineData("", "Video")]
    [InlineData("   ", "Video")]
    [InlineData("YT Video", "Video")]
    [InlineData("yt video", "Video")]
    [InlineData("New YouTube Video", "Video")]
    [InlineData("Lesson Part 1", "Lesson Part 1")]
    [InlineData("YT", "YT")]
    public void ResolveConvertedTabTitleReplacesDefaultsAndPreservesCustomTitles(string? input, string expected)
    {
        Assert.Equal(expected, VideoMediaConverter.ResolveConvertedTabTitle(input));
    }

    [Fact]
    public void LocalVideoMediaJsonOmitsUseYouTubePlayerWhenFalseAndPreservesWhenTrue()
    {
        var defaultLocal = new LocalVideoMedia
        {
            VideoId = Guid.NewGuid(),
            SourceYouTubeUrl = "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            UseYouTubePlayer = false
        };

        var defaultJson = JsonSerializer.Serialize<MediaBase>(defaultLocal);
        Assert.DoesNotContain(nameof(LocalVideoMedia.UseYouTubePlayer), defaultJson);

        var roundTrippedDefault = Assert.IsType<LocalVideoMedia>(JsonSerializer.Deserialize<MediaBase>(defaultJson));
        Assert.False(roundTrippedDefault.UseYouTubePlayer);
        Assert.Equal(defaultLocal.SourceYouTubeUrl, roundTrippedDefault.SourceYouTubeUrl);

        var ytModeLocal = new LocalVideoMedia
        {
            VideoId = Guid.NewGuid(),
            SourceYouTubeUrl = "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            UseYouTubePlayer = true
        };

        var ytModeJson = JsonSerializer.Serialize<MediaBase>(ytModeLocal);
        Assert.Contains(nameof(LocalVideoMedia.UseYouTubePlayer), ytModeJson);

        var roundTrippedYtMode = Assert.IsType<LocalVideoMedia>(JsonSerializer.Deserialize<MediaBase>(ytModeJson));
        Assert.True(roundTrippedYtMode.UseYouTubePlayer);
        Assert.True(roundTrippedYtMode.HasYouTubeSource);
    }

    [Fact]
    public void SongTabViewModelReactivelyUpdatesFlagsWhenMediaSwapsInPlace()
    {
        var ytMedia = new YouTubeVideoMedia
        {
            Title = "YT Video",
            YouTubeUrl = "https://www.youtube.com/watch?v=dQw4w9WgXcQ"
        };

        using var tab = new SongTabViewModel
        {
            Media = ytMedia,
            Title = ytMedia.Title
        };

        Assert.True(tab.CanDownloadYouTube);
        Assert.False(tab.CanSwitchVideoSource);
        Assert.True(tab.HasYouTubeUrl);
        Assert.Equal(ytMedia.YouTubeUrl, tab.YouTubeUrl);

        var localMedia = VideoMediaConverter.ConvertYouTubeToLocal(
            ytMedia,
            Guid.NewGuid(),
            ytMedia.YouTubeUrl!);

        tab.Media = localMedia;

        Assert.False(tab.CanDownloadYouTube);
        Assert.True(tab.CanSwitchVideoSource);
        Assert.True(tab.HasYouTubeUrl);
        Assert.Equal(ytMedia.YouTubeUrl, tab.YouTubeUrl);
        Assert.Equal("Switch to YouTube Player", tab.SwitchVideoSourceLabel);

        localMedia.SourceYouTubeUrl = null;

        Assert.False(tab.CanSwitchVideoSource);
        Assert.False(tab.HasYouTubeUrl);
    }
}
