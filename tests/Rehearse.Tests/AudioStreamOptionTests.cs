using Rehearse.Features.Shared.Modals.YouTubeDownload;
using YoutubeExplode.Videos.ClosedCaptions;
using YoutubeExplode.Videos.Streams;

namespace Rehearse.Tests;

public class AudioStreamOptionTests
{
    private sealed class FakeAudioStreamInfo : IAudioStreamInfo
    {
        public string Url { get; init; } = "https://example.com/audio";
        public Container Container { get; init; } = Container.Mp4;
        public FileSize Size { get; init; }
        public Bitrate Bitrate { get; init; }
        public string AudioCodec { get; init; } = "mp4a.40.2";
        public Language? AudioLanguage { get; init; }
        public bool? IsAudioLanguageDefault { get; init; }
    }

    private static FakeAudioStreamInfo MakeStream(
        string codec,
        Container container,
        double megabytes,
        long bitsPerSecond)
    {
        return new FakeAudioStreamInfo
        {
            AudioCodec = codec,
            Container = container,
            Size = new FileSize((long)(megabytes * 1024 * 1024)),
            Bitrate = new Bitrate(bitsPerSecond)
        };
    }

    [Theory]
    [InlineData("mp4a.40.2", AudioCodecFamily.Aac)]
    [InlineData("mp4a.40.5", AudioCodecFamily.Aac)]
    [InlineData("opus", AudioCodecFamily.Opus)]
    [InlineData("vorbis", AudioCodecFamily.Vorbis)]
    [InlineData("unknown", AudioCodecFamily.Other)]
    [InlineData("", AudioCodecFamily.Other)]
    [InlineData(null, AudioCodecFamily.Other)]
    public void ClassifyCodecIdentifiesKnownAudioCodecs(string? codec, AudioCodecFamily expected)
    {
        Assert.Equal(expected, AudioStreamOption.ClassifyCodec(codec));
    }

    [Fact]
    public void BuildOptionsDeduplicatesNearIdenticalBitratesAndPrefersNativeMp4Aac()
    {
        var opusHighA = MakeStream("opus", Container.WebM, 8.8, 130 * 1024);
        var opusHighB = MakeStream("opus", Container.WebM, 8.7, 129 * 1024);
        var aacHighA = MakeStream("mp4a.40.2", Container.Mp4, 9.2, 128 * 1024);
        var aacHighB = MakeStream("mp4a.40.2", Container.Mp4, 9.2, 127 * 1024);
        var aacLow = MakeStream("mp4a.40.5", Container.Mp4, 3.5, 49 * 1024);

        var options = AudioStreamOption.BuildOptions([opusHighA, opusHighB, aacHighB, aacHighA, aacLow]);

        Assert.Equal(3, options.Count);
        Assert.Same(aacHighA, options[0].Stream);
        Assert.Equal("128 kbps · AAC (9.2 MB)", options[0].DisplayLabel);
        Assert.Equal("128 kbps AAC", options[0].ShortLabel);

        Assert.Same(aacLow, options[1].Stream);
        Assert.Equal("49 kbps · AAC (3.5 MB)", options[1].DisplayLabel);

        Assert.Same(opusHighA, options[2].Stream);
        Assert.Equal("130 kbps · Opus (8.8 MB)", options[2].DisplayLabel);
    }
}
