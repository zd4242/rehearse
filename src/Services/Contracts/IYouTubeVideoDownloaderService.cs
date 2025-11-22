using YoutubeExplode.Videos;
using YoutubeExplode.Videos.Streams;

namespace Rehearse.Services.Contracts;

public interface IYouTubeVideoDownloaderService
{
    Task<StreamManifest?> GetStreamManifestAsync(string videoUrl);
    Task<string?> DownloadAndMuxVideoAsync(IVideoStreamInfo videoStream, IAudioStreamInfo audioStream, Guid videoId, IProgress<double>? progress = null);
    public Task<IVideo?> GetVideoInfoAsync(string videoUrl);

}