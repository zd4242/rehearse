using Rehearse.Models.Storage;

namespace Rehearse.Tests;

public class ByteSizeFormatterTests
{
    [Theory]
    [InlineData(-5, "0 B")]
    [InlineData(0, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(1024, "1.0 KB")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1048576, "1.0 MB")]
    [InlineData(134217728, "128.0 MB")]
    [InlineData(1073741824, "1.00 GB")]
    [InlineData(2684354560, "2.50 GB")]
    public void FormatProducesHumanReadableSizes(long bytes, string expected)
    {
        Assert.Equal(expected, ByteSizeFormatter.Format(bytes));
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1048576, "-1.0 MB")]
    [InlineData(-2097152, "+2.0 MB")]
    public void FormatDeltaFormatsSavingsAndIncreases(long diff, string expected)
    {
        Assert.Equal(expected, ByteSizeFormatter.FormatDelta(diff));
    }
}
