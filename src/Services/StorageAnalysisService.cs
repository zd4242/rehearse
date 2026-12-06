using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading;
using Rehearse.Enums;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Models.Storage;
using Rehearse.Services.Contracts;

namespace Rehearse.Services;

public sealed class StorageAnalysisService : IStorageAnalysisService
{
    private const int _maxConcurrentProbes = 4;

    private readonly AppDataPaths _paths;
    private readonly ISongDataService _songDataService;
    private readonly ISongStateService _songStateService;
    private readonly IVideoStorageService _videoStorageService;
    private readonly IImageStorageService _imageStorageService;
    private readonly IVideoStoryboardService _storyboardService;
    private readonly IVideoThumbnailService _thumbnailService;
    private readonly IVideoWaveformService _waveformService;
    private readonly IVideoProbeService _videoProbeService;
    private readonly IBackupService _backupService;
    private readonly IMediaLinkService _mediaLinkService;
    private readonly ILoggingService _loggingService;

    public StorageAnalysisService(
        ISongDataService songDataService,
        ISongStateService songStateService,
        IVideoStorageService videoStorageService,
        IImageStorageService imageStorageService,
        IVideoStoryboardService storyboardService,
        IVideoThumbnailService thumbnailService,
        IVideoWaveformService waveformService,
        IVideoProbeService videoProbeService,
        IBackupService backupService,
        IMediaLinkService mediaLinkService,
        ILoggingService loggingService,
        AppDataPaths? paths = null)
    {
        _paths = paths ?? AppDataPaths.Default;
        _songDataService = songDataService;
        _songStateService = songStateService;
        _videoStorageService = videoStorageService;
        _imageStorageService = imageStorageService;
        _storyboardService = storyboardService;
        _thumbnailService = thumbnailService;
        _waveformService = waveformService;
        _videoProbeService = videoProbeService;
        _backupService = backupService;
        _mediaLinkService = mediaLinkService;
        _loggingService = loggingService;
    }

