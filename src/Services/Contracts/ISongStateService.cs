using Rehearse.Models;

namespace Rehearse.Services.Contracts;

public interface ISongStateService
{
    IObservable<bool> HasSavedStates { get; }

    Task LoadAsync();
    SongState? GetSongState(Guid songId);
    void UpdateSongState(Guid songId, Action<SongState> mutate);
    void RemoveSongState(Guid songId);
    void RemoveMediaState(Guid songId, Guid mediaId);
    void PruneOrphans(IEnumerable<Song> songs);
    Task FlushAsync();
    void FlushSynchronously();
    Task ClearAllAsync();
}
