using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Threading;
using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Enums;
using Rehearse.Features.Shared.Modals.VideoQuality;
using Rehearse.Models.Storage;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.Shared.Modals.BatchOptimize;

public class BatchOptimizeCandidateViewModel : ViewModelBase
{
    public VideoStorageInfo VideoInfo { get; }

    [Reactive] public bool IsSelected { get; set; } = true;

    public string SongTitle => VideoInfo.Song.Title;
    public string VideoTitle =>
        !string.IsNullOrWhiteSpace(VideoInfo.Media.VideoTitle)
            ? VideoInfo.Media.VideoTitle
            : VideoInfo.Media.Title;
    public string QualityLabel => VideoInfo.QualityLabel;
    public string SizeFormatted => ByteSizeFormatter.Format(VideoInfo.VideoBytes);
    public string MethodBadge => !string.IsNullOrWhiteSpace(VideoInfo.ResolvedYouTubeUrl) ? "YouTube" : "FFmpeg";

    public BatchOptimizeCandidateViewModel(VideoStorageInfo videoInfo)
    {
        VideoInfo = videoInfo;
    }
}

public class BatchOptimizeModalViewModel : ViewModelBase
{
    private readonly IReadOnlyList<VideoStorageInfo> _allVideos;
    private readonly IVideoOptimizationService _optimizationService;
    private readonly Func<Guid, Task>? _prepareForSongModificationAsync;
    private readonly Action<BatchOptimizeSummary> _onFinished;
    private readonly Action _onClose;

    private CancellationTokenSource? _workCts;

    public IReadOnlyList<ResolutionTargetOption> ResolutionTargets { get; }
    public IReadOnlyList<TranscodePresetOption> PresetOptions { get; }

    [Reactive] public ResolutionTargetOption SelectedTarget { get; set; }
    [Reactive] public TranscodePresetOption SelectedPreset { get; set; }

    [Reactive] public ObservableCollection<BatchOptimizeCandidateViewModel> Candidates { get; set; } = [];
    [Reactive] public string SelectionSummary { get; private set; } = string.Empty;

    [Reactive] public bool IsRunning { get; set; }
    [Reactive] public bool IsFinished { get; set; }
    [Reactive] public string OverallStatusText { get; set; } = string.Empty;
    [Reactive] public string CurrentVideoStatusText { get; set; } = string.Empty;
    [Reactive] public double CurrentVideoPercent { get; set; }
    [Reactive] public double OverallPercent { get; set; }
    [Reactive] public string SavedSoFarText { get; set; } = string.Empty;
    [Reactive] public string CompletionSummaryText { get; set; } = string.Empty;

    public ReactiveCommand<Unit, Unit> SelectAllCommand { get; }
    public ReactiveCommand<Unit, Unit> DeselectAllCommand { get; }
    public ReactiveCommand<Unit, Unit> StartCommand { get; }
    public ICommand CancelOrCloseCommand { get; }

    public BatchOptimizeModalViewModel(
        IReadOnlyList<VideoStorageInfo> allVideos,
        IVideoOptimizationService optimizationService,
        Func<Guid, Task>? prepareForSongModificationAsync,
        Action<BatchOptimizeSummary> onFinished,
        Action onClose)
    {
        _allVideos = allVideos;
        _optimizationService = optimizationService;
        _prepareForSongModificationAsync = prepareForSongModificationAsync;
        _onFinished = onFinished;
        _onClose = onClose;

        ResolutionTargets =
        [
            new ResolutionTargetOption(1080, "1080p"),
            new ResolutionTargetOption(720, "720p (recommended)"),
            new ResolutionTargetOption(480, "480p"),
            new ResolutionTargetOption(360, "360p")
        ];
        SelectedTarget = ResolutionTargets[1];

        PresetOptions =
        [
            new TranscodePresetOption(VideoTranscodePreset.High, VideoTranscodePreset.High.ToDisplayName()),
            new TranscodePresetOption(VideoTranscodePreset.Balanced, VideoTranscodePreset.Balanced.ToDisplayName()),
            new TranscodePresetOption(VideoTranscodePreset.Compact, VideoTranscodePreset.Compact.ToDisplayName())
        ];
        SelectedPreset = PresetOptions[1];

        this.WhenAnyValue(x => x.SelectedTarget)
            .Subscribe(_ => RebuildCandidates())
            .DisposeWith(Disposables);

        var notRunning = this.WhenAnyValue(x => x.IsRunning, x => x.IsFinished, (running, finished) => !running && !finished);

        SelectAllCommand = ReactiveCommand.Create(() =>
        {
            foreach (var c in Candidates)
                c.IsSelected = true;

            UpdateSelectionSummary();
        }, notRunning).DisposeWith(Disposables);

        DeselectAllCommand = ReactiveCommand.Create(() =>
        {
            foreach (var c in Candidates)
                c.IsSelected = false;

            UpdateSelectionSummary();
        }, notRunning).DisposeWith(Disposables);

        var canStart = this.WhenAnyValue(
            x => x.IsRunning,
            x => x.IsFinished,
            x => x.SelectionSummary,
            (running, finished, _) => !running && !finished && Candidates.Any(c => c.IsSelected));

        StartCommand = ReactiveCommand.CreateFromTask(RunBatchAsync, canStart)
            .DisposeWith(Disposables);

        CancelOrCloseCommand = ReactiveCommand.Create(() =>
        {
            if (IsRunning)
                _workCts?.Cancel();
            else
                _onClose();
        }).DisposeWith(Disposables);

        RebuildCandidates();
    }

