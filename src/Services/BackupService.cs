using System.IO;
using System.Text.Json;
using Rehearse.Enums;
using Rehearse.Models;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

public class BackupService : IBackupService
{
    private readonly string _backupDirectory;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly ILoggingService _loggingService;
    private const string _backupFolderName = "Backups";
    private const string _backupFilePrefix = "songs_backup_";
    private const string _backupFileExtension = ".json";

    public BackupService(ILoggingService loggingService)
    {
        _loggingService = loggingService;
        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = true
        };

        // Create backup directory within app data folder
        var appDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Rehearse"
        );
        _backupDirectory = Path.Combine(appDataPath, _backupFolderName);
        Directory.CreateDirectory(_backupDirectory);
    }

    public async Task CreateBackupAsync(IEnumerable<Song> songs)
    {
        try
        {
            var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var backupFileName = $"{_backupFilePrefix}{timestamp}{_backupFileExtension}";
            var backupPath = Path.Combine(_backupDirectory, backupFileName);

            var data = new SongData { Songs = [.. songs] };
            using var stream = File.Create(backupPath);
            await JsonSerializer.SerializeAsync(stream, data, _jsonOptions);

            _loggingService.Information($"Created backup: {backupFileName}");
            
            // Clean up old backups
            await DeleteOldBackupsAsync();
        }
        catch (Exception ex)
        {
            _loggingService.Error("Failed to create backup", ex);
            throw;
        }
    }

    public async Task<IEnumerable<Song>?> RestoreFromBackupAsync(string backupFileName)
    {
        try
        {
            var backupPath = Path.Combine(_backupDirectory, backupFileName);
            
            if (!File.Exists(backupPath))
            {
                _loggingService.Error($"Backup file not found: {backupFileName}");
                return null;
            }

            await using var stream = File.OpenRead(backupPath);
            using var doc = await JsonDocument.ParseAsync(stream);
            stream.Position = 0;

            IEnumerable<Song>? songs = DetermineVersion(doc) switch
            {
                SongVersion.V2 => (await JsonSerializer.DeserializeAsync<SongData>(stream, _jsonOptions))?.Songs,
                _              => await JsonSerializer.DeserializeAsync<IEnumerable<Song>>(stream, _jsonOptions)
            };

            _loggingService.Information($"Restored from backup: {backupFileName}");
            return songs;
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Failed to restore from backup: {backupFileName}", ex);
            throw;
        }
    }

    public Task<Dictionary<string, DateTime>> GetAvailableBackupsAsync()
    {
        var backups = new Dictionary<string, DateTime>();
        
        try
        {
            var backupFiles = Directory.GetFiles(_backupDirectory, $"{_backupFilePrefix}*{_backupFileExtension}");
            
            foreach (var file in backupFiles)
            {
                var fileInfo = new FileInfo(file);
                backups.Add(fileInfo.Name, fileInfo.CreationTime);
            }
        }
        catch (Exception ex)
        {
            _loggingService.Error("Failed to get available backups", ex);
            throw;
        }

        return Task.FromResult(backups);
    }

    private static SongVersion DetermineVersion(JsonDocument doc)
    {
        if (doc.RootElement.ValueKind == JsonValueKind.Object
            && doc.RootElement.TryGetProperty(nameof(SongData.Version), out var versionProp)
            && versionProp.TryGetInt32(out var versionInt)
            && Enum.IsDefined(typeof(SongVersion), versionInt))
        {
            return (SongVersion)versionInt;
        }

        return SongVersion.V1;
    }

    public async Task DeleteOldBackupsAsync(int keepCount = 10)
    {
        try
        {
            var backups = await GetAvailableBackupsAsync();
            var orderedBackups = backups.OrderByDescending(x => x.Value).Skip(keepCount);

            foreach (var backup in orderedBackups)
            {
                var filePath = Path.Combine(_backupDirectory, backup.Key);
                File.Delete(filePath);
                _loggingService.Information($"Deleted old backup: {backup.Key}");
            }
        }
        catch (Exception ex)
        {
            _loggingService.Error("Failed to delete old backups", ex);
            throw;
        }
    }
}