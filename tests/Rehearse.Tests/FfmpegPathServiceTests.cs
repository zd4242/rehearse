using Rehearse.Services;
using Rehearse.Tests.Fakes;

namespace Rehearse.Tests;

public sealed class FfmpegPathServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "RehearseFfmpegTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void CustomFolderTakesPrecedenceOverBundledFolder()
    {
        var bundled = Directory.CreateDirectory(Path.Combine(_root, "bundled")).FullName;
        var custom = Directory.CreateDirectory(Path.Combine(_root, "custom")).FullName;
        var exeName = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        File.WriteAllText(Path.Combine(bundled, exeName), "");
        File.WriteAllText(Path.Combine(custom, exeName), "");

        var settings = new FakeSettingsService();
        settings.Current.FfmpegDirectory = custom;

        var service = new FfmpegPathService(settings, bundled);

        Assert.Equal(Path.Combine(custom, exeName), service.FfmpegPath);
        Assert.Equal(custom, service.BinaryFolder);
    }

    [Fact]
    public void DirectExecutablePathInSettingResolvesParentFolder()
    {
        var custom = Directory.CreateDirectory(Path.Combine(_root, "custom")).FullName;
        var exeName = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        var probeName = OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe";
        var exePath = Path.Combine(custom, exeName);
        File.WriteAllText(exePath, "");
        File.WriteAllText(Path.Combine(custom, probeName), "");

        var settings = new FakeSettingsService();
        settings.Current.FfmpegDirectory = exePath;

        var service = new FfmpegPathService(settings, bundledDirectory: null);

        Assert.Equal(exePath, service.FfmpegPath);
        Assert.Equal(Path.Combine(custom, probeName), service.FfprobePath);
    }

    [Fact]
    public void UsesBundledFolderWhenCustomFolderIsNotSet()
    {
        var bundled = Directory.CreateDirectory(Path.Combine(_root, "bundled")).FullName;
        var exeName = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        File.WriteAllText(Path.Combine(bundled, exeName), "");

        var service = new FfmpegPathService(new FakeSettingsService(), bundled);

        Assert.Equal(Path.Combine(bundled, exeName), service.FfmpegPath);
    }
}
