using System.Threading;
using Rehearse.Enums;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Models.Storage;

namespace Rehearse.Services.Contracts;

public interface IStorageAnalysisService
{
    Task<StorageSnapshot> ScanAsync(CancellationToken cancellationToken = default);
    Task<StorageCleanupResult> DeleteOrphanedFilesAsync(IEnumerable<OrphanedFileInfo> files);
    Task<long> ClearCacheAsync(CacheCategory category);
    long ClearVideoCache(Guid videoId);
    long ClearSongCache(Song song);
    Task<long> DeleteLocalVideoAsync(Song song, LocalVideoMedia localVideo);
    Task<long> SwitchLocalVideoToYouTubeAsync(Song song, LocalVideoMedia localVideo, string youTubeUrl);
    Task<long> DeleteTablatureAsync(Song song, TablatureMedia tablature);
    Task<long> DeleteSongAsync(Song song);
}
