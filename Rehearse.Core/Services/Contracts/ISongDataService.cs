using Rehearse.Enums;
using Rehearse.Models;

namespace Rehearse.Services.Contracts;

/// <param name="MigratedFrom">The format the data file was upgraded from, if it was not already current.</param>
/// <param name="RestoredFromBackup">Whether the data file was unreadable and the songs came from the latest backup.</param>
public sealed record SongLoadResult(IReadOnlyList<Song> Songs, SongVersion? MigratedFrom, bool RestoredFromBackup);

public interface ISongDataService
{
    IObservable<IReadOnlyList<Song>> SongsUpdated { get; }

    IReadOnlyList<Song> GetCachedSongs();
    Task<SongLoadResult> LoadSongsAsync();
    Task SaveSongAsync(Song song);
    Task DeleteSongAsync(Song song);
}
