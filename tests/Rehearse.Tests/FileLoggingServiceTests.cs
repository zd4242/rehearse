using Rehearse.Services;

namespace Rehearse.Tests;

public sealed class FileLoggingServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "RehearseLogTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void WritesLogEntryAndPrunesOldDailyLogs()
    {
        var paths = new AppDataPaths(_root);
        Directory.CreateDirectory(paths.LogsDirectory);
        for (var i = 0; i < 16; i++)
            File.WriteAllText(Path.Combine(paths.LogsDirectory, $"rehearse-202601{i + 1:00}.log"), "old");

        var logger = new FileLoggingService(paths);
        logger.Information("hello release");

        var files = Directory.GetFiles(paths.LogsDirectory, "rehearse-*.log");
        Assert.Equal(15, files.Length);

        var todayFile = Path.Combine(paths.LogsDirectory, $"rehearse-{DateTime.Now:yyyyMMdd}.log");
        Assert.Contains("hello release", File.ReadAllText(todayFile));
    }
}
