using System.Collections.ObjectModel;
using System.IO;
using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using System.Windows.Input;
using Avalonia.Media;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Enums;
using Rehearse.Features.Shared.Modals.BatchOptimize;
using Rehearse.Features.Shared.Modals.Confirmation;
using Rehearse.Features.Shared.Modals.VideoQuality;
using Rehearse.Models;
using Rehearse.Models.Storage;
using Rehearse.Platform;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.Settings.Storage;

public class StorageSettingsViewModel : ViewModelBase
{
    private const int _notPracticedDaysThreshold = 90;
    private const int _pruneKeepCount = 3;

    private readonly IStorageAnalysisService _storageService;
    private readonly IVideoOptimizationService _optimizationService;
    private readonly IYouTubeVideoDownloaderService _youTubeDownloader;
    private readonly IBackupService _backupService;
    private readonly ISettingsService _settingsService;
    private readonly IModalService _modalService;
    private readonly INotificationService _notificationService;
    private readonly Action _navigateToBackupSettings;

    private readonly Subject<Song> _openSongRequested = new();
    private CancellationTokenSource? _scanCts;
    private StorageSnapshot? _snapshot;

    public IObservable<Song> OpenSongRequested => _openSongRequested;
    public Func<Guid, Task>? PrepareForSongModificationAsync { get; set; }

    [Reactive] public bool IsScanning { get; private set; }
    [Reactive] public string TotalFootprintFormatted { get; private set; } = "Scanning...";
    [Reactive] public string FootprintSubtitle { get; private set; } = string.Empty;
    [Reactive] public IReadOnlyList<StorageSegmentViewModel> FootprintSegments { get; private set; } = [];

    // Health alerts
    [Reactive] public bool HasOrphanedFiles { get; private set; }
    [Reactive] public string OrphanedSummaryText { get; private set; } = string.Empty;
    [Reactive] public bool HasMissingFiles { get; private set; }
    [Reactive] public string MissingFilesSummaryText { get; private set; } = string.Empty;

    // Caches card
    [Reactive] public string TotalCacheFormatted { get; private set; } = "0 B";
    [Reactive] public string StoryboardCacheFormatted { get; private set; } = "0 B";
    [Reactive] public string ThumbnailCacheFormatted { get; private set; } = "0 B";
    [Reactive] public string WaveformCacheFormatted { get; private set; } = "0 B";
    [Reactive] public bool HasAnyCache { get; private set; }
    [Reactive] public bool HasStoryboardCache { get; private set; }
    [Reactive] public bool HasThumbnailCache { get; private set; }
    [Reactive] public bool HasWaveformCache { get; private set; }

    // Backups card
    [Reactive] public string BackupsSizeFormatted { get; private set; } = "0 B";
    [Reactive] public string BackupsCountText { get; private set; } = "0 backups";
    [Reactive] public bool CanPruneBackups { get; private set; }

    // Default Download Quality
    public IReadOnlyList<DefaultQualityOption> DefaultQualityOptions { get; }
    [Reactive] public DefaultQualityOption SelectedDefaultQuality { get; set; }

    // Breakdown controls
    [Reactive] public StorageBreakdownMode BreakdownMode { get; set; } = StorageBreakdownMode.BySong;
    [ObservableAsProperty] public bool IsBySongMode { get; }
    [ObservableAsProperty] public bool IsByVideoMode { get; }

    [Reactive] public string SearchText { get; set; } = string.Empty;
    public IReadOnlyList<StorageSortOptionItem> SortOptions { get; }
    public IReadOnlyList<StorageFilterOptionItem> FilterOptions { get; }
    [Reactive] public StorageSortOptionItem SelectedSort { get; set; }
    [Reactive] public StorageFilterOptionItem SelectedFilter { get; set; }

    [Reactive] public ObservableCollection<SongStorageRowViewModel> FilteredSongs { get; private set; } = [];
    [Reactive] public ObservableCollection<VideoStorageRowViewModel> FilteredVideos { get; private set; } = [];
    [Reactive] public bool HasFilteredResults { get; private set; } = true;
    [Reactive] public bool CanBatchOptimize { get; private set; }

