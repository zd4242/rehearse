using Rehearse.Enums;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services;
using Rehearse.Tests.Fakes;

namespace Rehearse.Tests;

public sealed class StorageAnalysisServiceTests : IDisposable
{
    private readonly string _rootDir = Path.Combine(Path.GetTempPath(), "RehearseTests", Guid.NewGuid().ToString());
    private readonly AppDataPaths _paths;
    private readonly FakeLoggingService _logging = new();
    private readonly FakeSettingsService _settings = new();
    private readonly FakeNotificationService _notifications = new();
    private readonly FakeSongStateService _songState = new();
    private readonly MediaLinkService _mediaLink = new();
    private readonly BackupService _backupService;
    private readonly VideoStoryboardService _storyboardService;
    private readonly LocalVideoThumbnailProvider _thumbnailService;
    private readonly LocalVideoWaveformProvider _waveformService;
    private readonly VideoProbeService _probeService;
    private readonly FileVideoStorageService _videoStorage;
    private readonly FileImageStorageService _imageStorage;
    private readonly JsonSongDataService _songDataService;
    private readonly StorageAnalysisService _storageService;

    public StorageAnalysisServiceTests()
    {
        _paths = new AppDataPaths(_rootDir);
        _settings.Current.AutoBackupEnabled = false;
        _backupService = new BackupService(_logging, _settings, _paths);
        _storyboardService = new VideoStoryboardService(_logging, _paths);
        _thumbnailService = new LocalVideoThumbnailProvider(_logging, _paths.ThumbnailsCacheDirectory);
        _waveformService = new LocalVideoWaveformProvider(_logging, _paths.WaveformsCacheDirectory);
        _probeService = new VideoProbeService(_logging, _paths);
        _videoStorage = new FileVideoStorageService(_storyboardService, _waveformService, _thumbnailService, _probeService, _paths);
        _imageStorage = new FileImageStorageService(_logging, _paths);
        _songDataService = new JsonSongDataService(
            _notifications, _logging, _backupService, _mediaLink, _songState, _videoStorage, _imageStorage, _paths);
        _storageService = new StorageAnalysisService(
            _songDataService,
            _songState,
            _videoStorage,
            _imageStorage,
            _storyboardService,
            _thumbnailService,
            _waveformService,
            _probeService,
            _backupService,
            _mediaLink,
            _logging,
            _paths);
    }

    public void Dispose()
    {
        _storyboardService.Dispose();
        if (Directory.Exists(_rootDir))
            Directory.Delete(_rootDir, recursive: true);
    }

    [Fact]
    public async Task ScanDetectsReferencedSizesOrphanedFilesAndMissingFiles()
    {
        var refVideoId = Guid.NewGuid();
        var missingVideoId = Guid.NewGuid();
        var refImageId = Guid.NewGuid();
        var missingImageId = Guid.NewGuid();
        var orphanVideoId = Guid.NewGuid();
        var orphanImageId = Guid.NewGuid();

        File.WriteAllBytes(_videoStorage.GetVideoPath(refVideoId), new byte[2000]);
        File.WriteAllBytes(_videoStorage.GetVideoPath(orphanVideoId), new byte[5000]);
        File.WriteAllBytes(_imageStorage.GetImagePath(refImageId), new byte[800]);
        File.WriteAllBytes(_imageStorage.GetImagePath(orphanImageId), new byte[900]);
        File.WriteAllBytes(Path.Combine(_paths.StoryboardsCacheDirectory, $"{refVideoId}.jpg"), new byte[300]);

        var song = new Song { Title = "Test Song" };
        song.Media.Add(new LocalVideoMedia { VideoId = refVideoId, Title = "Ref Video", VideoQualityLabel = "1080p", VideoHeight = 1080 });
        song.Media.Add(new LocalVideoMedia { VideoId = missingVideoId, Title = "Missing Video" });
        song.Media.Add(new TablatureMedia { Title = "Tabs", ImageIds = [refImageId, missingImageId] });
        await _songDataService.SaveSongAsync(song);

        var snapshot = await _storageService.ScanAsync();

        Assert.Equal(2000, snapshot.LocalVideosBytes);
        Assert.Equal(1, snapshot.LocalVideosCount);
        Assert.Equal(800, snapshot.TablatureImagesBytes);
        Assert.Equal(1, snapshot.TablatureImagesCount);
        Assert.Equal(300, snapshot.StoryboardCacheBytes);
        Assert.Equal(5900, snapshot.OrphanedBytes);
        Assert.Equal(2, snapshot.OrphanedFiles.Count);
        Assert.Equal(2, snapshot.MissingFileCount);

        var cleanup = await _storageService.DeleteOrphanedFilesAsync(snapshot.OrphanedFiles);
        Assert.Equal(2, cleanup.DeletedFileCount);
        Assert.Equal(5900, cleanup.BytesFreed);
        Assert.False(File.Exists(_videoStorage.GetVideoPath(orphanVideoId)));
        Assert.False(File.Exists(_imageStorage.GetImagePath(orphanImageId)));
        Assert.True(File.Exists(_videoStorage.GetVideoPath(refVideoId)));
    }

