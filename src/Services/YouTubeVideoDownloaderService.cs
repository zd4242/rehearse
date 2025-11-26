using FFMpegCore;
using System.IO;
using Rehearse.Services.Contracts;
using YoutubeExplode;
using YoutubeExplode.Videos.Streams;
using YoutubeExplode.Videos;

namespace Rehearse.Services;

public class YouTubeVideoDownloaderService(
    INotificationService notificationService,
    ILoggingService loggingService,
    IVideoStorageService videoStorageService) : IYouTubeVideoDownloaderService
{
    private readonly YoutubeClient _youtubeClient = new();

    public async Task<StreamManifest?> GetStreamManifestAsync(string videoUrl)
    {
        try
        {
            return await _youtubeClient.Videos.Streams.GetManifestAsync(videoUrl);
        }
        catch (Exception ex)
        {
            loggingService.Error($"Failed to get stream manifest for {videoUrl}: {ex.Message}", ex);
            notificationService.ShowError("Could not retrieve video information.");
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
            loggingService.Error($"Failed to get video info for {videoUrl}: {ex.Message}", ex);
            // We don't show a notification here to allow the caller to handle the UI state (like showing an error message in the modal)
            return null;
        }
    }

    public async Task<string?> DownloadAndMuxVideoAsync(IVideoStreamInfo videoStream, IAudioStreamInfo audioStream, Guid videoId, IProgress<double>? progress = null)
    {
        var tempVideoPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.{videoStream.Container}");
        var tempAudioPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.{audioStream.Container}");
        
        var finalFilePath = videoStorageService.GetVideoPath(videoId);

        try
        {
            notificationService.ShowInformation("Downloading video and audio streams...");

            // This progress reporting logic remains the same
            var totalSize = videoStream.Size.MegaBytes + audioStream.Size.MegaBytes;
            double videoProgress = 0;
            double audioProgress = 0;

            var videoProgressHandler = new Progress<double>(p =>
            {
                videoProgress = p;
                var combinedProgress = ((videoProgress * videoStream.Size.MegaBytes) + (audioProgress * audioStream.Size.MegaBytes)) / totalSize;
                progress?.Report(combinedProgress * 0.95);
            });

            var audioProgressHandler = new Progress<double>(p =>
            {
                audioProgress = p;
                var combinedProgress = ((videoProgress * videoStream.Size.MegaBytes) + (audioProgress * audioStream.Size.MegaBytes)) / totalSize;
                progress?.Report(combinedProgress * 0.95);
            });

            await _youtubeClient.Videos.Streams.DownloadAsync(videoStream, tempVideoPath, videoProgressHandler);
            await _youtubeClient.Videos.Streams.DownloadAsync(audioStream, tempAudioPath, audioProgressHandler);

            notificationService.ShowInformation("Merging video and audio...");
            progress?.Report(0.98);

            // Ensures FFmpeg binaries are available, downloading them if necessary.
            // GlobalFFOptions.Configure(new FFOptions { BinaryFolder = "./ffmpeg", AutomaticallyDownloadBinaries = true });

            var arguments = FFMpegArguments
                .FromFileInput(tempVideoPath)
                .AddFileInput(tempAudioPath)
                .OutputToFile(finalFilePath, true, options => options
                    .WithVideoCodec("copy")
                    .WithAudioCodec("copy"));

            var success = await arguments.ProcessAsynchronously();
            if (!success)
            {
                var errorMessage = "FFmpeg failed to merge video and audio.";
                loggingService.Error(errorMessage);
                notificationService.ShowError(errorMessage);
                return null;
            }

            progress?.Report(1.0);
            return finalFilePath;
        }
        catch (Exception ex)
        {
            var errorMessage = $"Failed to download and mux video: {ex.Message}";
            loggingService.Error(errorMessage, ex);
            notificationService.ShowError(errorMessage);
            return null;
        }
        finally
        {
            if (File.Exists(tempVideoPath))
                File.Delete(tempVideoPath);

            if (File.Exists(tempAudioPath))
                File.Delete(tempAudioPath);
        }
    }
}