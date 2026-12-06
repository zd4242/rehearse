using System.IO;
using Rehearse.Services;
using Rehearse.Tests.Fakes;

namespace Rehearse.Tests;

public class LocalVideoThumbnailProviderTests : IDisposable
{
    private readonly string _tempDir;

    public LocalVideoThumbnailProviderTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"RehearseThumbnailTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Theory]
    [InlineData(-5.0, 0.0)]
    [InlineData(0.0, 0.0)]
    [InlineData(0.04, 0.0)]
    [InlineData(1.24, 1.2)]
    [InlineData(1.26, 1.3)]
    [InlineData(65.05, 65.0)]
    public void NormalizePositionClampsAndQuantizesTo100Ms(double inputSeconds, double expectedSeconds)
    {
        var actual = LocalVideoThumbnailProvider.NormalizePosition(TimeSpan.FromSeconds(inputSeconds));
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), actual);
    }

    [Fact]
    public async Task GetLocalThumbnailAsyncReturnsNullWhenVideoFileMissing()
    {
        var provider = new LocalVideoThumbnailProvider(new FakeLoggingService(), _tempDir);
        var missingPath = Path.Combine(_tempDir, "does-not-exist.mp4");

        var bitmap = await provider.GetLocalThumbnailAsync(Guid.NewGuid(), missingPath, TimeSpan.Zero);

        Assert.Null(bitmap);
    }

    [Fact]
    public void DeleteCachedThumbnailRemovesImageAndMetadataFiles()
    {
        var provider = new LocalVideoThumbnailProvider(new FakeLoggingService(), _tempDir);
        var videoId = Guid.NewGuid();
        var jpgPath = Path.Combine(_tempDir, $"{videoId}.jpg");
        var metaPath = Path.Combine(_tempDir, $"{videoId}.json");

        File.WriteAllBytes(jpgPath, [1, 2, 3]);
        File.WriteAllText(metaPath, "{}");

        provider.DeleteCachedThumbnail(videoId);

        Assert.False(File.Exists(jpgPath));
        Assert.False(File.Exists(metaPath));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
        }
    }
}
