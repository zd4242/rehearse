using System.Windows.Input;
using Avalonia.Media;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Enums;
using Rehearse.Models.Storage;

namespace Rehearse.Features.Settings.Storage;

public sealed record DefaultQualityOption(DefaultDownloadQuality Quality, string Label);
public sealed record StorageSortOptionItem(StorageSortOption Option, string Label);
public sealed record StorageFilterOptionItem(StorageFilterOption Option, string Label);

public sealed class StorageSegmentViewModel
{
    public string Name { get; }
    public long Bytes { get; }
    public double Ratio { get; }
    public string SizeFormatted { get; }
    public string PercentFormatted { get; }
    public string DetailText { get; }
    public IBrush Brush { get; }

    public StorageSegmentViewModel(string name, long bytes, long totalBytes, string detailText, IBrush brush)
    {
        Name = name;
        Bytes = bytes;
        Ratio = totalBytes > 0 ? Math.Clamp((double)bytes / totalBytes, 0, 1) : 0;
        SizeFormatted = ByteSizeFormatter.Format(bytes);
        PercentFormatted = totalBytes > 0 ? $"{Ratio * 100:0.#}%" : "0%";
        DetailText = detailText;
        Brush = brush;
    }
}

public sealed class TablatureStorageRowViewModel : ViewModelBase
{
    public TablatureStorageInfo Info { get; }

    public string Title => Info.Media.Title;
    public string SummaryText => Info.MissingPageCount > 0
        ? $"{Info.PageCount} page(s) · {Info.MissingPageCount} missing"
        : $"{Info.PageCount} page(s)";
    public bool HasMissingPages => Info.MissingPageCount > 0;
    public string SizeFormatted => ByteSizeFormatter.Format(Info.TotalBytes);

    public ICommand DeleteCommand { get; }

    public TablatureStorageRowViewModel(TablatureStorageInfo info, ICommand deleteCommand)
    {
        Info = info;
        DeleteCommand = deleteCommand;
    }
}

public sealed class VideoStorageRowViewModel : ViewModelBase
{
    public VideoStorageInfo Info { get; }

    public string SongTitle => Info.Song.Title;
    public string VideoTitle =>
        !string.IsNullOrWhiteSpace(Info.Media.VideoTitle)
            ? Info.Media.VideoTitle
            : Info.Media.Title;
    public string TabTitle => Info.Media.Title;
    public bool IsMissing => Info.IsMissing;
    public string QualityLabel => Info.QualityLabel;
    public string TechnicalSpecsText { get; }
    public string SourceBadge => !string.IsNullOrWhiteSpace(Info.ResolvedYouTubeUrl) ? "YouTube" : "Local Import";
    public string SizeFormatted => Info.IsMissing ? "Missing" : ByteSizeFormatter.Format(Info.VideoBytes);
    public string CacheSummary => Info.CacheBytes > 0 ? $"+ {ByteSizeFormatter.Format(Info.CacheBytes)} cache" : string.Empty;
    public bool HasCache => Info.CacheBytes > 0;
    public string LoopSummary => Info.LoopSectionCount == 1 ? "1 loop" : $"{Info.LoopSectionCount} loops";
    public bool HasLoops => Info.LoopSectionCount > 0;
    public string LastPracticedText { get; }
    public bool CanChangeQuality => !Info.IsMissing;
    public bool CanSwitchToYouTube => !string.IsNullOrWhiteSpace(Info.ResolvedYouTubeUrl);
    public bool CanReveal => !Info.IsMissing;

    public ICommand ChangeQualityCommand { get; }
    public ICommand SwitchToYouTubeCommand { get; }
    public ICommand RevealCommand { get; }
    public ICommand ClearCacheCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand OpenSongCommand { get; }

