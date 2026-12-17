using System.IO;
using System.Threading;

namespace Rehearse.Sync;

/// <summary>
/// Transport-agnostic read-only source for syncing a Rehearse library onto a companion device.
/// </summary>
public interface ISyncSource
{
    Task<SyncManifest> GetManifestAsync(CancellationToken cancellationToken = default);
    Task<byte[]> DownloadSongsJsonAsync(CancellationToken cancellationToken = default);
    Task DownloadImageAsync(Guid imageId, Stream destination, CancellationToken cancellationToken = default);
}
