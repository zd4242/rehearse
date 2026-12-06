using System.Threading;
using Rehearse.Models;

namespace Rehearse.Services.Contracts;

public interface IVideoWaveformService
{
    Task<AudioWaveform?> GetLocalWaveformAsync(
        Guid videoId,
        string videoPath,
        TimeSpan duration,
        CancellationToken cancellationToken);

    void DeleteCachedWaveform(Guid videoId);
    void ClearAllCache();
}
