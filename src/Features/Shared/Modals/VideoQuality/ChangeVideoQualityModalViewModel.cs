using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Threading;
using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Enums;
using Rehearse.Features.Shared.Modals.YouTubeDownload;
using Rehearse.Models.Storage;
using Rehearse.Services.Contracts;
using YoutubeExplode.Videos.Streams;

namespace Rehearse.Features.Shared.Modals.VideoQuality;

public sealed record ResolutionTargetOption(int? MaxHeight, string Label);
public sealed record TranscodePresetOption(VideoTranscodePreset Preset, string Label);

public class ChangeVideoQualityModalViewModel : ViewModelBase
{
    private readonly VideoStorageInfo _videoInfo;
    private readonly IYouTubeVideoDownloaderService _youTubeDownloader;
    private readonly IVideoOptimizationService _optimizationService;
    private readonly Func<Guid, Task>? _prepareForSongModificationAsync;
    private readonly Action<VideoOptimizationResult> _onCompleted;
    private readonly Action _onCancel;

    private IReadOnlyList<IVideoStreamInfo> _allVideoStreams = [];
    private CancellationTokenSource? _workCts;

    public string VideoDisplayTitle =>
        !string.IsNullOrWhiteSpace(_videoInfo.Media.VideoTitle)
            ? _videoInfo.Media.VideoTitle
            : _videoInfo.Media.Title;

    public string SongTitle => _videoInfo.Song.Title;

    public string CurrentSummary { get; }

    [Reactive] public bool IsYouTubeMode { get; set; }
    [ObservableAsProperty] public bool IsLocalMode { get; }

    [Reactive] public string YouTubeUrlInput { get; set; }
    [Reactive] public bool IsLoadingStreams { get; set; }
    [Reactive] public bool HasLoadedStreams { get; set; }
    [Reactive] public string? LoadErrorMessage { get; set; }

    [Reactive] public ObservableCollection<VideoStreamOption> VideoStreams { get; set; } = [];
    [Reactive] public ObservableCollection<AudioStreamOption> AudioStreams { get; set; } = [];
    [Reactive] public VideoStreamOption? SelectedVideoStream { get; set; }
    [Reactive] public AudioStreamOption? SelectedAudioStream { get; set; }
    [Reactive] public bool ShowAv1Options { get; set; }
    [Reactive] public bool HasAlternativeAv1Options { get; set; }
    [Reactive] public bool IsAdvancedExpanded { get; set; }

    public IReadOnlyList<ResolutionTargetOption> ResolutionTargets { get; }
    public IReadOnlyList<TranscodePresetOption> PresetOptions { get; }

    [Reactive] public ResolutionTargetOption SelectedResolutionTarget { get; set; }
    [Reactive] public TranscodePresetOption SelectedPreset { get; set; }

    [Reactive] public bool IsProcessing { get; set; }
    [Reactive] public double ProgressPercent { get; set; }
    [Reactive] public string StatusText { get; set; } = string.Empty;

    [ObservableAsProperty] public string YouTubeEstimateSummary { get; } = string.Empty;
    [ObservableAsProperty] public string ConfirmButtonText { get; } = "Apply";

    public ReactiveCommand<Unit, Unit> SelectYouTubeModeCommand { get; }
    public ReactiveCommand<Unit, Unit> SelectLocalModeCommand { get; }
    public ReactiveCommand<Unit, Unit> FetchYouTubeStreamsCommand { get; }
    public ReactiveCommand<Unit, Unit> ToggleAdvancedCommand { get; }
    public ReactiveCommand<Unit, Unit> ConfirmCommand { get; }
    public ICommand CancelCommand { get; }