    [Fact]
    public async Task SwitchLocalVideoToYouTubePreservesLoopsAndDeletesLocalFile()
    {
        var videoId = Guid.NewGuid();
        File.WriteAllBytes(_videoStorage.GetVideoPath(videoId), new byte[4096]);

        var localVideo = new LocalVideoMedia
        {
            VideoId = videoId,
            Title = "Video (Local)",
            SourceYouTubeUrl = "https://youtu.be/dQw4w9WgXcQ"
        };
        localVideo.Items.Add(new LoopSection { Name = "Chorus", StartTime = TimeSpan.FromSeconds(10), EndTime = TimeSpan.FromSeconds(30) });

        var song = new Song { Title = "Practice Song" };
        song.Media.Add(localVideo);
        await _songDataService.SaveSongAsync(song);

        var freed = await _storageService.SwitchLocalVideoToYouTubeAsync(song, localVideo, "https://youtu.be/dQw4w9WgXcQ");

        Assert.Equal(4096, freed);
        Assert.False(File.Exists(_videoStorage.GetVideoPath(videoId)));
        var ytTab = Assert.IsType<YouTubeVideoMedia>(Assert.Single(song.Media));
        Assert.Equal("https://youtu.be/dQw4w9WgXcQ", ytTab.YouTubeUrl);
        var section = Assert.IsType<LoopSection>(Assert.Single(ytTab.Items));
        Assert.Equal("Chorus", section.Name);
    }

    [Fact]
    public async Task SwitchLinkedLocalVideoToYouTubeKeepsPartnerTabAndLoops()
    {
        var videoId = Guid.NewGuid();
        File.WriteAllBytes(_videoStorage.GetVideoPath(videoId), new byte[2048]);

        var ytTab = new YouTubeVideoMedia { Title = "YT Video", YouTubeUrl = "https://youtu.be/abc123" };
        ytTab.Items.Add(new LoopSection { Name = "Solo", StartTime = TimeSpan.FromSeconds(60), EndTime = TimeSpan.FromSeconds(90) });
        var localTab = new LocalVideoMedia { VideoId = videoId, Title = "Local Video" };
        _mediaLink.Link(ytTab, localTab);

        var song = new Song { Title = "Linked Song" };
        song.Media.Add(ytTab);
        song.Media.Add(localTab);
        await _songDataService.SaveSongAsync(song);

        var freed = await _storageService.SwitchLocalVideoToYouTubeAsync(song, localTab, ytTab.YouTubeUrl!);

        Assert.Equal(2048, freed);
        Assert.False(File.Exists(_videoStorage.GetVideoPath(videoId)));
        var remaining = Assert.IsType<YouTubeVideoMedia>(Assert.Single(song.Media));
        Assert.Null(remaining.LinkedMediaId);
        Assert.Equal("Solo", Assert.IsType<LoopSection>(Assert.Single(remaining.Items)).Name);
    }

    [Fact]
    public async Task DeletingSongCleansUpItsVideosImagesAndCachesWithoutTouchingOtherSongs()
    {
        var song1VideoId = Guid.NewGuid();
        var song1ImageId = Guid.NewGuid();
        var song2VideoId = Guid.NewGuid();
        var song2ImageId = Guid.NewGuid();

        File.WriteAllBytes(_videoStorage.GetVideoPath(song1VideoId), new byte[1024]);
        File.WriteAllBytes(_imageStorage.GetImagePath(song1ImageId), new byte[512]);
        File.WriteAllBytes(Path.Combine(_paths.WaveformsCacheDirectory, $"{song1VideoId}.wf"), new byte[128]);
        File.WriteAllBytes(_videoStorage.GetVideoPath(song2VideoId), new byte[1024]);
        File.WriteAllBytes(_imageStorage.GetImagePath(song2ImageId), new byte[512]);

        var song1 = new Song { Title = "Delete Me" };
        song1.Media.Add(new LocalVideoMedia { VideoId = song1VideoId });
        song1.Media.Add(new TablatureMedia { ImageIds = [song1ImageId] });

        var song2 = new Song { Title = "Keep Me" };
        song2.Media.Add(new LocalVideoMedia { VideoId = song2VideoId });
        song2.Media.Add(new TablatureMedia { ImageIds = [song2ImageId] });

        await _songDataService.SaveSongAsync(song1);
        await _songDataService.SaveSongAsync(song2);

        await _songDataService.DeleteSongAsync(song1);

        Assert.False(File.Exists(_videoStorage.GetVideoPath(song1VideoId)));
        Assert.False(File.Exists(_imageStorage.GetImagePath(song1ImageId)));
        Assert.False(File.Exists(Path.Combine(_paths.WaveformsCacheDirectory, $"{song1VideoId}.wf")));
        Assert.True(File.Exists(_videoStorage.GetVideoPath(song2VideoId)));
        Assert.True(File.Exists(_imageStorage.GetImagePath(song2ImageId)));
    }

    [Fact]
    public async Task ClearCacheRemovesSelectedCacheCategoryOnly()
    {
        var videoId = Guid.NewGuid();
        var sbFile = Path.Combine(_paths.StoryboardsCacheDirectory, $"{videoId}.jpg");
        var wfFile = Path.Combine(_paths.WaveformsCacheDirectory, $"{videoId}.wf");
        File.WriteAllBytes(sbFile, new byte[600]);
        File.WriteAllBytes(wfFile, new byte[400]);

        var freed = await _storageService.ClearCacheAsync(CacheCategory.Storyboards);

        Assert.Equal(600, freed);
        Assert.False(File.Exists(sbFile));
        Assert.True(File.Exists(wfFile));
    }
}
