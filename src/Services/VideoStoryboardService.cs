using Rehearse.Models;
using Rehearse.Services.Contracts;
using System.Threading;

namespace Rehearse.Services;

public sealed class VideoStoryboardService : IVideoStoryboardService, IDisposable
{
    private readonly LocalVideoStoryboardProvider _localProvider;
    private readonly YouTubeStoryboardProvider _youTubeProvider;

    public VideoStoryboardService(ILoggingService loggingService)
    {
        _localProvider = new LocalVideoStoryboardProvider(loggingService);
        _youTubeProvider = new YouTubeStoryboardProvider(loggingService);
    }

    public Task<VideoStoryboard?> GetLocalStoryboardAsync(
        Guid videoId,
        string videoPath,
        TimeSpan duration,
        CancellationToken cancellationToken = default) =>
        _localProvider.GetStoryboardAsync(videoId, videoPath, duration, cancellationToken);

    public Task<VideoStoryboard?> GetYouTubeStoryboardAsync(
        string videoId,
        TimeSpan duration,
        CancellationToken cancellationToken = default) =>
        _youTubeProvider.GetStoryboardAsync(videoId, duration, cancellationToken);

    public void DeleteCachedStoryboard(Guid videoId) =>
        _localProvider.DeleteCachedStoryboard(videoId);

    public void Dispose()
    {
        _youTubeProvider.Dispose();
    }
}
