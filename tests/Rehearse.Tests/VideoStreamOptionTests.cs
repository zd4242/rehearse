using Rehearse.Enums;
using Rehearse.Features.Shared.Modals.YouTubeDownload;
using YoutubeExplode.Common;
using YoutubeExplode.Videos.Streams;

namespace Rehearse.Tests;

public class VideoStreamOptionTests
{
    private sealed class FakeVideoStreamInfo : IVideoStreamInfo
    {
        public string Url { get; init; } = "https://example.com/stream";
        public Container Container { get; init; } = Container.Mp4;
        public FileSize Size { get; init; }
        public Bitrate Bitrate { get; init; }
        public string VideoCodec { get; init; } = "avc1.640028";
        public VideoQuality VideoQuality { get; init; }
        public Resolution VideoResolution { get; init; }
        public bool IsVideoUpscaled { get; init; }
    }

    private static FakeVideoStreamInfo MakeStream(
        string label,
        int height,
        int framerate,
        string codec,
        double megabytes,
        long bitsPerSecond,
        Container? container = null)
    {
        return new FakeVideoStreamInfo
        {
            Container = container ?? Container.Mp4,
            VideoCodec = codec,
            VideoQuality = new VideoQuality(label, height, framerate),
            VideoResolution = new Resolution(height * 16 / 9, height),
            Size = new FileSize((long)(megabytes * 1024 * 1024)),
            Bitrate = new Bitrate(bitsPerSecond)
        };
    }

    [Theory]
    [InlineData("avc1.64002A", VideoCodecFamily.H264)]
    [InlineData("avc3.4D401F", VideoCodecFamily.H264)]
    [InlineData("av01.0.09M.08", VideoCodecFamily.Av1)]
    [InlineData("hev1.1.6.L120", VideoCodecFamily.Hevc)]
    [InlineData("hvc1.1.6.L120", VideoCodecFamily.Hevc)]
    [InlineData("vp9", VideoCodecFamily.Vp9)]
    [InlineData("vp09.00.41.08", VideoCodecFamily.Vp9)]
    [InlineData("unknown", VideoCodecFamily.Other)]
    [InlineData("", VideoCodecFamily.Other)]
    [InlineData(null, VideoCodecFamily.Other)]
    public void ClassifyCodecIdentifiesKnownCodecFamilies(string? codec, VideoCodecFamily expected)
    {
        Assert.Equal(expected, VideoStreamOption.ClassifyCodec(codec));
    }

    [Fact]
    public void DeduplicateMp4StreamsFiltersNonMp4AndKeepsHighestBitratePerQualityAndCodec()
    {
        var webm = MakeStream("1080p", 1080, 30, "vp9", 50, 3_000_000, Container.WebM);
        var lowBitrateH264 = MakeStream("1080p", 1080, 30, "avc1.640028", 70, 4_000_000);
        var highBitrateH264 = MakeStream("1080p", 1080, 30, "avc1.640028", 89.4, 5_000_000);
        var av1 = MakeStream("1080p", 1080, 30, "av01.0.08M.08", 61.4, 3_200_000);

        var result = VideoStreamOption.DeduplicateMp4Streams([webm, lowBitrateH264, av1, highBitrateH264]);

        Assert.Equal(2, result.Count);
        Assert.Same(highBitrateH264, result[0]);
        Assert.Same(av1, result[1]);
    }

    [Fact]
    public void HasAlternativeAv1OptionsIsTrueOnlyWhenSameResolutionHasAv1AndAnotherCodec()
    {
        var h264_1080 = MakeStream("1080p", 1080, 30, "avc1.640028", 89.4, 5_000_000);
        var av1_1080 = MakeStream("1080p", 1080, 30, "av01.0.08M.08", 61.4, 3_200_000);
        var av1_1440 = MakeStream("1440p", 1440, 30, "av01.0.12M.08", 180.0, 8_000_000);

        Assert.True(VideoStreamOption.HasAlternativeAv1Options([h264_1080, av1_1080]));
        Assert.False(VideoStreamOption.HasAlternativeAv1Options([h264_1080, av1_1440]));
        Assert.False(VideoStreamOption.HasAlternativeAv1Options([h264_1080]));
    }

