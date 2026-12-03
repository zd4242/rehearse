using Avalonia;
using Rehearse.Models;
using Rehearse.Services;

namespace Rehearse.Tests;

public class VideoStoryboardTests
{
    [Fact]
    public void ComputeFrameLocationMapsIndicesAcrossMultiSheetGrid()
    {
        // 5x5 grid = 25 frames per sheet, 2 seconds per frame, 60 frames total (3 sheets).
        var first = VideoStoryboard.ComputeFrameLocation(TimeSpan.Zero, 160, 90, 5, 5, 2.0, 60);
        Assert.Equal(0, first.SheetIndex);
        Assert.Equal(new PixelRect(0, 0, 160, 90), first.SourceRect);

        // Frame 7 -> row 1, col 2 on sheet 0
        var mid = VideoStoryboard.ComputeFrameLocation(TimeSpan.FromSeconds(14.5), 160, 90, 5, 5, 2.0, 60);
        Assert.Equal(0, mid.SheetIndex);
        Assert.Equal(7, mid.FrameIndex);
        Assert.Equal(new PixelRect(320, 90, 160, 90), mid.SourceRect);

        // Frame 26 -> sheet 1, index 1 (row 0, col 1)
        var nextSheet = VideoStoryboard.ComputeFrameLocation(TimeSpan.FromSeconds(52.1), 160, 90, 5, 5, 2.0, 60);
        Assert.Equal(1, nextSheet.SheetIndex);
        Assert.Equal(26, nextSheet.FrameIndex);
        Assert.Equal(new PixelRect(160, 0, 160, 90), nextSheet.SourceRect);

        // Beyond duration clamps cleanly to last frame (59 -> sheet 2, index 9 -> row 1, col 4)
        var clamped = VideoStoryboard.ComputeFrameLocation(TimeSpan.FromSeconds(999), 160, 90, 5, 5, 2.0, 60);
        Assert.Equal(2, clamped.SheetIndex);
        Assert.Equal(59, clamped.FrameIndex);
        Assert.Equal(new PixelRect(640, 90, 160, 90), clamped.SourceRect);
    }

    [Fact]
    public void YouTubeStoryboardSpecParserExtractsAndSelectsPreferredLevel()
    {
        var html = """
            <html><script>var ytInitialPlayerResponse = {"storyboards":{"playerStoryboardSpecRenderer":{"spec":"https:\/\/i.ytimg.com\/sb\/abc123XYZ01\/storyboard3_L$L\/$N.jpg?sqp=-oaymwEN\u0026foo=1|48#27#100#10#10#0#default#rs$AAA|80#45#108#10#10#2000#M$M#rs$BBB|160#90#108#5#5#2000#M$M#rs$CCC"}}};</script></html>
            """;

        var rawSpec = YouTubeStoryboardSpecParser.ExtractSpecFromWatchPageHtml(html);
        Assert.NotNull(rawSpec);

        var parsed = YouTubeStoryboardSpecParser.ParseSpec(rawSpec, TimeSpan.FromSeconds(216));
        Assert.NotNull(parsed);
        Assert.Equal(2, parsed!.LevelIndex);
        Assert.Equal(160, parsed.TileWidth);
        Assert.Equal(90, parsed.TileHeight);
        Assert.Equal(108, parsed.FrameCount);
        Assert.Equal(5, parsed.Columns);
        Assert.Equal(5, parsed.Rows);
        Assert.Equal(2.0, parsed.IntervalSeconds, precision: 3);

        var url = parsed.GetSheetUrl(3);
        Assert.Equal("https://i.ytimg.com/sb/abc123XYZ01/storyboard3_L2/M3.jpg?sqp=-oaymwEN&foo=1&sigh=rs%24CCC", url);
    }

    [Fact]
    public void YouTubeStoryboardSpecParserDerivesIntervalWhenZero()
    {
        var spec = "https://i.ytimg.com/sb/vid/storyboard3_L$L/$N.jpg?sqp=abc|160#90#50#5#5#0#M$M#sig123";
        var parsed = YouTubeStoryboardSpecParser.ParseSpec(spec, TimeSpan.FromSeconds(200));

        Assert.NotNull(parsed);
        Assert.Equal(4.0, parsed!.IntervalSeconds, precision: 3);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-spec")]
    [InlineData("https://example.com/onlybase")]
    public void YouTubeStoryboardSpecParserReturnsNullOnMalformedInput(string? spec) =>
        Assert.Null(YouTubeStoryboardSpecParser.ParseSpec(spec, TimeSpan.FromMinutes(3)));
}
