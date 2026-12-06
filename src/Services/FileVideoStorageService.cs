using System.IO;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

public class FileVideoStorageService : IVideoStorageService
{
    private readonly IVideoStoryboardService _storyboardService;
    private readonly IVideoWaveformService _waveformService;
    private readonly IVideoThumbnailService _thumbnailService;
    private readonly IVideoProbeService _videoProbeService;
    private readonly string _videoStorageDirectoryPath;

    public FileVideoStorageService(
        IVideoStoryboardService storyboardService,
        IVideoWaveformService waveformService,
        IVideoThumbnailService thumbnailService,
        IVideoProbeService videoProbeService,
        AppDataPaths? paths = null)
    {
        _storyboardService = storyboardService;
        _waveformService = waveformService;
        _thumbnailService = thumbnailService;
        _videoProbeService = videoProbeService;

        _videoStorageDirectoryPath = (paths ?? AppDataPaths.Default).VideosDirectory;
        Directory.CreateDirectory(_videoStorageDirectoryPath);
    }

    public string GetVideoPath(Guid videoId)
    {
        return Path.Combine(_videoStorageDirectoryPath, $"{videoId}.mp4");
    }

    public void DeleteVideo(Guid videoId)
    {
        var path = GetVideoPath(videoId);
        if (File.Exists(path))
            File.Delete(path);

        _storyboardService.DeleteCachedStoryboard(videoId);
        _waveformService.DeleteCachedWaveform(videoId);
        _thumbnailService.DeleteCachedThumbnail(videoId);
        _videoProbeService.DeleteCachedMetadata(videoId);
    }

    public async Task ImportVideoAsync(string sourceFilePath, Guid newVideoId)
    {
        var destinationPath = GetVideoPath(newVideoId);

        // Run on background thread to prevent UI freeze during large file copy
        await Task.Run(() =>
        {
            File.Copy(sourceFilePath, destinationPath, overwrite: true);
        });
    }
}