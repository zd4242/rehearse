using System.Threading;
using YoutubeExplode.Videos;
using YoutubeExplode.Videos.Streams;

namespace Rehearse.Services.Contracts;

public interface IYouTubeVideoDownloaderService
{
    Task<StreamManifest?> GetStreamManifestAsync(string videoUrl);
    Task<IVideo?> GetVideoInfoAsync(string videoUrl);

    /// <summary>
    /// Downloads the two streams and muxes them into the stored video for <paramref name="videoId"/>.
    /// Throws on failure or cancellation, leaving no partial video behind.
    /// </summary>
    Task DownloadAndMuxVideoAsync(
        IVideoStreamInfo videoStream,
        IAudioStreamInfo audioStream,
        Guid videoId,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);
}