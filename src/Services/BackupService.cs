using System.IO;
using System.Text.Json;
using Rehearse.Models;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

public class BackupService : IBackupService
{
    private const string _backupFilePrefix = "songs_backup_";
    private const string _backupFileExtension = ".json";
    private const int _backupsToKeep = 10;

    private readonly string _defaultBackupDirectory;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly ILoggingService _loggingService;
    private readonly ISettingsService _settingsService;

    public BackupService(ILoggingService loggingService, ISettingsService settingsService)
        : this(loggingService, settingsService, AppDataPaths.Default)
    {
    }

    public BackupService(ILoggingService loggingService, ISettingsService settingsService, AppDataPaths paths)
    {
        _loggingService = loggingService;
        _settingsService = settingsService;
        _jsonOptions = new JsonSerializerOptions(SongDataReader.JsonOptions)
        {
            WriteIndented = true
        };

        _defaultBackupDirectory = paths.DefaultBackupsDirectory;
    }

    public string BackupDirectory
    {
        get
        {
            var customPath = _settingsService.Current.CustomBackupPath;
            return string.IsNullOrWhiteSpace(customPath) ? _defaultBackupDirectory : customPath;
        }
    }

    public async Task CreateBackupIfDueAsync(IReadOnlyList<Song> songs)
    {
        var settings = _settingsService.Current;
        if (!settings.AutoBackupEnabled)
            return;

        var newest = GetBackupFilesNewestFirst().FirstOrDefault();
        var interval = TimeSpan.FromDays(Math.Max(0, settings.AutoBackupIntervalDays));
        if (newest != null && DateTime.Now - newest.LastWriteTime < interval)
            return;

        await CreateBackupAsync(songs);
    }

    private async Task CreateBackupAsync(IReadOnlyList<Song> songs)
    {
        var directory = BackupDirectory;
        Directory.CreateDirectory(directory);

        var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
        var backupPath = Path.Combine(directory, $"{_backupFilePrefix}{timestamp}{_backupFileExtension}");

        var data = new SongData { Songs = [.. songs] };
        await AtomicFile.WriteAsync(backupPath, stream => JsonSerializer.SerializeAsync(stream, data, _jsonOptions));
        _loggingService.Information($"Created backup: {backupPath}");

        DeleteOldBackups();
    }

    public async Task<List<Song>?> RestoreLatestBackupAsync()
    {
        var latest = GetBackupFilesNewestFirst().FirstOrDefault();
        if (latest == null)
            return null;

        await using var stream = latest.OpenRead();
        var result = await SongDataReader.ReadAsync(stream);

        _loggingService.Information($"Restored from backup: {latest.FullName}");
        return result.Songs;
    }

    // Ordered by write time rather than creation time: Windows file system tunneling can hand a
    // recreated file the creation time of one deleted moments earlier.
    private List<FileInfo> GetBackupFilesNewestFirst()
    {
        var directory = new DirectoryInfo(BackupDirectory);
        if (!directory.Exists)
            return [];

        return directory
            .EnumerateFiles($"{_backupFilePrefix}*{_backupFileExtension}")
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .ToList();
    }

    public IReadOnlyList<FileInfo> GetBackupsNewestFirst() => GetBackupFilesNewestFirst();

    public int PruneBackups(int keepCount)
    {
        var keep = Math.Max(0, keepCount);
        var deleted = 0;

        foreach (var stale in GetBackupFilesNewestFirst().Skip(keep))
        {
            try
            {
                stale.Delete();
                deleted++;
                _loggingService.Information($"Deleted old backup: {stale.Name}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _loggingService.Warning($"Failed to delete old backup {stale.Name}: {ex.Message}");
            }
        }

        return deleted;
    }

    private void DeleteOldBackups()
    {
        PruneBackups(_backupsToKeep);
    }
}
