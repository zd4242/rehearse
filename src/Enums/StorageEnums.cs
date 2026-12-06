namespace Rehearse.Enums;

public enum StorageBreakdownMode
{
    BySong,
    ByVideo
}

public enum StorageSortOption
{
    TotalSize,
    Title,
    VideoQuality,
    LastPracticed
}

public enum StorageFilterOption
{
    All,
    HasVideos,
    HighResolution,
    MissingFiles,
    NotPracticedRecently
}

public enum CacheCategory
{
    All,
    Storyboards,
    Thumbnails,
    Waveforms,
    VideoMetadata
}
