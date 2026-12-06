using System.IO;
using Rehearse.Models;

namespace Rehearse.Services.Contracts;

public interface IBackupService
{
    string BackupDirectory { get; }

    /// <summary>
    /// Writes a backup if automatic backups are enabled and the newest existing backup is older
    /// than the configured interval.
    /// </summary>
    Task CreateBackupIfDueAsync(IReadOnlyList<Song> songs);

    /// <summary>
    /// Loads the most recent backup, migrating it to the current format. Returns null when no backup exists.
    /// </summary>
    Task<List<Song>?> RestoreLatestBackupAsync();

    IReadOnlyList<FileInfo> GetBackupsNewestFirst();

    int PruneBackups(int keepCount);
}
