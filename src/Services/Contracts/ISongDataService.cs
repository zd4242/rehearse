using SongLibrary.Models;

namespace SongLibrary.Services.Contracts;

public interface ISongDataService
{
    IObservable<IReadOnlyList<Song>> SongsUpdated { get; }

    Task<IEnumerable<Song>> LoadSongsAsync();
    Task SaveSongAsync(Song song, bool showSuccessNotification = true);
    Task DeleteSongAsync(Song song);
    Task<Song?> GetSongByIdAsync(Guid id);
}