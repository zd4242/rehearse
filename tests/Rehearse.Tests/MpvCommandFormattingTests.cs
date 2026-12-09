using System.Globalization;
using Rehearse.Features.Shared;
using Rehearse.Platform.Mpv;

namespace Rehearse.Tests;

public class MpvCommandFormattingTests
{
    [Fact]
    public void FormatSeconds_UsesInvariantDecimalPointRegardlessOfCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");

            Assert.Equal("0", MpvOptions.FormatSeconds(TimeSpan.Zero));
            Assert.Equal("0", MpvOptions.FormatSeconds(TimeSpan.FromSeconds(-5)));
            Assert.Equal("319.43", MpvOptions.FormatSeconds(TimeSpan.FromMilliseconds(319430)));
            Assert.Equal("12.345", MpvOptions.FormatSeconds(TimeSpan.FromMilliseconds(12345)));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void BuildSeekExactCommand_ProducesAbsoluteExactCommand()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("fr-FR");

            var cmd = MpvOptions.BuildSeekExactCommand(TimeSpan.FromSeconds(125.75));

            Assert.Equal(["seek", "125.75", "absolute+exact"], cmd);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void BuildLoadFileCommand_ProducesReplaceCommand()
    {
        var cmd = MpvOptions.BuildLoadFileCommand(@"C:\Videos\practice song.mp4");

        Assert.Equal(["loadfile", @"C:\Videos\practice song.mp4", "replace"], cmd);
    }

    [Fact]
    public void ClampingHelpers_EnforcePlaybackDefaultsBounds()
    {
        Assert.Equal(PlaybackDefaults.MinPlaybackRate, MpvOptions.ClampPlaybackRate(0.01));
        Assert.Equal(PlaybackDefaults.BoostedMaxPlaybackRate, MpvOptions.ClampPlaybackRate(5.0));
        Assert.Equal(1.25, MpvOptions.ClampPlaybackRate(1.25));
        Assert.Equal(3.25, MpvOptions.ClampPlaybackRate(3.25));

        Assert.Equal(0, MpvOptions.ClampVolume(-10));
        Assert.Equal(PlaybackDefaults.BoostedMaxVolume, MpvOptions.ClampVolume(300));
        Assert.Equal(150, MpvOptions.ClampVolume(150));

        Assert.Equal(TimeSpan.Zero, MpvOptions.ClampPosition(TimeSpan.FromSeconds(-2), TimeSpan.FromSeconds(60)));
        Assert.Equal(TimeSpan.FromSeconds(60), MpvOptions.ClampPosition(TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(60)));
        Assert.Equal(TimeSpan.FromSeconds(90), MpvOptions.ClampPosition(TimeSpan.FromSeconds(90), TimeSpan.Zero));
    }

    [Fact]
    public void DefaultPlayerOptions_IncludeRequiredPlaybackAndRenderSettings()
    {
        var map = MpvOptions.DefaultPlayerOptions.ToDictionary(x => x.Name, x => x.Value);

        Assert.Equal("libmpv", map["vo"]);
        Assert.Equal("auto-copy", map["hwdec"]);
        Assert.Equal("yes", map["keep-open"]);
        Assert.Equal("200", map["volume-max"]);
        Assert.Equal("yes", map["audio-pitch-correction"]);
        Assert.Equal("scaletempo2=min-speed=0.1", map["af"]);
        Assert.Equal("yes", map["hr-seek"]);
        Assert.Equal("no", map["hr-seek-framedrop"]);
    }
}
