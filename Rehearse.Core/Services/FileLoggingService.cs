using System.IO;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

/// <summary>
/// Appends timestamped lines to a log file per day, since a release build has no console to read.
/// A failure to log never reaches the caller.
/// </summary>
public class FileLoggingService : ILoggingService
{
    private const string _filePrefix = "rehearse-";
    private const string _fileExtension = ".log";
    private const int _daysToKeep = 14;

    private readonly object _lock = new();
    private readonly string _directory;

    public FileLoggingService() : this(AppDataPaths.Default)
    {
    }

    public FileLoggingService(AppDataPaths paths)
    {
        _directory = paths.LogsDirectory;
        PruneOldLogs();
    }

    public void Log(LogLevel level, string message)
    {
        var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level,11}] {message}";
#if DEBUG
        Console.WriteLine(line);
#endif
        try
        {
            lock (_lock)
            {
                Directory.CreateDirectory(_directory);
                File.AppendAllText(CurrentLogPath(), line + Environment.NewLine);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging must never take the app down.
        }
    }

    public void Log(LogLevel level, string message, Exception exception) =>
        Log(level, $"{message}\nException: {exception.GetType().Name}\nMessage: {exception.Message}\nStack Trace: {exception.StackTrace}");

    public void Debug(string message) => Log(LogLevel.Debug, message);
    public void Information(string message) => Log(LogLevel.Information, message);
    public void Warning(string message) => Log(LogLevel.Warning, message);
    public void Error(string message) => Log(LogLevel.Error, message);
    public void Error(string message, Exception exception) => Log(LogLevel.Error, message, exception);

    private string CurrentLogPath() => Path.Combine(_directory, $"{_filePrefix}{DateTime.Now:yyyyMMdd}{_fileExtension}");

    private void PruneOldLogs()
    {
        try
        {
            if (!Directory.Exists(_directory))
                return;

            var stale = new DirectoryInfo(_directory)
                .EnumerateFiles($"{_filePrefix}*{_fileExtension}")
                .OrderByDescending(f => f.Name)
                .Skip(_daysToKeep);

            foreach (var file in stale)
                file.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Old logs staying around is harmless.
        }
    }
}