    public async Task<StorageSnapshot> ScanAsync(CancellationToken cancellationToken = default)
    {
        return await Task.Run(async () =>
        {
            var songs = _songDataService.GetCachedSongs();

            var referencedVideoIds = new HashSet<Guid>();
            var referencedImageIds = new HashSet<Guid>();

            foreach (var song in songs)
            {
                foreach (var video in song.Media.OfType<LocalVideoMedia>())
                {
                    if (video.VideoId != Guid.Empty)
                        referencedVideoIds.Add(video.VideoId);
                }

                foreach (var tab in song.Media.OfType<TablatureMedia>())
                {
                    foreach (var imageId in tab.ImageIds)
                    {
                        if (imageId != Guid.Empty)
                            referencedImageIds.Add(imageId);
                    }
                }
            }

            var orphanedFiles = new List<OrphanedFileInfo>();

            var videoSizesById = ScanGuidDirectory(
                _paths.VideosDirectory, referencedVideoIds, OrphanFileKind.Video, orphanedFiles,
                out var referencedVideoBytes, out var referencedVideoCount);

            var imageSizesById = ScanGuidDirectory(
                _paths.ImagesDirectory, referencedImageIds, OrphanFileKind.TablatureImage, orphanedFiles,
                out var referencedImageBytes, out var referencedImageCount);

            var storyboardCacheById = ScanGuidDirectory(
                _paths.StoryboardsCacheDirectory, referencedVideoIds, OrphanFileKind.StoryboardCache, orphanedFiles,
                out var storyboardCacheBytes, out var storyboardCacheCount);

            var thumbnailCacheById = ScanGuidDirectory(
                _paths.ThumbnailsCacheDirectory, referencedVideoIds, OrphanFileKind.ThumbnailCache, orphanedFiles,
                out var thumbnailCacheBytes, out var thumbnailCacheCount);

            var waveformCacheById = ScanGuidDirectory(
                _paths.WaveformsCacheDirectory, referencedVideoIds, OrphanFileKind.WaveformCache, orphanedFiles,
                out var waveformCacheBytes, out var waveformCacheCount);

            var videoMetaCacheById = ScanGuidDirectory(
                _paths.VideoMetaCacheDirectory, referencedVideoIds, OrphanFileKind.VideoMetaCache, orphanedFiles,
                out var videoMetaCacheBytes, out var videoMetaCacheCount);

            var backups = _backupService.GetBackupsNewestFirst()
                .Select(f => new BackupFileInfo(f.FullName, f.Name, f.Length, f.LastWriteTime))
                .ToList();
            var backupsBytes = backups.Sum(b => b.SizeBytes);

            var (appDataBytes, appDataFileCount) = ScanTopLevelAppDataFiles();

            // Probe technical metadata for existing local videos in bounded parallel.
            var probeTargets = new List<(Guid VideoId, string Path)>();
            foreach (var videoId in referencedVideoIds)
            {
                if (videoSizesById.ContainsKey(videoId))
                    probeTargets.Add((videoId, _videoStorageService.GetVideoPath(videoId)));
            }

            var probedMetadata = new ConcurrentDictionary<Guid, VideoTechnicalMetadata?>();
            using (var gate = new SemaphoreSlim(_maxConcurrentProbes))
            {
                var tasks = probeTargets.Select(async target =>
                {
                    await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        var meta = await _videoProbeService
                            .ProbeVideoAsync(target.VideoId, target.Path, cancellationToken)
                            .ConfigureAwait(false);
                        probedMetadata[target.VideoId] = meta;
                    }
                    finally
                    {
                        gate.Release();
                    }
                });

                await Task.WhenAll(tasks).ConfigureAwait(false);
            }

            var songInfos = new List<SongStorageInfo>(songs.Count);
            var allVideoInfos = new List<VideoStorageInfo>();
            var missingFileCount = 0;

            foreach (var song in songs)
            {
                var songVideos = new List<VideoStorageInfo>();
                foreach (var localVideo in song.Media.OfType<LocalVideoMedia>())
                {
                    var videoPath = _videoStorageService.GetVideoPath(localVideo.VideoId);
                    long videoBytes = 0;
                    var exists = localVideo.VideoId != Guid.Empty && videoSizesById.TryGetValue(localVideo.VideoId, out videoBytes);
                    if (!exists)
                    {
                        missingFileCount++;
                    }

                    storyboardCacheById.TryGetValue(localVideo.VideoId, out var sbBytes);
                    thumbnailCacheById.TryGetValue(localVideo.VideoId, out var thBytes);
                    waveformCacheById.TryGetValue(localVideo.VideoId, out var wfBytes);
                    videoMetaCacheById.TryGetValue(localVideo.VideoId, out var vmBytes);
                    probedMetadata.TryGetValue(localVideo.VideoId, out var meta);

                    var (resolvedYtUrl, isLinkedToYt) = ResolveYouTubeSource(song, localVideo);

                    var videoInfo = new VideoStorageInfo(
                        song,
                        localVideo,
                        videoPath,
                        IsMissing: !exists,
                        VideoBytes: videoBytes,
                        StoryboardCacheBytes: sbBytes,
                        ThumbnailCacheBytes: thBytes,
                        WaveformCacheBytes: wfBytes,
                        VideoMetaCacheBytes: vmBytes,
                        Metadata: meta,
                        ResolvedYouTubeUrl: resolvedYtUrl,
                        IsLinkedToYouTube: isLinkedToYt,
                        LoopSectionCount: localVideo.AllLoopSections.Count());

                    songVideos.Add(videoInfo);
                    allVideoInfos.Add(videoInfo);
                }

                var songTablatures = new List<TablatureStorageInfo>();
                foreach (var tab in song.Media.OfType<TablatureMedia>())
                {
                    long tabBytes = 0;
                    int missingPages = 0;

                    foreach (var imageId in tab.ImageIds)
                    {
                        if (imageSizesById.TryGetValue(imageId, out var imgBytes))
                        {
                            tabBytes += imgBytes;
                        }
                        else
                        {
                            missingPages++;
                            missingFileCount++;
                        }
                    }

                    songTablatures.Add(new TablatureStorageInfo(
                        song,
                        tab,
                        tab.ImageIds.Count,
                        missingPages,
                        tabBytes));
                }

                songInfos.Add(new SongStorageInfo(song, songVideos, songTablatures));
            }

            var orphanedBytes = orphanedFiles.Sum(o => o.SizeBytes);

            return new StorageSnapshot(
                AppDataRootPath: _paths.RootDirectory,
                BackupDirectoryPath: _backupService.BackupDirectory,
                LocalVideosBytes: referencedVideoBytes,
                LocalVideosCount: referencedVideoCount,
                TablatureImagesBytes: referencedImageBytes,
                TablatureImagesCount: referencedImageCount,
                StoryboardCacheBytes: storyboardCacheBytes,
                StoryboardCacheCount: storyboardCacheCount,
                ThumbnailCacheBytes: thumbnailCacheBytes,
                ThumbnailCacheCount: thumbnailCacheCount,
                WaveformCacheBytes: waveformCacheBytes,
                WaveformCacheCount: waveformCacheCount,
                VideoMetaCacheBytes: videoMetaCacheBytes,
                VideoMetaCacheCount: videoMetaCacheCount,
                BackupsBytes: backupsBytes,
                BackupsCount: backups.Count,
                AppDataBytes: appDataBytes,
                AppDataFileCount: appDataFileCount,
                OrphanedBytes: orphanedBytes,
                Songs: songInfos,
                Videos: allVideoInfos,
                OrphanedFiles: orphanedFiles.OrderByDescending(o => o.SizeBytes).ToList(),
                Backups: backups,
                MissingFileCount: missingFileCount);
        }, cancellationToken).ConfigureAwait(false);
    }

    public Task<StorageCleanupResult> DeleteOrphanedFilesAsync(IEnumerable<OrphanedFileInfo> files)
    {
        return Task.Run(() =>
        {
            int deleted = 0;
            int failed = 0;
            long bytesFreed = 0;

            foreach (var file in files)
            {
                try
                {
                    if (!File.Exists(file.FullPath))
                        continue;

                    var size = new FileInfo(file.FullPath).Length;
                    File.Delete(file.FullPath);
                    deleted++;
                    bytesFreed += size;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failed++;
                    _loggingService.Warning($"Failed to delete orphaned file {file.FullPath}: {ex.Message}");
                }
            }

            return new StorageCleanupResult(deleted, failed, bytesFreed);
        });
    }

    public Task<long> ClearCacheAsync(CacheCategory category)
    {
        return Task.Run(() =>
        {
            long freed = 0;

            if (category is CacheCategory.All or CacheCategory.Storyboards)
            {
                freed += MeasureDirectoryBytes(_paths.StoryboardsCacheDirectory);
                _storyboardService.ClearAllCache();
            }

            if (category is CacheCategory.All or CacheCategory.Thumbnails)
            {
                freed += MeasureDirectoryBytes(_paths.ThumbnailsCacheDirectory);
                _thumbnailService.ClearAllCache();
            }

            if (category is CacheCategory.All or CacheCategory.Waveforms)
            {
                freed += MeasureDirectoryBytes(_paths.WaveformsCacheDirectory);
                _waveformService.ClearAllCache();
            }

            if (category is CacheCategory.All or CacheCategory.VideoMetadata)
            {
                freed += MeasureDirectoryBytes(_paths.VideoMetaCacheDirectory);
                _videoProbeService.ClearAllCache();
            }

            return freed;
        });
    }

    public long ClearVideoCache(Guid videoId)
    {
        var freed = MeasureVideoCacheBytes(videoId);
        _storyboardService.DeleteCachedStoryboard(videoId);
        _thumbnailService.DeleteCachedThumbnail(videoId);
        _waveformService.DeleteCachedWaveform(videoId);
        _videoProbeService.DeleteCachedMetadata(videoId);
        return freed;
    }

    public long ClearSongCache(Song song)
    {
        long totalFreed = 0;
        foreach (var video in song.Media.OfType<LocalVideoMedia>())
        {
            if (video.VideoId != Guid.Empty)
                totalFreed += ClearVideoCache(video.VideoId);
        }

        return totalFreed;
    }

    public async Task<long> DeleteLocalVideoAsync(Song song, LocalVideoMedia localVideo)
    {
        var freed = MeasureVideoAndCacheBytes(localVideo.VideoId);

        if (localVideo.LinkedMediaId.HasValue)
            _mediaLinkService.Unlink(localVideo, song);

        song.Media.Remove(localVideo);
        _songStateService.RemoveMediaState(song.Id, localVideo.Id);
        await _songDataService.SaveSongAsync(song).ConfigureAwait(false);

        if (localVideo.VideoId != Guid.Empty)
            _videoStorageService.DeleteVideo(localVideo.VideoId);

        return freed;
    }

    public async Task<long> SwitchLocalVideoToYouTubeAsync(Song song, LocalVideoMedia localVideo, string youTubeUrl)
    {
        if (string.IsNullOrWhiteSpace(youTubeUrl))
            throw new ArgumentException("A YouTube URL is required.", nameof(youTubeUrl));

        var freed = MeasureVideoAndCacheBytes(localVideo.VideoId);
        var linkedMedia = _mediaLinkService.GetLinkedMedia(localVideo, song);

        if (linkedMedia is YouTubeVideoMedia)
        {
            // Partner YouTube tab already exists; unlinking gives it an independent copy of all loops.
            _mediaLinkService.Unlink(localVideo, song);
            song.Media.Remove(localVideo);
        }
        else
        {
            if (linkedMedia != null)
                _mediaLinkService.Unlink(localVideo, song);

            var index = song.Media.IndexOf(localVideo);
            var replacement = new YouTubeVideoMedia
            {
                Title = BuildYouTubeTabTitle(localVideo),
                YouTubeUrl = youTubeUrl,
                Items = new ObservableCollection<ILoopItem>(localVideo.Items.Select(i => i.Clone())),
                IsLocked = localVideo.IsLocked,
                IsRippleModeEnabled = localVideo.IsRippleModeEnabled
            };

            if (index >= 0)
            {
                song.Media[index] = replacement;
            }
            else
            {
                song.Media.Remove(localVideo);
                song.Media.Add(replacement);
            }
        }

        _songStateService.RemoveMediaState(song.Id, localVideo.Id);
        await _songDataService.SaveSongAsync(song).ConfigureAwait(false);

        if (localVideo.VideoId != Guid.Empty)
            _videoStorageService.DeleteVideo(localVideo.VideoId);

        return freed;
    }

    public async Task<long> DeleteTablatureAsync(Song song, TablatureMedia tablature)
    {
        long freed = 0;
        var imageIds = tablature.ImageIds.Distinct().ToList();
        foreach (var imageId in imageIds)
        {
            var path = _imageStorageService.GetImagePath(imageId);
            if (File.Exists(path))
                freed += new FileInfo(path).Length;
        }

        song.Media.Remove(tablature);
        if (song.DockedTablatureMediaId == tablature.Id)
            song.DockedTablatureMediaId = null;

        _songStateService.RemoveMediaState(song.Id, tablature.Id);
        await _songDataService.SaveSongAsync(song).ConfigureAwait(false);

        foreach (var imageId in imageIds)
            _imageStorageService.DeleteImage(imageId);

        return freed;
    }

    public async Task<long> DeleteSongAsync(Song song)
    {
        long freed = 0;
        foreach (var video in song.Media.OfType<LocalVideoMedia>())
            freed += MeasureVideoAndCacheBytes(video.VideoId);

        foreach (var imageId in song.Media.OfType<TablatureMedia>().SelectMany(t => t.ImageIds).Distinct())
        {
            var path = _imageStorageService.GetImagePath(imageId);
            if (File.Exists(path))
                freed += new FileInfo(path).Length;
        }

        await _songDataService.DeleteSongAsync(song).ConfigureAwait(false);
        return freed;
    }

    private (string? Url, bool IsLinkedToYouTube) ResolveYouTubeSource(Song song, LocalVideoMedia localVideo)
    {
        var linked = _mediaLinkService.GetLinkedMedia(localVideo, song) as YouTubeVideoMedia;
        var isLinked = linked != null;

        if (!string.IsNullOrWhiteSpace(localVideo.SourceYouTubeUrl))
            return (localVideo.SourceYouTubeUrl, isLinked);

        if (linked != null && !string.IsNullOrWhiteSpace(linked.YouTubeUrl))
            return (linked.YouTubeUrl, true);

        return (null, isLinked);
    }

    private static string BuildYouTubeTabTitle(LocalVideoMedia localVideo)
    {
        if (string.IsNullOrWhiteSpace(localVideo.Title)
            || string.Equals(localVideo.Title, "Local Video", StringComparison.OrdinalIgnoreCase)
            || string.Equals(localVideo.Title, "Video (Local)", StringComparison.OrdinalIgnoreCase))
        {
            return "YT Video";
        }

        return localVideo.Title;
    }

    private static Dictionary<Guid, long> ScanGuidDirectory(
        string directoryPath,
        HashSet<Guid> referencedIds,
        OrphanFileKind orphanKind,
        List<OrphanedFileInfo> orphanedFiles,
        out long referencedBytes,
        out int referencedCount)
    {
        var sizesById = new Dictionary<Guid, long>();
        referencedBytes = 0;
        referencedCount = 0;

        if (!Directory.Exists(directoryPath))
            return sizesById;

        foreach (var file in new DirectoryInfo(directoryPath).EnumerateFiles())
        {
            var size = file.Length;
            if (TryExtractLeadingGuid(file.Name, out var id) && referencedIds.Contains(id))
            {
                sizesById[id] = sizesById.TryGetValue(id, out var existing) ? existing + size : size;
                referencedBytes += size;
                referencedCount++;
            }
            else
            {
                orphanedFiles.Add(new OrphanedFileInfo(file.FullName, file.Name, size, orphanKind));
            }
        }

        return sizesById;
    }

    private static bool TryExtractLeadingGuid(string fileName, out Guid guid)
    {
        var dotIndex = fileName.IndexOf('.');
        var stem = dotIndex >= 0 ? fileName[..dotIndex] : fileName;
        return Guid.TryParse(stem, out guid);
    }

    private (long TotalBytes, int FileCount) ScanTopLevelAppDataFiles()
    {
        if (!Directory.Exists(_paths.RootDirectory))
            return (0, 0);

        long totalBytes = 0;
        int count = 0;
        foreach (var file in new DirectoryInfo(_paths.RootDirectory).EnumerateFiles())
        {
            totalBytes += file.Length;
            count++;
        }

        return (totalBytes, count);
    }

    private long MeasureVideoAndCacheBytes(Guid videoId)
    {
        if (videoId == Guid.Empty)
            return 0;

        long total = 0;
        var videoPath = _videoStorageService.GetVideoPath(videoId);
        if (File.Exists(videoPath))
            total += new FileInfo(videoPath).Length;

        return total + MeasureVideoCacheBytes(videoId);
    }

    private long MeasureVideoCacheBytes(Guid videoId)
    {
        if (videoId == Guid.Empty)
            return 0;

        long total = 0;
        string[] candidateFiles =
        [
            Path.Combine(_paths.StoryboardsCacheDirectory, $"{videoId}.jpg"),
            Path.Combine(_paths.StoryboardsCacheDirectory, $"{videoId}.json"),
            Path.Combine(_paths.ThumbnailsCacheDirectory, $"{videoId}.jpg"),
            Path.Combine(_paths.ThumbnailsCacheDirectory, $"{videoId}.json"),
            Path.Combine(_paths.WaveformsCacheDirectory, $"{videoId}.wf"),
            Path.Combine(_paths.WaveformsCacheDirectory, $"{videoId}.json"),
            Path.Combine(_paths.VideoMetaCacheDirectory, $"{videoId}.json")
        ];

        foreach (var path in candidateFiles)
        {
            if (File.Exists(path))
                total += new FileInfo(path).Length;
        }

        return total;
    }

    private static long MeasureDirectoryBytes(string directoryPath)
    {
        if (!Directory.Exists(directoryPath))
            return 0;

        long total = 0;
        foreach (var file in new DirectoryInfo(directoryPath).EnumerateFiles())
            total += file.Length;

        return total;
    }
}
