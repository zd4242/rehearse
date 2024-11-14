using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Collections.Generic;
using SongLibrary.Models;
using SongLibrary.Services.Contracts;

namespace SongLibrary.Services;

public class BackupService : IBackupService
{
    private readonly string _backupDirectory;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly ILoggingService _loggingService;
    private const string BackupFolderName = "Backups";
    private const string BackupFilePrefix = "songs_backup_";
    private const string BackupFileExtension = ".json";

    public BackupService(ILoggingService loggingService)
    {
        _loggingService = loggingService;
        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = true
        };

        // Create backup directory within app data folder
        string appDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SongLibrary"
        );
        _backupDirectory = Path.Combine(appDataPath, BackupFolderName);
        Directory.CreateDirectory(_backupDirectory);
    }

    public async Task CreateBackupAsync(IEnumerable<Song> songs)
    {
        try
        {
            var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var backupFileName = $"{BackupFilePrefix}{timestamp}{BackupFileExtension}";
            var backupPath = Path.Combine(_backupDirectory, backupFileName);

            using var stream = File.Create(backupPath);
            await JsonSerializer.SerializeAsync(stream, songs, _jsonOptions);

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

            using var stream = File.OpenRead(backupPath);
            var songs = await JsonSerializer.DeserializeAsync<IEnumerable<Song>>(stream, _jsonOptions);
            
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
            var backupFiles = Directory.GetFiles(_backupDirectory, $"{BackupFilePrefix}*{BackupFileExtension}");
            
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