    [Fact]
    public void BuildOptionsHidesAv1AlternativesByDefaultAndKeepsAv1OnlyResolutions()
    {
        var av1_1440 = MakeStream("1440p", 1440, 30, "av01.0.12M.08", 180.0, 8_000_000);
        var h264_1080 = MakeStream("1080p", 1080, 30, "avc1.640028", 89.4, 5_000_000);
        var av1_1080 = MakeStream("1080p", 1080, 30, "av01.0.08M.08", 61.4, 3_200_000);
        var h264_720 = MakeStream("720p", 720, 30, "avc1.4D401F", 64.3, 3_500_000);
        var av1_720 = MakeStream("720p", 720, 30, "av01.0.05M.08", 14.4, 1_500_000);

        var deduplicated = VideoStreamOption.DeduplicateMp4Streams([av1_1440, av1_1080, h264_1080, av1_720, h264_720]);
        var options = VideoStreamOption.BuildOptions(deduplicated, showAv1Options: false);

        Assert.Equal(3, options.Count);
        Assert.Same(av1_1440, options[0].Stream);
        Assert.Equal("1440p · AV1 (180.0 MB)", options[0].DisplayLabel);
        Assert.Same(h264_1080, options[1].Stream);
        Assert.Equal("1080p (89.4 MB)", options[1].DisplayLabel);
        Assert.Same(h264_720, options[2].Stream);
        Assert.Equal("720p (64.3 MB)", options[2].DisplayLabel);
    }

    [Fact]
    public void BuildOptionsIncludesAv1WithCodecLabelsWhenEnabled()
    {
        var h264_1080 = MakeStream("1080p", 1080, 30, "avc1.640028", 89.4, 5_000_000);
        var av1_1080 = MakeStream("1080p", 1080, 30, "av01.0.08M.08", 61.4, 3_200_000);

        var deduplicated = VideoStreamOption.DeduplicateMp4Streams([av1_1080, h264_1080]);
        var options = VideoStreamOption.BuildOptions(deduplicated, showAv1Options: true);

        Assert.Equal(2, options.Count);
        Assert.Same(h264_1080, options[0].Stream);
        Assert.Equal("1080p · H.264 (89.4 MB)", options[0].DisplayLabel);
        Assert.Same(av1_1080, options[1].Stream);
        Assert.Equal("1080p · AV1 (61.4 MB)", options[1].DisplayLabel);
    }

    [Theory]
    [InlineData(DefaultDownloadQuality.Highest, "1440p")]
    [InlineData(DefaultDownloadQuality.P1080, "1080p")]
    [InlineData(DefaultDownloadQuality.P720, "720p")]
    [InlineData(DefaultDownloadQuality.P480, "480p")]
    [InlineData(DefaultDownloadQuality.P360, "480p")]
    public void SelectDefaultOptionPicksHighestResolutionAtOrBelowPreference(
        DefaultDownloadQuality preference,
        string expectedLabel)
    {
        var s1440 = MakeStream("1440p", 1440, 30, "av01.0.12M.08", 180, 8_000_000);
        var s1080 = MakeStream("1080p", 1080, 30, "avc1.640028", 89, 5_000_000);
        var s720 = MakeStream("720p", 720, 30, "avc1.4D401F", 50, 3_000_000);
        var s480 = MakeStream("480p", 480, 30, "avc1.4D401E", 25, 1_500_000);

        var deduped = VideoStreamOption.DeduplicateMp4Streams([s1440, s1080, s720, s480]);
        var options = VideoStreamOption.BuildOptions(deduped, showAv1Options: false);

        var selected = VideoStreamOption.SelectDefaultOption(options, preference);

        Assert.NotNull(selected);
        Assert.Equal(expectedLabel, selected!.Stream.VideoQuality.Label);
    }
}
