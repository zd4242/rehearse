using System.Collections.Generic;
using System.Threading.Tasks;
using SongLibrary.Models;

namespace SongLibrary.Services.Contracts;

public interface ISongDataService
{
    Task<IEnumerable<Song>> LoadSongsAsync();
    Task SaveSongsAsync(IEnumerable<Song> songs);
}