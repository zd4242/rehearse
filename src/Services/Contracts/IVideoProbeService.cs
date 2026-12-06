using System.Threading;
using Rehearse.Models.Storage;

namespace Rehearse.Services.Contracts;

public interface IVideoProbeService
{
    Task<VideoTechnicalMetadata?> ProbeVideoAsync(
        Guid videoId,
        string videoPath,
        CancellationToken cancellationToken = default);

    void DeleteCachedMetadata(Guid videoId);
    void ClearAllCache();
}
