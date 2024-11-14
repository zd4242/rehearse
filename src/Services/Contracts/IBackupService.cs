using System;
using System.Threading.Tasks;
using System.Collections.Generic;
using SongLibrary.Models;

namespace SongLibrary.Services.Contracts;

public interface IBackupService
{
    Task CreateBackupAsync(IEnumerable<Song> songs);
    Task<IEnumerable<Song>?> RestoreFromBackupAsync(string backupFileName);
    Task<Dictionary<string, DateTime>> GetAvailableBackupsAsync();
    Task DeleteOldBackupsAsync(int keepCount = 5);
}