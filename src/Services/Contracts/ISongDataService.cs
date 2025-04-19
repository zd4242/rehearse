using System.Collections.Generic;
using SongLibrary.Models;

namespace SongLibrary.Services.Contracts;

public interface ISongDataService
{
    Task<IEnumerable<Song>> LoadSongsAsync();
    Task SaveSongAsync(Song song, bool showSuccessNotification = true);
    Task DeleteSongAsync(Song song);
    Task<Song?> GetSongByIdAsync(Guid id);
}