    // Commands
    public ReactiveCommand<Unit, Unit> RefreshCommand { get; }
    public ICommand OpenDataFolderCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenBatchOptimizeCommand { get; }
    public ReactiveCommand<Unit, Unit> CleanOrphanedFilesCommand { get; }
    public ICommand FilterToMissingFilesCommand { get; }
    public ReactiveCommand<Unit, Unit> ClearAllCachesCommand { get; }
    public ReactiveCommand<Unit, Unit> ClearStoryboardsCacheCommand { get; }
    public ReactiveCommand<Unit, Unit> ClearThumbnailsCacheCommand { get; }
    public ReactiveCommand<Unit, Unit> ClearWaveformsCacheCommand { get; }
    public ReactiveCommand<Unit, Unit> PruneBackupsCommand { get; }
    public ICommand GoToBackupSettingsCommand { get; }
    public ICommand SelectBySongModeCommand { get; }
    public ICommand SelectByVideoModeCommand { get; }

    public StorageSettingsViewModel(
        IStorageAnalysisService storageService,
        IVideoOptimizationService optimizationService,
        IYouTubeVideoDownloaderService youTubeDownloader,
        IBackupService backupService,
        ISettingsService settingsService,
        IModalService modalService,
        INotificationService notificationService,
        Action navigateToBackupSettings)
    {
        _storageService = storageService;
        _optimizationService = optimizationService;
        _youTubeDownloader = youTubeDownloader;
        _backupService = backupService;
        _settingsService = settingsService;
        _modalService = modalService;
        _notificationService = notificationService;
        _navigateToBackupSettings = navigateToBackupSettings;

        _openSongRequested.DisposeWith(Disposables);

        DefaultQualityOptions = Enum.GetValues<DefaultDownloadQuality>()
            .Select(q => new DefaultQualityOption(q, q.ToDisplayName()))
            .ToList();
        SelectedDefaultQuality = DefaultQualityOptions.FirstOrDefault(o => o.Quality == settingsService.Current.DefaultDownloadQuality)
                                 ?? DefaultQualityOptions[0];

        this.WhenAnyValue(x => x.SelectedDefaultQuality)
            .Skip(1)
            .Where(o => o != null)
            .Subscribe(o => _settingsService.Update(s => s.DefaultDownloadQuality = o.Quality))
            .DisposeWith(Disposables);

        SortOptions =
        [
            new StorageSortOptionItem(StorageSortOption.TotalSize, "Largest first"),
            new StorageSortOptionItem(StorageSortOption.VideoQuality, "Highest quality"),
            new StorageSortOptionItem(StorageSortOption.LastPracticed, "Least recently practiced"),
            new StorageSortOptionItem(StorageSortOption.Title, "Title (A-Z)")
        ];
        SelectedSort = SortOptions[0];

        FilterOptions =
        [
            new StorageFilterOptionItem(StorageFilterOption.All, "All items"),
            new StorageFilterOptionItem(StorageFilterOption.HasVideos, "Has local videos"),
            new StorageFilterOptionItem(StorageFilterOption.HighResolution, "1080p & above"),
            new StorageFilterOptionItem(StorageFilterOption.MissingFiles, "Missing files"),
            new StorageFilterOptionItem(StorageFilterOption.NotPracticedRecently, "Not practiced in 90+ days")
        ];
        SelectedFilter = FilterOptions[0];

        this.WhenAnyValue(x => x.BreakdownMode)
            .Select(m => m == StorageBreakdownMode.BySong)
            .ToPropertyEx(this, x => x.IsBySongMode)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.BreakdownMode)
            .Select(m => m == StorageBreakdownMode.ByVideo)
            .ToPropertyEx(this, x => x.IsByVideoMode)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.SearchText, x => x.SelectedSort, x => x.SelectedFilter, x => x.BreakdownMode)
            .Skip(1)
            .Subscribe(_ => ApplyBreakdownFilters())
            .DisposeWith(Disposables);

        RefreshCommand = ReactiveCommand.CreateFromTask(ScanAsync).DisposeWith(Disposables);
        OpenDataFolderCommand = ReactiveCommand.Create(OpenDataFolder).DisposeWith(Disposables);

        OpenBatchOptimizeCommand = ReactiveCommand.Create(
            OpenBatchOptimizeModal,
            this.WhenAnyValue(x => x.CanBatchOptimize)).DisposeWith(Disposables);

        CleanOrphanedFilesCommand = ReactiveCommand.Create(
            ConfirmCleanOrphanedFiles,
            this.WhenAnyValue(x => x.HasOrphanedFiles)).DisposeWith(Disposables);

        FilterToMissingFilesCommand = ReactiveCommand.Create(() =>
        {
            SelectedFilter = FilterOptions.First(f => f.Option == StorageFilterOption.MissingFiles);
            BreakdownMode = StorageBreakdownMode.BySong;
        }).DisposeWith(Disposables);

        ClearAllCachesCommand = ReactiveCommand.CreateFromTask(
            () => ClearCacheAsync(CacheCategory.All, "All regenerable caches"),
            this.WhenAnyValue(x => x.HasAnyCache)).DisposeWith(Disposables);

        ClearStoryboardsCacheCommand = ReactiveCommand.CreateFromTask(
            () => ClearCacheAsync(CacheCategory.Storyboards, "Storyboard cache"),
            this.WhenAnyValue(x => x.HasStoryboardCache)).DisposeWith(Disposables);

        ClearThumbnailsCacheCommand = ReactiveCommand.CreateFromTask(
            () => ClearCacheAsync(CacheCategory.Thumbnails, "Thumbnail cache"),
            this.WhenAnyValue(x => x.HasThumbnailCache)).DisposeWith(Disposables);

        ClearWaveformsCacheCommand = ReactiveCommand.CreateFromTask(
            () => ClearCacheAsync(CacheCategory.Waveforms, "Waveform cache"),
            this.WhenAnyValue(x => x.HasWaveformCache)).DisposeWith(Disposables);

        PruneBackupsCommand = ReactiveCommand.Create(
            ConfirmPruneBackups,
            this.WhenAnyValue(x => x.CanPruneBackups)).DisposeWith(Disposables);

        GoToBackupSettingsCommand = ReactiveCommand.Create(() => _navigateToBackupSettings()).DisposeWith(Disposables);
        SelectBySongModeCommand = ReactiveCommand.Create(() => { BreakdownMode = StorageBreakdownMode.BySong; }).DisposeWith(Disposables);
        SelectByVideoModeCommand = ReactiveCommand.Create(() => { BreakdownMode = StorageBreakdownMode.ByVideo; }).DisposeWith(Disposables);

        RxApp.MainThreadScheduler.Schedule(() => _ = ScanAsync());
    }

    public async Task ScanAsync()
    {
        _scanCts?.Cancel();
        _scanCts?.Dispose();
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;

        IsScanning = true;
        try
        {
            var snapshot = await _storageService.ScanAsync(ct);
            if (ct.IsCancellationRequested)
                return;

            _snapshot = snapshot;
            ApplySnapshot(snapshot);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _notificationService.ShowError($"Failed to scan app storage: {ex.Message}", ex);
        }
        finally
        {
            IsScanning = false;
        }
    }

    private void ApplySnapshot(StorageSnapshot snapshot)
    {
        TotalFootprintFormatted = ByteSizeFormatter.Format(snapshot.TotalBytes);

        var songWord = snapshot.Songs.Count == 1 ? "song" : "songs";
        var videoWord = snapshot.LocalVideosCount == 1 ? "local video" : "local videos";
        var imageWord = snapshot.TablatureImagesCount == 1 ? "tab image" : "tab images";
        FootprintSubtitle = $"{snapshot.Songs.Count} {songWord} · {snapshot.LocalVideosCount} {videoWord} · {snapshot.TablatureImagesCount} {imageWord}";

        FootprintSegments =
        [
            new StorageSegmentViewModel("Videos", snapshot.LocalVideosBytes, snapshot.TotalBytes, $"{snapshot.LocalVideosCount} files", CreateBrush("#4A9EDB")),
            new StorageSegmentViewModel("Tablature", snapshot.TablatureImagesBytes, snapshot.TotalBytes, $"{snapshot.TablatureImagesCount} images", CreateBrush("#D49248")),
            new StorageSegmentViewModel("Caches", snapshot.TotalCacheBytes, snapshot.TotalBytes, "Regenerable", CreateBrush("#9B7EDE")),
            new StorageSegmentViewModel("Backups", snapshot.BackupsBytes, snapshot.TotalBytes, $"{snapshot.BackupsCount} backups", CreateBrush("#4CAF50")),
            new StorageSegmentViewModel("App Data", snapshot.AppDataBytes, snapshot.TotalBytes, $"{snapshot.AppDataFileCount} files", CreateBrush("#8E8883")),
            new StorageSegmentViewModel("Orphaned", snapshot.OrphanedBytes, snapshot.TotalBytes, $"{snapshot.OrphanedFiles.Count} unreferenced", CreateBrush("#FFC107"))
        ];

        HasOrphanedFiles = snapshot.OrphanedFiles.Count > 0;
        OrphanedSummaryText = HasOrphanedFiles
            ? $"Found {snapshot.OrphanedFiles.Count} orphaned file(s) taking up {ByteSizeFormatter.Format(snapshot.OrphanedBytes)} from previously deleted songs or tabs."
            : string.Empty;

        HasMissingFiles = snapshot.MissingFileCount > 0;
        var affectedSongCount = snapshot.Songs.Count(s => s.MissingFileCount > 0);
        MissingFilesSummaryText = HasMissingFiles
            ? $"{affectedSongCount} song(s) reference {snapshot.MissingFileCount} missing video or tablature file(s) on disk."
            : string.Empty;

        TotalCacheFormatted = ByteSizeFormatter.Format(snapshot.TotalCacheBytes);
        StoryboardCacheFormatted = ByteSizeFormatter.Format(snapshot.StoryboardCacheBytes);
        ThumbnailCacheFormatted = ByteSizeFormatter.Format(snapshot.ThumbnailCacheBytes);
        WaveformCacheFormatted = ByteSizeFormatter.Format(snapshot.WaveformCacheBytes);
        HasAnyCache = snapshot.TotalCacheBytes > 0;
        HasStoryboardCache = snapshot.StoryboardCacheBytes > 0;
        HasThumbnailCache = snapshot.ThumbnailCacheBytes > 0;
        HasWaveformCache = snapshot.WaveformCacheBytes > 0;

        BackupsSizeFormatted = ByteSizeFormatter.Format(snapshot.BackupsBytes);
        BackupsCountText = snapshot.BackupsCount == 1 ? "1 backup" : $"{snapshot.BackupsCount} backups";
        CanPruneBackups = snapshot.BackupsCount > _pruneKeepCount;

        CanBatchOptimize = snapshot.Videos.Any(v => !v.IsMissing && v.QualitySortRank > 360);

        ApplyBreakdownFilters();
    }

    private void ApplyBreakdownFilters()
    {
        if (_snapshot == null)
            return;

        var query = SearchText?.Trim() ?? string.Empty;
        var filter = SelectedFilter?.Option ?? StorageFilterOption.All;
        var sort = SelectedSort?.Option ?? StorageSortOption.TotalSize;
        var cutoff = DateTime.Now.AddDays(-_notPracticedDaysThreshold);

        var filteredSongs = _snapshot.Songs.Where(s =>
        {
            if (!string.IsNullOrEmpty(query)
                && !s.Song.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                && !(s.Song.Artist?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                return false;
            }

            return filter switch
            {
                StorageFilterOption.HasVideos => s.Videos.Count > 0,
                StorageFilterOption.HighResolution => s.HighestVideoQuality >= 1080,
                StorageFilterOption.MissingFiles => s.MissingFileCount > 0,
                StorageFilterOption.NotPracticedRecently => s.Song.LastPracticed < cutoff,
                _ => true
            };
        });

        filteredSongs = sort switch
        {
            StorageSortOption.Title => filteredSongs.OrderBy(s => s.Song.Title, StringComparer.OrdinalIgnoreCase),
            StorageSortOption.VideoQuality => filteredSongs.OrderByDescending(s => s.HighestVideoQuality).ThenByDescending(s => s.TotalBytes),
            StorageSortOption.LastPracticed => filteredSongs.OrderBy(s => s.Song.LastPracticed).ThenByDescending(s => s.TotalBytes),
            _ => filteredSongs.OrderByDescending(s => s.TotalBytes).ThenBy(s => s.Song.Title, StringComparer.OrdinalIgnoreCase)
        };

        var songList = filteredSongs.ToList();
        var largestSongBytes = songList.Count > 0 ? songList.Max(s => s.TotalBytes) : 0;

        var songRows = songList.Select(s =>
        {
            var videoRows = s.Videos
                .OrderByDescending(v => v.TotalBytes)
                .Select(CreateVideoRow)
                .ToList();

            var tabRows = s.Tablatures
                .OrderByDescending(t => t.TotalBytes)
                .Select(t => new TablatureStorageRowViewModel(t, ReactiveCommand.Create(() => ConfirmDeleteTablature(t))))
                .ToList();

            return new SongStorageRowViewModel(
                s,
                largestSongBytes,
                videoRows,
                tabRows,
                openSongCommand: ReactiveCommand.Create(() => _openSongRequested.OnNext(s.Song)),
                clearSongCacheCommand: ReactiveCommand.CreateFromTask(() => ClearSongCacheAsync(s)),
                deleteSongCommand: ReactiveCommand.Create(() => ConfirmDeleteSong(s)));
        }).ToList();

        FilteredSongs = new ObservableCollection<SongStorageRowViewModel>(songRows);

        var filteredVideos = _snapshot.Videos.Where(v =>
        {
            if (!string.IsNullOrEmpty(query)
                && !v.Song.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                && !(v.Song.Artist?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                && !(v.Media.VideoTitle?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                && !v.Media.Title.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return filter switch
            {
                StorageFilterOption.HighResolution => v.QualitySortRank >= 1080,
                StorageFilterOption.MissingFiles => v.IsMissing,
                StorageFilterOption.NotPracticedRecently => v.Song.LastPracticed < cutoff,
                _ => true
            };
        });

        filteredVideos = sort switch
        {
            StorageSortOption.Title => filteredVideos.OrderBy(v => v.Song.Title, StringComparer.OrdinalIgnoreCase),
            StorageSortOption.VideoQuality => filteredVideos.OrderByDescending(v => v.QualitySortRank).ThenByDescending(v => v.VideoBytes),
            StorageSortOption.LastPracticed => filteredVideos.OrderBy(v => v.Song.LastPracticed).ThenByDescending(v => v.VideoBytes),
            _ => filteredVideos.OrderByDescending(v => v.VideoBytes).ThenBy(v => v.Song.Title, StringComparer.OrdinalIgnoreCase)
        };

        var videoRowList = filteredVideos.Select(CreateVideoRow).ToList();
        FilteredVideos = new ObservableCollection<VideoStorageRowViewModel>(videoRowList);

        HasFilteredResults = BreakdownMode == StorageBreakdownMode.BySong
            ? FilteredSongs.Count > 0
            : FilteredVideos.Count > 0;
    }

    private VideoStorageRowViewModel CreateVideoRow(VideoStorageInfo video)
    {
        return new VideoStorageRowViewModel(
            video,
            changeQualityCommand: ReactiveCommand.Create(() => OpenChangeQualityModal(video)),
            switchToYouTubeCommand: ReactiveCommand.Create(() => ConfirmSwitchToYouTube(video)),
            revealCommand: ReactiveCommand.Create(() => RevealVideoFile(video)),
            clearCacheCommand: ReactiveCommand.CreateFromTask(() => ClearVideoCacheAsync(video)),
            deleteCommand: ReactiveCommand.Create(() => ConfirmDeleteVideo(video)),
            openSongCommand: ReactiveCommand.Create(() => _openSongRequested.OnNext(video.Song)));
    }

    private void OpenDataFolder()
    {
        try
        {
            var path = _snapshot?.AppDataRootPath ?? Services.AppDataPaths.Default.RootDirectory;
            Directory.CreateDirectory(path);
            ShellIntegration.OpenFolderInFileBrowser(path);
        }
        catch (Exception ex)
        {
            _notificationService.ShowError($"Could not open data folder: {ex.Message}", ex);
        }
    }

    private void RevealVideoFile(VideoStorageInfo video)
    {
        try
        {
            if (File.Exists(video.FilePath))
                ShellIntegration.RevealInFileBrowser(video.FilePath);
            else
                _notificationService.ShowWarning("This video file is missing from disk.");
        }
        catch (Exception ex)
        {
            _notificationService.ShowError($"Could not reveal file: {ex.Message}", ex);
        }
    }

    private void ConfirmCleanOrphanedFiles()
    {
        if (_snapshot == null || _snapshot.OrphanedFiles.Count == 0)
            return;

        var orphans = _snapshot.OrphanedFiles.ToList();
        var confirmVm = new ConfirmationModalViewModel
        {
            Prompt = $"Permanently delete {orphans.Count} unreferenced file(s) ({ByteSizeFormatter.Format(_snapshot.OrphanedBytes)})? None of your current songs or tabs reference these files.",
            ConfirmText = "Clean Up Orphans",
            CancelText = "Cancel",
            CancelCommand = ReactiveCommand.Create(_modalService.CloseModal),
            ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
            {
                _modalService.CloseModal();
                var result = await _storageService.DeleteOrphanedFilesAsync(orphans);
                if (result.FailedFileCount > 0)
                    _notificationService.ShowWarning($"Deleted {result.DeletedFileCount} file(s) ({ByteSizeFormatter.Format(result.BytesFreed)}), but {result.FailedFileCount} could not be deleted.");
                else
                    _notificationService.ShowSuccess($"Cleaned up {result.DeletedFileCount} orphaned file(s) and freed {ByteSizeFormatter.Format(result.BytesFreed)}.");

                await ScanAsync();
            })
        };

        _modalService.ShowModal(confirmVm);
    }

    private async Task ClearCacheAsync(CacheCategory category, string displayName)
    {
        var freed = await _storageService.ClearCacheAsync(category);
        _notificationService.ShowSuccess($"{displayName} cleared ({ByteSizeFormatter.Format(freed)} freed).");
        await ScanAsync();
    }

    private async Task ClearVideoCacheAsync(VideoStorageInfo video)
    {
        var freed = _storageService.ClearVideoCache(video.Media.VideoId);
        _notificationService.ShowSuccess($"Cleared {ByteSizeFormatter.Format(freed)} of cached data.");
        await ScanAsync();
    }

    private async Task ClearSongCacheAsync(SongStorageInfo song)
    {
        var freed = _storageService.ClearSongCache(song.Song);
        _notificationService.ShowSuccess($"Cleared {ByteSizeFormatter.Format(freed)} of cached data for \"{song.Song.Title}\".");
        await ScanAsync();
    }

    private void ConfirmPruneBackups()
    {
        if (_snapshot == null || _snapshot.BackupsCount <= _pruneKeepCount)
            return;

        var toDeleteCount = _snapshot.BackupsCount - _pruneKeepCount;
        var confirmVm = new ConfirmationModalViewModel
        {
            Prompt = $"Delete {toDeleteCount} older backup file(s) and keep the {_pruneKeepCount} most recent backups?",
            ConfirmText = "Prune Backups",
            CancelText = "Cancel",
            CancelCommand = ReactiveCommand.Create(_modalService.CloseModal),
            ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
            {
                _modalService.CloseModal();
                var deleted = _backupService.PruneBackups(_pruneKeepCount);
                _notificationService.ShowSuccess($"Deleted {deleted} older backup(s).");
                await ScanAsync();
            })
        };

        _modalService.ShowModal(confirmVm);
    }

    private void OpenChangeQualityModal(VideoStorageInfo video)
    {
        var modalVm = new ChangeVideoQualityModalViewModel(
            video,
            _youTubeDownloader,
            _optimizationService,
            PrepareForSongModificationAsync,
            onCompleted: result =>
            {
                _modalService.CloseModal();
                switch (result.Outcome)
                {
                    case VideoOptimizationOutcome.Succeeded:
                        var delta = result.OldBytes - result.NewBytes;
                        var summary = delta >= 0
                            ? $"Video updated — freed {ByteSizeFormatter.Format(delta)} (now {ByteSizeFormatter.Format(result.NewBytes)})."
                            : $"Video updated (now {ByteSizeFormatter.Format(result.NewBytes)}).";
                        _notificationService.ShowSuccess(summary);
                        break;
                    case VideoOptimizationOutcome.SkippedNotSmaller:
                        _notificationService.ShowInformation(result.Message ?? "Original video kept because the result was not smaller.");
                        break;
                    case VideoOptimizationOutcome.Failed:
                        _notificationService.ShowError(result.Message ?? "Failed to change video quality.");
                        break;
                }

                _ = ScanAsync();
            },
            onCancel: _modalService.CloseModal);

        _modalService.ShowModal(modalVm);
    }

    private void OpenBatchOptimizeModal()
    {
        if (_snapshot == null)
            return;

        var modalVm = new BatchOptimizeModalViewModel(
            _snapshot.Videos,
            _optimizationService,
            PrepareForSongModificationAsync,
            onFinished: summary => { _ = ScanAsync(); },
            onClose: _modalService.CloseModal);

        _modalService.ShowModal(modalVm);
    }

    private void ConfirmSwitchToYouTube(VideoStorageInfo video)
    {
        if (string.IsNullOrWhiteSpace(video.ResolvedYouTubeUrl))
            return;

        var loopText = video.LoopSectionCount > 0
            ? $" All {video.LoopSectionCount} loop section(s) will be preserved."
            : string.Empty;

        var detail = video.IsLinkedToYouTube
            ? $"Remove the local video copy for \"{video.Song.Title}\" and keep its linked YouTube tab? This will free {ByteSizeFormatter.Format(video.TotalBytes)}.{loopText}"
            : $"Delete the local video file for \"{video.Song.Title}\" ({ByteSizeFormatter.Format(video.TotalBytes)}) and replace this tab with a YouTube stream?{loopText}";

        var confirmVm = new ConfirmationModalViewModel
        {
            Prompt = detail,
            ConfirmText = "Switch to YouTube",
            CancelText = "Cancel",
            CancelCommand = ReactiveCommand.Create(_modalService.CloseModal),
            ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
            {
                _modalService.CloseModal();
                try
                {
                    if (PrepareForSongModificationAsync != null)
                        await PrepareForSongModificationAsync(video.Song.Id);

                    var freed = await _storageService.SwitchLocalVideoToYouTubeAsync(
                        video.Song, video.Media, video.ResolvedYouTubeUrl);
                    _notificationService.ShowSuccess($"Switched to YouTube stream and freed {ByteSizeFormatter.Format(freed)}.");
                    await ScanAsync();
                }
                catch (Exception ex)
                {
                    _notificationService.ShowError($"Failed to switch to YouTube stream: {ex.Message}", ex);
                }
            })
        };

        _modalService.ShowModal(confirmVm);
    }

    private void ConfirmDeleteVideo(VideoStorageInfo video)
    {
        var loopWarning = video.LoopSectionCount > 0
            ? video.IsLinkedToYouTube
                ? $" Its linked YouTube tab will keep all {video.LoopSectionCount} loop section(s)."
                : $" Warning: this tab has {video.LoopSectionCount} loop section(s) that will also be deleted."
            : string.Empty;

        var confirmVm = new ConfirmationModalViewModel
        {
            Prompt = $"Delete \"{video.Media.Title}\" from \"{video.Song.Title}\" and free {ByteSizeFormatter.Format(video.TotalBytes)}?{loopWarning}",
            ConfirmText = "Delete Video",
            CancelText = "Cancel",
            CancelCommand = ReactiveCommand.Create(_modalService.CloseModal),
            ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
            {
                _modalService.CloseModal();
                try
                {
                    if (PrepareForSongModificationAsync != null)
                        await PrepareForSongModificationAsync(video.Song.Id);

                    var freed = await _storageService.DeleteLocalVideoAsync(video.Song, video.Media);
                    _notificationService.ShowSuccess($"Deleted local video and freed {ByteSizeFormatter.Format(freed)}.");
                    await ScanAsync();
                }
                catch (Exception ex)
                {
                    _notificationService.ShowError($"Failed to delete video: {ex.Message}", ex);
                }
            })
        };

        _modalService.ShowModal(confirmVm);
    }

    private void ConfirmDeleteTablature(TablatureStorageInfo tab)
    {
        var confirmVm = new ConfirmationModalViewModel
        {
            Prompt = $"Delete tablature tab \"{tab.Media.Title}\" ({tab.PageCount} page(s), {ByteSizeFormatter.Format(tab.TotalBytes)}) from \"{tab.Song.Title}\"?",
            ConfirmText = "Delete Tablature",
            CancelText = "Cancel",
            CancelCommand = ReactiveCommand.Create(_modalService.CloseModal),
            ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
            {
                _modalService.CloseModal();
                try
                {
                    if (PrepareForSongModificationAsync != null)
                        await PrepareForSongModificationAsync(tab.Song.Id);

                    var freed = await _storageService.DeleteTablatureAsync(tab.Song, tab.Media);
                    _notificationService.ShowSuccess($"Deleted tablature tab and freed {ByteSizeFormatter.Format(freed)}.");
                    await ScanAsync();
                }
                catch (Exception ex)
                {
                    _notificationService.ShowError($"Failed to delete tablature: {ex.Message}", ex);
                }
            })
        };

        _modalService.ShowModal(confirmVm);
    }

    private void ConfirmDeleteSong(SongStorageInfo song)
    {
        var confirmVm = new ConfirmationModalViewModel
        {
            Prompt = $"Permanently delete the song \"{song.Song.Title}\" along with all of its videos, tablatures, notes, and loop sections ({ByteSizeFormatter.Format(song.TotalBytes)})?",
            ConfirmText = "Delete Song",
            CancelText = "Cancel",
            CancelCommand = ReactiveCommand.Create(_modalService.CloseModal),
            ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
            {
                _modalService.CloseModal();
                try
                {
                    if (PrepareForSongModificationAsync != null)
                        await PrepareForSongModificationAsync(song.Song.Id);

                    var freed = await _storageService.DeleteSongAsync(song.Song);
                    _notificationService.ShowSuccess($"Deleted \"{song.Song.Title}\" and freed {ByteSizeFormatter.Format(freed)}.");
                    await ScanAsync();
                }
                catch (Exception ex)
                {
                    _notificationService.ShowError($"Failed to delete song: {ex.Message}", ex);
                }
            })
        };

        _modalService.ShowModal(confirmVm);
    }

    private static IBrush CreateBrush(string hex) => new SolidColorBrush(Color.Parse(hex));

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _scanCts?.Cancel();
            _scanCts?.Dispose();
            _scanCts = null;
        }

        base.Dispose(disposing);
    }
}
