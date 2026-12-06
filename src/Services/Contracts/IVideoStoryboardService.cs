using Rehearse.Models;
using System.Threading;

namespace Rehearse.Services.Contracts;

public interface IVideoStoryboardService
{
    Task<VideoStoryboard?> GetLocalStoryboardAsync(
        Guid videoId,
        string videoPath,
        TimeSpan duration,
        CancellationToken cancellationToken = default);

    Task<VideoStoryboard?> GetYouTubeStoryboardAsync(
        string videoId,
        TimeSpan duration,
        CancellationToken cancellationToken = default);

    void DeleteCachedStoryboard(Guid videoId);
    void ClearAllCache();
}
