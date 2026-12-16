using Rehearse.Models;
using Rehearse.Services.Contracts;
using System.Threading;

namespace Rehearse.Services;

public sealed class VideoStoryboardService : IVideoStoryboardService, IDisposable
{
    private readonly LocalVideoStoryboardProvider _localProvider;
    private readonly YouTubeStoryboardProvider _youTubeProvider;

    public VideoStoryboardService(ILoggingService loggingService, IFfmpegPathService? ffmpegPaths = null)
        : this(loggingService, AppDataPaths.Default, ffmpegPaths)
    {
    }

    public VideoStoryboardService(ILoggingService loggingService, AppDataPaths paths, IFfmpegPathService? ffmpegPaths = null)
    {
        _localProvider = new LocalVideoStoryboardProvider(loggingService, paths.StoryboardsCacheDirectory, ffmpegPaths);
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

    public void ClearAllCache() =>
        _localProvider.ClearAllCache();

    public void Dispose()
    {
        _youTubeProvider.Dispose();
    }
}
