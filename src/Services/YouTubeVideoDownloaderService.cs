using System.IO;
using System.Threading;
using FFMpegCore;
using Rehearse.Services.Contracts;
using YoutubeExplode;
using YoutubeExplode.Videos;
using YoutubeExplode.Videos.Streams;

namespace Rehearse.Services;

public class YouTubeVideoDownloaderService(
    ILoggingService loggingService,
    IVideoStorageService videoStorageService,
    IFfmpegPathService? ffmpegPaths = null) : IYouTubeVideoDownloaderService
{
    // Share of the reported progress given to downloading; the remainder covers muxing.
    private const double _downloadProgressShare = 0.95;

    private readonly YoutubeClient _youtubeClient = new();

    public async Task<StreamManifest?> GetStreamManifestAsync(string videoUrl)
    {
        try
        {
            return await _youtubeClient.Videos.Streams.GetManifestAsync(videoUrl);
        }
        catch (Exception ex)
        {
            loggingService.Error($"Failed to get stream manifest for {videoUrl}", ex);
            return null;
        }
    }

    public async Task<IVideo?> GetVideoInfoAsync(string videoUrl)
    {
        try
        {
            return await _youtubeClient.Videos.GetAsync(videoUrl);
        }
        catch (Exception ex)
        {
            loggingService.Error($"Failed to get video info for {videoUrl}", ex);
            return null;
        }
    }

    public async Task DownloadAndMuxVideoAsync(
        IVideoStreamInfo videoStream,
        IAudioStreamInfo audioStream,
        Guid videoId,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var tempVideoPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.{videoStream.Container}");
        var tempAudioPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.{audioStream.Container}");
        var finalFilePath = videoStorageService.GetVideoPath(videoId);
        var succeeded = false;

        try
        {
            var totalSize = videoStream.Size.MegaBytes + audioStream.Size.MegaBytes;
            double videoProgress = 0;
            double audioProgress = 0;

            void ReportDownloadProgress()
            {
                var combined = (videoProgress * videoStream.Size.MegaBytes + audioProgress * audioStream.Size.MegaBytes) / totalSize;
                progress?.Report(combined * _downloadProgressShare);
            }

            await _youtubeClient.Videos.Streams.DownloadAsync(
                videoStream, tempVideoPath, new Progress<double>(p => { videoProgress = p; ReportDownloadProgress(); }), cancellationToken);
            await _youtubeClient.Videos.Streams.DownloadAsync(
                audioStream, tempAudioPath, new Progress<double>(p => { audioProgress = p; ReportDownloadProgress(); }), cancellationToken);

            progress?.Report(0.98);

            var muxed = await FFMpegArguments
                .FromFileInput(tempVideoPath)
                .AddFileInput(tempAudioPath)
                .OutputToFile(finalFilePath, true, options => options
                    .WithVideoCodec("copy")
                    .WithAudioCodec("copy"))
                .CancellableThrough(cancellationToken)
                .ProcessAsynchronously(true, new FFOptions { BinaryFolder = (ffmpegPaths ?? FfmpegPathService.PathOnly).BinaryFolder });

            cancellationToken.ThrowIfCancellationRequested();
            if (!muxed)
                throw new InvalidOperationException("FFmpeg failed to merge the video and audio streams.");

            progress?.Report(1.0);
            succeeded = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            loggingService.Error($"Failed to download and mux video {videoId}", ex);
            throw;
        }
        finally
        {
            DeleteIfExists(tempVideoPath);
            DeleteIfExists(tempAudioPath);

            if (!succeeded)
                DeleteIfExists(finalFilePath);
        }
    }

    public async Task DownloadVideoStreamAsync(
        IVideoStreamInfo videoStream,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var succeeded = false;

        try
        {
            await _youtubeClient.Videos.Streams.DownloadAsync(
                videoStream, destinationPath, progress, cancellationToken);
            succeeded = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            loggingService.Error($"Failed to download video stream to {destinationPath}", ex);
            throw;
        }
        finally
        {
            if (!succeeded)
                DeleteIfExists(destinationPath);
        }
    }

    private void DeleteIfExists(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            loggingService.Warning($"Failed to delete {path}: {ex.Message}");
        }
    }
}
