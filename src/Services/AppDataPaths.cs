using System.IO;

namespace Rehearse.Services;

public sealed class AppDataPaths
{
    public const string AppDataFolderName = "Rehearse";

    public static AppDataPaths Default { get; } = new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppDataFolderName));

    public string RootDirectory { get; }
    public string VideosDirectory { get; }
    public string ImagesDirectory { get; }
    public string CacheDirectory { get; }
    public string StoryboardsCacheDirectory { get; }
    public string ThumbnailsCacheDirectory { get; }
    public string WaveformsCacheDirectory { get; }
    public string VideoMetaCacheDirectory { get; }
    public string DefaultBackupsDirectory { get; }
    public string SongsFilePath { get; }
    public string SongStateFilePath { get; }
    public string SettingsFilePath { get; }
    public string StartupErrorLogPath { get; }

    public AppDataPaths(string rootDirectory)
    {
        RootDirectory = rootDirectory;
        VideosDirectory = Path.Combine(rootDirectory, "Videos");
        ImagesDirectory = Path.Combine(rootDirectory, "Images");
        CacheDirectory = Path.Combine(rootDirectory, "Cache");
        StoryboardsCacheDirectory = Path.Combine(CacheDirectory, "Storyboards");
        ThumbnailsCacheDirectory = Path.Combine(CacheDirectory, "Thumbnails");
        WaveformsCacheDirectory = Path.Combine(CacheDirectory, "Waveforms");
        VideoMetaCacheDirectory = Path.Combine(CacheDirectory, "VideoMeta");
        DefaultBackupsDirectory = Path.Combine(rootDirectory, "Backups");
        SongsFilePath = Path.Combine(rootDirectory, "songs.json");
        SongStateFilePath = Path.Combine(rootDirectory, "song-state.json");
        SettingsFilePath = Path.Combine(rootDirectory, "settings.json");
        StartupErrorLogPath = Path.Combine(rootDirectory, "startup-error.log");
    }
}
