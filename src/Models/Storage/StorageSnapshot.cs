using Rehearse.Models.Media;

namespace Rehearse.Models.Storage;

public enum OrphanFileKind
{
    Video,
    TablatureImage,
    StoryboardCache,
    ThumbnailCache,
    WaveformCache,
    VideoMetaCache
}

public sealed record OrphanedFileInfo(
    string FullPath,
    string FileName,
    long SizeBytes,
    OrphanFileKind Kind);

public sealed record BackupFileInfo(
    string FullPath,
    string FileName,
    long SizeBytes,
    DateTime LastWriteTime);

public sealed record TablatureStorageInfo(
    Song Song,
    TablatureMedia Media,
    int PageCount,
    int MissingPageCount,
    long TotalBytes);

public sealed record VideoStorageInfo(
    Song Song,
    LocalVideoMedia Media,
    string FilePath,
    bool IsMissing,
    long VideoBytes,
    long StoryboardCacheBytes,
    long ThumbnailCacheBytes,
    long WaveformCacheBytes,
    long VideoMetaCacheBytes,
    VideoTechnicalMetadata? Metadata,
    string? ResolvedYouTubeUrl,
    bool IsLinkedToYouTube,
    int LoopSectionCount)
{
    public long CacheBytes => StoryboardCacheBytes + ThumbnailCacheBytes + WaveformCacheBytes + VideoMetaCacheBytes;
    public long TotalBytes => VideoBytes + CacheBytes;

    public int QualitySortRank
    {
        get
        {
            if (Metadata != null)
                return VideoTechnicalMetadata.GetResolutionBucket(Metadata.Width, Metadata.Height);

            if (Media.VideoHeight is > 0 || Media.VideoWidth is > 0)
                return VideoTechnicalMetadata.GetResolutionBucket(Media.VideoWidth ?? 0, Media.VideoHeight ?? 0);

            return 0;
        }
    }

    public string QualityLabel
    {
        get
        {
            if (Metadata != null)
                return Metadata.QualityLabel;

            if (!string.IsNullOrWhiteSpace(Media.VideoQualityLabel))
                return Media.VideoQualityLabel;

            if (Media.VideoHeight is > 0)
                return VideoTechnicalMetadata.FormatQualityLabel(Media.VideoWidth ?? 0, Media.VideoHeight.Value, Media.FrameRate);

            return IsMissing ? "Missing" : "Unknown";
        }
    }

    public string VideoCodecDisplay =>
        Metadata?.FormatVideoCodecDisplay()
        ?? VideoTechnicalMetadata.NormalizeVideoCodecDisplay(Media.VideoCodec);

    public string AudioSummary
    {
        get
        {
            if (Metadata != null)
                return Metadata.FormatAudioSummary();

            var codec = VideoTechnicalMetadata.NormalizeAudioCodecDisplay(Media.AudioCodec);
            if (Media.AudioBitrateKbps is > 0 && !string.IsNullOrEmpty(codec))
                return $"{Media.AudioBitrateKbps} kbps {codec}";

            return codec;
        }
    }
}

public sealed record SongStorageInfo(
    Song Song,
    IReadOnlyList<VideoStorageInfo> Videos,
    IReadOnlyList<TablatureStorageInfo> Tablatures)
{
    public long VideosBytes => Videos.Sum(v => v.VideoBytes);
    public long VideoCacheBytes => Videos.Sum(v => v.CacheBytes);
    public long TablaturesBytes => Tablatures.Sum(t => t.TotalBytes);
    public long TotalBytes => VideosBytes + VideoCacheBytes + TablaturesBytes;
    public int MissingFileCount => Videos.Count(v => v.IsMissing) + Tablatures.Sum(t => t.MissingPageCount);
    public int HighestVideoQuality => Videos.Count > 0 ? Videos.Max(v => v.QualitySortRank) : 0;
    public int TotalTablaturePages => Tablatures.Sum(t => t.PageCount);
}

public sealed record StorageSnapshot(
    string AppDataRootPath,
    string BackupDirectoryPath,
    long LocalVideosBytes,
    int LocalVideosCount,
    long TablatureImagesBytes,
    int TablatureImagesCount,
    long StoryboardCacheBytes,
    int StoryboardCacheCount,
    long ThumbnailCacheBytes,
    int ThumbnailCacheCount,
    long WaveformCacheBytes,
    int WaveformCacheCount,
    long VideoMetaCacheBytes,
    int VideoMetaCacheCount,
    long BackupsBytes,
    int BackupsCount,
    long AppDataBytes,
    int AppDataFileCount,
    long OrphanedBytes,
    IReadOnlyList<SongStorageInfo> Songs,
    IReadOnlyList<VideoStorageInfo> Videos,
    IReadOnlyList<OrphanedFileInfo> OrphanedFiles,
    IReadOnlyList<BackupFileInfo> Backups,
    int MissingFileCount)
{
    public long TotalCacheBytes => StoryboardCacheBytes + ThumbnailCacheBytes + WaveformCacheBytes + VideoMetaCacheBytes;
    public long TotalBytes => LocalVideosBytes + TablatureImagesBytes + TotalCacheBytes + BackupsBytes + AppDataBytes + OrphanedBytes;
}

public sealed record StorageCleanupResult(int DeletedFileCount, int FailedFileCount, long BytesFreed);
