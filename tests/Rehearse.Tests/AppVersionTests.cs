using Rehearse.Core;

namespace Rehearse.Tests;

public sealed class AppVersionTests
{
    [Fact]
    public void ReleaseOfParsesReleaseVersionWithCommitHash()
    {
        var version = AppVersion.ReleaseOf("1.2.3+15b6f95dbeb7522dd8e2318fd25fffae19d64634");

        Assert.Equal(new Version(1, 2, 3), version);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0.0.0-dev+abcdef")]
    [InlineData("1.0.0-beta.1+abcdef")]
    [InlineData("not-a-version")]
    public void ReleaseOfReturnsNullForDevOrInvalidVersions(string? informational)
    {
        Assert.Null(AppVersion.ReleaseOf(informational));
    }

    [Fact]
    public void DescribeShortensCommitHashToSevenChars()
    {
        Assert.Equal("1.2.0 (15b6f95)", AppVersion.Describe("1.2.0+15b6f95dbeb7522dd8e2318"));
        Assert.Equal("0.0.0-dev (abc)", AppVersion.Describe("0.0.0-dev+abc"));
        Assert.Equal("1.2.0", AppVersion.Describe("1.2.0"));
        Assert.Equal("unknown", AppVersion.Describe(null));
    }

    [Fact]
    public void ReleaseUrlForFormatsTagUrl()
    {
        Assert.Equal("https://github.com/zd4242/rehearse/releases/tag/v1.2.0", AppVersion.ReleaseUrlFor("1.2.0"));
        Assert.Equal("https://github.com/zd4242/rehearse/releases/tag/v1.2.0", AppVersion.ReleaseUrlFor("v1.2.0"));
    }
}
