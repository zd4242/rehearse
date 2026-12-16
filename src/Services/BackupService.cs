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
    private const string _preUpdateDirectoryName = "PreUpdate";
    private const string _preUpdateManifestName = "manifest.json";

    private readonly string _defaultBackupDirectory;
    private readonly AppDataPaths _paths;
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
        _paths = paths;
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

    public async Task<string?> CreatePreUpdateBackupAsync(string fromVersion, string toVersion)
    {
        string[] sources = [_paths.SongsFilePath, _paths.SongStateFilePath, _paths.SettingsFilePath];
        var existing = sources.Where(File.Exists).ToList();
        if (existing.Count == 0)
            return null;

        var name = $"v{SafeName(fromVersion)}_to_v{SafeName(toVersion)}_{DateTime.Now:yyyyMMdd_HHmmss}";
        var directory = Path.Combine(BackupDirectory, _preUpdateDirectoryName, name);
        Directory.CreateDirectory(directory);

        // Raw copies, so the snapshot holds exactly what this version wrote before the next one reads it.
        foreach (var source in existing)
            await CopyFileAsync(source, Path.Combine(directory, Path.GetFileName(source)));

        var manifest = new PreUpdateManifest(fromVersion, toVersion, DateTime.UtcNow, [.. existing.Select(Path.GetFileName)!]);
        await AtomicFile.WriteAsync(Path.Combine(directory, _preUpdateManifestName),
            stream => JsonSerializer.SerializeAsync(stream, manifest, _jsonOptions));

        _loggingService.Information($"Created pre-update backup: {directory}");
        return directory;
    }

    public IReadOnlyList<PreUpdateBackupInfo> GetPreUpdateBackupsNewestFirst()
    {
        var root = new DirectoryInfo(Path.Combine(BackupDirectory, _preUpdateDirectoryName));
        if (!root.Exists)
            return [];

        return root.EnumerateDirectories()
            .Select(ToPreUpdateInfo)
            .OrderByDescending(info => info.CreatedAtLocal)
            .ToList();
    }

    private PreUpdateBackupInfo ToPreUpdateInfo(DirectoryInfo directory)
    {
        string? from = null;
        string? to = null;
        try
        {
            var manifestPath = Path.Combine(directory.FullName, _preUpdateManifestName);
            if (File.Exists(manifestPath))
            {
                var manifest = JsonSerializer.Deserialize<PreUpdateManifest>(File.ReadAllText(manifestPath), _jsonOptions);
                from = manifest?.FromVersion;
                to = manifest?.ToVersion;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            _loggingService.Warning($"Could not read the manifest of {directory.Name}: {ex.Message}");
        }

        var bytes = directory.EnumerateFiles().Sum(f => f.Length);
        return new PreUpdateBackupInfo(directory.FullName, directory.Name, from, to, directory.CreationTime, bytes);
    }

    private static async Task CopyFileAsync(string source, string destination)
    {
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        await using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);
        await input.CopyToAsync(output);
    }

    private static string SafeName(string version) =>
        string.Concat(version.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' ? c : '_'));

    private sealed record PreUpdateManifest(string FromVersion, string ToVersion, DateTime CreatedAtUtc, string[] Files);
}
