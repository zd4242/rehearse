using Rehearse.Features.Shared.MediaControls.Timeline;

namespace Rehearse.Tests;

public class TimecodeParserTests
{
    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(65, "1:05")]
    [InlineData(3724, "1:02:04")]
    public void FormatCompactFormatsExpectedStrings(double seconds, string expected) =>
        Assert.Equal(expected, TimecodeParser.FormatCompact(TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData(0, "0:00.00")]
    [InlineData(8.5, "0:08.50")]
    [InlineData(72.4, "1:12.40")]
    [InlineData(3724.08, "1:02:04.08")]
    public void FormatPreciseFormatsExpectedStrings(double seconds, string expected) =>
        Assert.Equal(expected, TimecodeParser.FormatPrecise(TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData("72.45", 72.45)]
    [InlineData("1:12.40", 72.40)]
    [InlineData("0:05", 5.0)]
    [InlineData("1:02:04.50", 3724.50)]
    [InlineData("  2:30.25  ", 150.25)]
    public void TryParseAcceptsValidFormats(string input, double expectedSeconds)
    {
        Assert.True(TimecodeParser.TryParse(input, out var parsed));
        Assert.Equal(expectedSeconds, parsed.TotalSeconds, precision: 3);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("1:75")]
    [InlineData("1:2:3:4")]
    public void TryParseRejectsInvalidFormats(string input) =>
        Assert.False(TimecodeParser.TryParse(input, out _));
}