    public VideoStorageRowViewModel(
        VideoStorageInfo info,
        ICommand changeQualityCommand,
        ICommand switchToYouTubeCommand,
        ICommand revealCommand,
        ICommand clearCacheCommand,
        ICommand deleteCommand,
        ICommand openSongCommand)
    {
        Info = info;
        ChangeQualityCommand = changeQualityCommand;
        SwitchToYouTubeCommand = switchToYouTubeCommand;
        RevealCommand = revealCommand;
        ClearCacheCommand = clearCacheCommand;
        DeleteCommand = deleteCommand;
        OpenSongCommand = openSongCommand;

        var specs = new List<string>();
        if (!string.IsNullOrWhiteSpace(info.VideoCodecDisplay))
            specs.Add(info.VideoCodecDisplay);
        if (!string.IsNullOrWhiteSpace(info.AudioSummary))
            specs.Add(info.AudioSummary);
        TechnicalSpecsText = string.Join(" · ", specs);

        LastPracticedText = FormatLastPracticed(info.Song.LastPracticed);
    }

    internal static string FormatLastPracticed(DateTime lastPracticed)
    {
        var age = DateTime.Now - lastPracticed;
        if (age.TotalDays < 1)
            return "Practiced today";
        if (age.TotalDays < 2)
            return "Practiced yesterday";
        if (age.TotalDays < 30)
            return $"Practiced {(int)age.TotalDays}d ago";
        if (age.TotalDays < 365)
            return $"Practiced {(int)(age.TotalDays / 30)}mo ago";

        return $"Practiced {(int)(age.TotalDays / 365)}y ago";
    }
}

public sealed class SongStorageRowViewModel : ViewModelBase
{
    public SongStorageInfo Info { get; }

    [Reactive] public bool IsExpanded { get; set; }

    public string Title => Info.Song.Title;
    public string? Artist => Info.Song.Artist;
    public bool HasArtist => !string.IsNullOrWhiteSpace(Info.Song.Artist);
    public string TotalSizeFormatted => ByteSizeFormatter.Format(Info.TotalBytes);
    public double RelativeSizePercent { get; }
    public string SummaryLine { get; }
    public bool HasMissingFiles => Info.MissingFileCount > 0;
    public string MissingFilesBadge => Info.MissingFileCount == 1 ? "1 missing file" : $"{Info.MissingFileCount} missing files";
    public bool HasCache => Info.VideoCacheBytes > 0;
    public bool HasMedia => Videos.Count > 0 || Tablatures.Count > 0;

    public IReadOnlyList<VideoStorageRowViewModel> Videos { get; }
    public IReadOnlyList<TablatureStorageRowViewModel> Tablatures { get; }

    public ICommand ToggleExpandCommand { get; }
    public ICommand OpenSongCommand { get; }
    public ICommand ClearSongCacheCommand { get; }
    public ICommand DeleteSongCommand { get; }

    public SongStorageRowViewModel(
        SongStorageInfo info,
        long largestSongBytes,
        IReadOnlyList<VideoStorageRowViewModel> videos,
        IReadOnlyList<TablatureStorageRowViewModel> tablatures,
        ICommand openSongCommand,
        ICommand clearSongCacheCommand,
        ICommand deleteSongCommand)
    {
        Info = info;
        Videos = videos;
        Tablatures = tablatures;
        OpenSongCommand = openSongCommand;
        ClearSongCacheCommand = clearSongCacheCommand;
        DeleteSongCommand = deleteSongCommand;

        RelativeSizePercent = largestSongBytes > 0
            ? Math.Clamp((double)info.TotalBytes / largestSongBytes * 100.0, 0, 100)
            : 0;

        var parts = new List<string>();
        if (info.Videos.Count > 0)
        {
            var topQuality = info.Videos
                .OrderByDescending(v => v.QualitySortRank)
                .Select(v => v.QualityLabel)
                .FirstOrDefault();
            var videoWord = info.Videos.Count == 1 ? "video" : "videos";
            parts.Add(string.IsNullOrWhiteSpace(topQuality)
                ? $"{info.Videos.Count} {videoWord}"
                : $"{info.Videos.Count} {videoWord} ({topQuality})");
        }

        if (info.TotalTablaturePages > 0)
        {
            var pageWord = info.TotalTablaturePages == 1 ? "tab page" : "tab pages";
            parts.Add($"{info.TotalTablaturePages} {pageWord}");
        }

        if (parts.Count == 0)
            parts.Add("No local media");

        parts.Add(VideoStorageRowViewModel.FormatLastPracticed(info.Song.LastPracticed));
        SummaryLine = string.Join(" · ", parts);

        ToggleExpandCommand = ReactiveCommand.Create(() =>
        {
            IsExpanded = !IsExpanded;
        });
    }
}