    public ChangeVideoQualityModalViewModel(
        VideoStorageInfo videoInfo,
        IYouTubeVideoDownloaderService youTubeDownloader,
        IVideoOptimizationService optimizationService,
        Func<Guid, Task>? prepareForSongModificationAsync,
        Action<VideoOptimizationResult> onCompleted,
        Action onCancel)
    {
        _videoInfo = videoInfo;
        _youTubeDownloader = youTubeDownloader;
        _optimizationService = optimizationService;
        _prepareForSongModificationAsync = prepareForSongModificationAsync;
        _onCompleted = onCompleted;
        _onCancel = onCancel;

        var parts = new List<string> { videoInfo.QualityLabel };
        if (!string.IsNullOrWhiteSpace(videoInfo.VideoCodecDisplay))
            parts.Add(videoInfo.VideoCodecDisplay);
        if (!string.IsNullOrWhiteSpace(videoInfo.AudioSummary))
            parts.Add(videoInfo.AudioSummary);
        parts.Add(ByteSizeFormatter.Format(videoInfo.VideoBytes));
        CurrentSummary = string.Join(" · ", parts);

        YouTubeUrlInput = videoInfo.ResolvedYouTubeUrl ?? string.Empty;
        IsYouTubeMode = !string.IsNullOrWhiteSpace(YouTubeUrlInput);

        ResolutionTargets = BuildResolutionTargets(videoInfo.QualitySortRank);
        SelectedResolutionTarget = ResolutionTargets.FirstOrDefault(r => r.MaxHeight == 720)
                                   ?? ResolutionTargets.First();

        PresetOptions =
        [
            new TranscodePresetOption(VideoTranscodePreset.High, VideoTranscodePreset.High.ToDisplayName()),
            new TranscodePresetOption(VideoTranscodePreset.Balanced, VideoTranscodePreset.Balanced.ToDisplayName()),
            new TranscodePresetOption(VideoTranscodePreset.Compact, VideoTranscodePreset.Compact.ToDisplayName())
        ];
        SelectedPreset = PresetOptions[1];

        this.WhenAnyValue(x => x.IsYouTubeMode)
            .Select(isYt => !isYt)
            .ToPropertyEx(this, x => x.IsLocalMode)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.IsYouTubeMode)
            .Select(isYt => isYt ? "Re-download" : "Transcode")
            .ToPropertyEx(this, x => x.ConfirmButtonText)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.SelectedVideoStream, x => x.SelectedAudioStream, FormatYouTubeEstimate)
            .ToPropertyEx(this, x => x.YouTubeEstimateSummary)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.ShowAv1Options)
            .Skip(1)
            .Subscribe(_ => RebuildVideoOptions())
            .DisposeWith(Disposables);

        var notProcessing = this.WhenAnyValue(x => x.IsProcessing).Select(p => !p);

        SelectYouTubeModeCommand = ReactiveCommand.Create(() =>
        {
            IsYouTubeMode = true;
            if (!HasLoadedStreams && !IsLoadingStreams && !string.IsNullOrWhiteSpace(YouTubeUrlInput))
                _ = LoadYouTubeStreamsAsync();
        }, notProcessing).DisposeWith(Disposables);

        SelectLocalModeCommand = ReactiveCommand.Create(() =>
        {
            IsYouTubeMode = false;
        }, notProcessing).DisposeWith(Disposables);

        var canFetch = this.WhenAnyValue(
            x => x.YouTubeUrlInput,
            x => x.IsLoadingStreams,
            x => x.IsProcessing,
            (url, loading, processing) => !string.IsNullOrWhiteSpace(url) && !loading && !processing);

        FetchYouTubeStreamsCommand = ReactiveCommand.CreateFromTask(LoadYouTubeStreamsAsync, canFetch)
            .DisposeWith(Disposables);

        ToggleAdvancedCommand = ReactiveCommand.Create(() =>
        {
            IsAdvancedExpanded = !IsAdvancedExpanded;
        }, notProcessing).DisposeWith(Disposables);

        var canConfirm = this.WhenAnyValue(
            x => x.IsYouTubeMode,
            x => x.IsProcessing,
            x => x.IsLoadingStreams,
            x => x.SelectedVideoStream,
            x => x.SelectedAudioStream,
            (isYt, processing, loading, video, audio) =>
            {
                if (processing || loading)
                    return false;

                return isYt
                    ? video != null && audio != null
                    : !_videoInfo.IsMissing;
            });

        ConfirmCommand = ReactiveCommand.CreateFromTask(ExecuteAsync, canConfirm)
            .DisposeWith(Disposables);

        CancelCommand = ReactiveCommand.Create(() =>
        {
            _workCts?.Cancel();
            _onCancel();
        }).DisposeWith(Disposables);

        if (IsYouTubeMode)
            RxApp.MainThreadScheduler.Schedule(() => _ = LoadYouTubeStreamsAsync());
    }

    private async Task LoadYouTubeStreamsAsync()
    {
        if (string.IsNullOrWhiteSpace(YouTubeUrlInput))
            return;

        IsLoadingStreams = true;
        HasLoadedStreams = false;
        LoadErrorMessage = null;

        try
        {
            var manifest = await _youTubeDownloader.GetStreamManifestAsync(YouTubeUrlInput.Trim());
            if (manifest == null)
            {
                LoadErrorMessage = "Could not fetch YouTube formats. Check the URL or switch to Local FFmpeg Transcode.";
                return;
            }

            _allVideoStreams = VideoStreamOption.DeduplicateMp4Streams(manifest.GetVideoOnlyStreams());
            HasAlternativeAv1Options = VideoStreamOption.HasAlternativeAv1Options(_allVideoStreams);
            RebuildVideoOptions();

            var audioOptions = AudioStreamOption.BuildOptions(manifest.GetAudioOnlyStreams());
            AudioStreams = new ObservableCollection<AudioStreamOption>(audioOptions);
            SelectedAudioStream = AudioStreams.FirstOrDefault();

            HasLoadedStreams = VideoStreams.Count > 0 && AudioStreams.Count > 0;
            if (!HasLoadedStreams)
                LoadErrorMessage = "No compatible MP4 video/audio streams were found for this URL.";
        }
        catch (Exception ex)
        {
            LoadErrorMessage = $"Failed to load YouTube streams: {ex.Message}";
        }
        finally
        {
            IsLoadingStreams = false;
        }
    }

    private void RebuildVideoOptions()
    {
        var previous = SelectedVideoStream;
        var options = VideoStreamOption.BuildOptions(_allVideoStreams, ShowAv1Options);
        VideoStreams = new ObservableCollection<VideoStreamOption>(options);

        if (previous != null)
        {
            SelectedVideoStream =
                options.FirstOrDefault(o => ReferenceEquals(o.Stream, previous.Stream))
                ?? options.FirstOrDefault(o => o.Stream.VideoQuality.Label == previous.Stream.VideoQuality.Label)
                ?? options.FirstOrDefault();
            return;
        }

        // Default to one step below current height when possible so reducing size is one click.
        var currentHeight = _videoInfo.QualitySortRank;
        var smaller = currentHeight > 0
            ? options.FirstOrDefault(o => o.Stream.VideoQuality.MaxHeight < currentHeight)
            : null;
        SelectedVideoStream = smaller ?? options.FirstOrDefault();
    }

    private async Task ExecuteAsync()
    {
        _workCts = new CancellationTokenSource();
        var ct = _workCts.Token;

        IsProcessing = true;
        ProgressPercent = 0;

        try
        {
            if (_prepareForSongModificationAsync != null)
                await _prepareForSongModificationAsync(_videoInfo.Song.Id);

            VideoOptimizationResult result;
            if (IsYouTubeMode && SelectedVideoStream != null && SelectedAudioStream != null)
            {
                StatusText = "Downloading from YouTube...";
                var progress = new Progress<double>(p =>
                {
                    ProgressPercent = p * 100;
                    StatusText = p >= 0.96
                        ? "Merging video and audio..."
                        : $"Downloading... {p * 100:F0}%";
                });

                result = await _optimizationService.ReplaceFromYouTubeAsync(
                    _videoInfo.Song,
                    _videoInfo.Media,
                    YouTubeUrlInput.Trim(),
                    SelectedVideoStream.Stream,
                    SelectedAudioStream.Stream,
                    progress,
                    ct);
            }
            else
            {
                StatusText = "Transcoding video with FFmpeg (audio untouched)...";
                var progress = new Progress<double>(p =>
                {
                    ProgressPercent = p * 100;
                    StatusText = $"Transcoding locally... {p * 100:F0}%";
                });

                result = await _optimizationService.TranscodeLocallyAsync(
                    _videoInfo.Song,
                    _videoInfo.Media,
                    SelectedResolutionTarget.MaxHeight,
                    SelectedPreset.Preset,
                    progress,
                    ct);
            }

            if (result.Outcome != VideoOptimizationOutcome.Cancelled)
                _onCompleted(result);
        }
        finally
        {
            IsProcessing = false;
            _workCts?.Dispose();
            _workCts = null;
        }
    }

    private string FormatYouTubeEstimate(VideoStreamOption? video, AudioStreamOption? audio)
    {
        if (video == null || audio == null)
            return string.Empty;

        var estimatedBytes = video.Stream.Size.Bytes + audio.Stream.Size.Bytes;
        var diff = _videoInfo.VideoBytes - estimatedBytes;
        var deltaText = diff > 0
            ? $"saves ~{ByteSizeFormatter.Format(diff)}"
            : diff < 0
                ? $"+{ByteSizeFormatter.Format(-diff)} larger"
                : "same size";

        return $"Estimated: {ByteSizeFormatter.Format(estimatedBytes)} ({deltaText}) · Audio: {audio.ShortLabel}";
    }

    private static IReadOnlyList<ResolutionTargetOption> BuildResolutionTargets(int currentHeight)
    {
        var list = new List<ResolutionTargetOption>();
        int[] candidates = [1080, 720, 480, 360];

        foreach (var h in candidates)
        {
            if (currentHeight <= 0 || h <= currentHeight)
                list.Add(new ResolutionTargetOption(h, $"{h}p"));
        }

        list.Add(new ResolutionTargetOption(null, "Keep original resolution (re-encode only)"));
        return list;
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
