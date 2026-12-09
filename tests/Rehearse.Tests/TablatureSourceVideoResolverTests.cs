using Rehearse.Features.SongDetail.Tabs;
using Rehearse.Features.SongDetail.Tabs.TablatureDisplay;
using Rehearse.Models;
using Rehearse.Models.Media;

namespace Rehearse.Tests;

public class TablatureSourceVideoResolverTests
{
    [Fact]
    public void ResolveVideoTab_PrefersActiveCompatibleVideoOverOtherMatches()
    {
        var ytId = Guid.NewGuid();
        var localId = Guid.NewGuid();
        var url = "https://www.youtube.com/watch?v=dQw4w9WgXcQ";

        var ytTab = new SongTabViewModel
        {
            Title = "YT",
            Media = new YouTubeVideoMedia { Id = ytId, YouTubeUrl = url, LinkedMediaId = localId }
        };
        var localTab = new SongTabViewModel
        {
            Title = "Local",
            Media = new LocalVideoMedia { Id = localId, SourceYouTubeUrl = url, LinkedMediaId = ytId }
        };

        var meta = new TablatureExtractionMetadata(ytId, url, []);

        var resolvedWithLocalActive = TablatureSourceVideoResolver.ResolveVideoTab(meta, [ytTab, localTab], activeVideoTab: localTab);
        Assert.Same(localTab, resolvedWithLocalActive);

        var resolvedWithNoActive = TablatureSourceVideoResolver.ResolveVideoTab(meta, [ytTab, localTab], activeVideoTab: null);
        Assert.Same(ytTab, resolvedWithNoActive);
    }

    [Fact]
    public void ResolveVideoTab_MatchesDownloadedLocalVideoByNormalizedYouTubeVideoId()
    {
        var originalYtId = Guid.NewGuid();
        var localTab = new SongTabViewModel
        {
            Title = "Downloaded Local",
            Media = new LocalVideoMedia { Id = Guid.NewGuid(), SourceYouTubeUrl = "https://youtu.be/abc123DEF45?t=12" }
        };
        var unrelatedTab = new SongTabViewModel
        {
            Title = "Other",
            Media = new YouTubeVideoMedia { Id = Guid.NewGuid(), YouTubeUrl = "https://www.youtube.com/watch?v=zzzzzzzzzzz" }
        };

        var meta = new TablatureExtractionMetadata(originalYtId, "https://www.youtube.com/watch?v=abc123DEF45", []);

        var resolved = TablatureSourceVideoResolver.ResolveVideoTab(meta, [unrelatedTab, localTab], activeVideoTab: unrelatedTab);
        Assert.Same(localTab, resolved);
    }

    [Fact]
    public void ExtractYouTubeVideoId_ParsesStandardShortAndEmbedUrls()
    {
        Assert.Equal("dQw4w9WgXcQ", TablatureSourceVideoResolver.ExtractYouTubeVideoId("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=123"));
        Assert.Equal("dQw4w9WgXcQ", TablatureSourceVideoResolver.ExtractYouTubeVideoId("https://youtu.be/dQw4w9WgXcQ"));
        Assert.Equal("dQw4w9WgXcQ", TablatureSourceVideoResolver.ExtractYouTubeVideoId("https://www.youtube.com/embed/dQw4w9WgXcQ"));
        Assert.Null(TablatureSourceVideoResolver.ExtractYouTubeVideoId("https://example.com/not-youtube"));
    }
}