    private void RebuildCandidates()
    {
        var maxHeight = SelectedTarget.MaxHeight ?? 720;
        var matching = _allVideos
            .Where(v => !v.IsMissing && v.QualitySortRank > maxHeight)
            .OrderByDescending(v => v.VideoBytes)
            .Select(v =>
            {
                var vm = new BatchOptimizeCandidateViewModel(v);
                vm.WhenAnyValue(x => x.IsSelected)
                    .Skip(1)
                    .Subscribe(_ => UpdateSelectionSummary())
                    .DisposeWith(Disposables);
                return vm;
            })
            .ToList();

        Candidates = new ObservableCollection<BatchOptimizeCandidateViewModel>(matching);
        UpdateSelectionSummary();
    }

    private void UpdateSelectionSummary()
    {
        var selected = Candidates.Where(c => c.IsSelected).ToList();
        var totalBytes = selected.Sum(c => c.VideoInfo.VideoBytes);
        SelectionSummary = selected.Count == 0
            ? "No videos selected above this resolution."
            : $"{selected.Count} of {Candidates.Count} videos selected ({ByteSizeFormatter.Format(totalBytes)} currently)";
    }

    private async Task RunBatchAsync()
    {
        var selectedItems = Candidates
            .Where(c => c.IsSelected)
            .Select(c => new BatchOptimizeItem(
                c.VideoInfo.Song,
                c.VideoInfo.Media,
                c.VideoInfo.ResolvedYouTubeUrl,
                c.VideoInfo.VideoBytes,
                $"{c.SongTitle} — {c.VideoTitle}"))
            .ToList();

        if (selectedItems.Count == 0)
            return;

        _workCts = new CancellationTokenSource();
        IsRunning = true;
        IsFinished = false;
        OverallPercent = 0;
        CurrentVideoPercent = 0;
        SavedSoFarText = "Saved so far: 0 B";

        try
        {
            var maxHeight = SelectedTarget.MaxHeight ?? 720;
            var progress = new Progress<BatchOptimizeProgress>(p =>
            {
                OverallStatusText = $"Optimizing {p.CurrentIndex} of {p.TotalCount}: {p.CurrentVideoTitle}";
                CurrentVideoStatusText = p.StatusText;
                CurrentVideoPercent = p.CurrentVideoPercent;
                OverallPercent = ((p.CurrentIndex - 1) + (p.CurrentVideoPercent / 100.0)) / p.TotalCount * 100.0;
                SavedSoFarText = $"Saved so far: {ByteSizeFormatter.Format(p.TotalBytesSavedSoFar)}";
            });

            var summary = await _optimizationService.OptimizeBatchAsync(
                selectedItems,
                maxHeight,
                SelectedPreset.Preset,
                _prepareForSongModificationAsync,
                progress,
                _workCts.Token);

            OverallPercent = 100;
            CurrentVideoPercent = 100;
            IsFinished = true;

            var parts = new List<string>
            {
                $"Optimized {summary.OptimizedCount} video(s)",
                $"freed {ByteSizeFormatter.Format(summary.TotalBytesSaved)}"
            };
            if (summary.SkippedCount > 0)
                parts.Add($"skipped {summary.SkippedCount} (already smaller)");
            if (summary.FailedCount > 0)
                parts.Add($"{summary.FailedCount} failed");
            if (summary.WasCancelled)
                parts.Add("cancelled early");

            CompletionSummaryText = string.Join(" · ", parts);
            _onFinished(summary);
        }
        finally
        {
            IsRunning = false;
            _workCts?.Dispose();
            _workCts = null;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _workCts?.Cancel();
            _workCts?.Dispose();
            _workCts = null;
        }

        base.Dispose(disposing);
    }
}
