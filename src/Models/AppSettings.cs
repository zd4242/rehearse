using Rehearse.Enums;

namespace Rehearse.Models;

public class AppSettings
{
    // Appearance
    public AppTheme Theme { get; set; } = AppTheme.Dark;
    public double UiScale { get; set; } = 1.0;

    // Playback
    public VideoPlayerType DefaultVideoPlayer { get; set; } = VideoPlayerType.YouTube;
    public bool AutoplayOnSongOpen { get; set; } = false;
    public double DefaultPlaybackSpeed { get; set; } = 1.0;
    public double LoopBoundaryAudioPreviewSeconds { get; set; } = 0.5;
    public bool EnableBoundaryAvFeedback { get; set; } = true;
    public bool ShowTimelineSectionLabels { get; set; } = false;
    public bool AlwaysShowTimelineGroupLabels { get; set; } = false;
    public double LastAutoGenerateLengthSeconds { get; set; } = 8.0;

    // Practice State
    public bool RememberSongState { get; set; } = true;
    public bool RememberVideoPlaybackState { get; set; } = true;
    public bool RememberTablatureState { get; set; } = true;
    public bool RememberLayoutState { get; set; } = true;

    // Data & Backup
    public bool AutoBackupEnabled { get; set; } = true;
    public int AutoBackupIntervalDays { get; set; } = 7;
    public string? CustomBackupPath { get; set; }

    // Downloads & Storage
    public DefaultDownloadQuality DefaultDownloadQuality { get; set; } = DefaultDownloadQuality.Highest;

    // Song List
    public SongSortOption DefaultSortOption { get; set; } = SongSortOption.LastPracticed;
    public bool DefaultSortDescending { get; set; } = true;
    public SongViewType DefaultViewType { get; set; } = SongViewType.Grid;
    public bool ShowFavoritedSongsFirst { get; set; } = true;

    // Song Detail Layout
    public bool IsSidebarOpen { get; set; } = true;
    public SidebarPanel SidebarPanel { get; set; } = SidebarPanel.Loops;
    public double SidebarWidth { get; set; } = 340;
    public double SplitPaneWidth { get; set; } = 520;
    public bool IsTransportBarOpen { get; set; } = true;

    // Tablature Sync
    public bool TablatureFollowVideoByDefault { get; set; } = true;
    public bool ShowTablatureLineHighlight { get; set; } = true;
    public bool ShowTablaturePlayhead { get; set; } = true;

    // Updates & Tools
    public AppUpdateMode UpdateMode { get; set; } = AppUpdateMode.Automatic;
    public string? SkippedAppVersion { get; set; }
    public DateTimeOffset? LastUpdateCheckAt { get; set; }
    public string? LastRunVersion { get; set; }

    /// <summary>The folder holding ffmpeg and ffprobe; null looks for the bundled copy, then the PATH.</summary>
    public string? FfmpegDirectory { get; set; }

    // Mobile Sync
    public bool MobileSyncAutoStart { get; set; } = false;
    public int MobileSyncPort { get; set; } = 47832;
    public Guid MobileSyncServerId { get; set; } = Guid.NewGuid();
    public List<PairedMobileDevice> PairedMobileDevices { get; set; } = [];
}

public class PairedMobileDevice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string DeviceName { get; set; } = string.Empty;
    public string TokenHash { get; set; } = string.Empty;
    public DateTimeOffset PairedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastSyncedAtUtc { get; set; }
}
