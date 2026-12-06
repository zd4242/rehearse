using System.Collections.ObjectModel;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Enums;
using Rehearse.Services.Contracts;
using YoutubeExplode.Videos.Streams;

namespace Rehearse.Features.Shared.Modals.YouTubeDownload;

public class YouTubeDownloadModalViewModel : ViewModelBase
{
    private readonly IYouTubeVideoDownloaderService _downloaderService;
    private readonly string _videoUrl;
    private readonly DefaultDownloadQuality _defaultQuality;
    private IReadOnlyList<IVideoStreamInfo> _allVideoStreams = [];

    [Reactive] public ObservableCollection<VideoStreamOption> VideoStreams { get; set; } = [];
    [Reactive] public ObservableCollection<AudioStreamOption> AudioStreams { get; set; } = [];

    [Reactive] public VideoStreamOption? SelectedVideoStream { get; set; }
    [Reactive] public AudioStreamOption? SelectedAudioStream { get; set; }

    [Reactive] public bool ShowAv1Options { get; set; }
    [Reactive] public bool HasAlternativeAv1Options { get; set; }
    [Reactive] public bool IsAdvancedExpanded { get; set; }

    [Reactive] public double DownloadProgress { get; set; }
    [Reactive] public bool IsDownloading { get; set; }

    [Reactive] public bool IsLoadingData { get; set; }
    [Reactive] public bool HasLoadedData { get; set; }
    [Reactive] public string? LoadErrorMessage { get; set; }
    [Reactive] public string? VideoTitle { get; private set; }

    [ObservableAsProperty] public string DownloadSummary { get; } = string.Empty;
    [ObservableAsProperty] public string DownloadStatusText { get; } = string.Empty;

    public ICommand? ConfirmCommand { get; set; }
    public ICommand? CancelCommand { get; set; }
    public ICommand ToggleAdvancedCommand { get; }

    public YouTubeDownloadModalViewModel(
        string videoUrl,
        IYouTubeVideoDownloaderService downloaderService,
        DefaultDownloadQuality defaultQuality = DefaultDownloadQuality.Highest)
    {
        _videoUrl = videoUrl;
        _downloaderService = downloaderService;
        _defaultQuality = defaultQuality;

        ToggleAdvancedCommand = ReactiveCommand.Create(() =>
        {
            IsAdvancedExpanded = !IsAdvancedExpanded;
        });

        this.WhenAnyValue(x => x.ShowAv1Options)
            .Skip(1)
            .Subscribe(_ => RebuildVideoOptions())
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.SelectedVideoStream, x => x.SelectedAudioStream, FormatDownloadSummary)
            .ToPropertyEx(this, x => x.DownloadSummary)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.DownloadProgress, FormatDownloadStatus)
            .ToPropertyEx(this, x => x.DownloadStatusText)
            .DisposeWith(Disposables);

        RxApp.MainThreadScheduler.Schedule(LoadDataAsync);
    }

    private async void LoadDataAsync()
    {
        IsLoadingData = true;
        HasLoadedData = false;
        LoadErrorMessage = null;

        try
        {
            var videoTask = _downloaderService.GetVideoInfoAsync(_videoUrl);
            var manifestTask = _downloaderService.GetStreamManifestAsync(_videoUrl);

            await Task.WhenAll(videoTask, manifestTask);

            var video = await videoTask;
            var streamManifest = await manifestTask;

            if (video == null || streamManifest == null)
            {
                LoadErrorMessage = "Failed to retrieve video information.";
                return;
            }

            VideoTitle = video.Title;

            _allVideoStreams = VideoStreamOption.DeduplicateMp4Streams(streamManifest.GetVideoOnlyStreams());
            HasAlternativeAv1Options = VideoStreamOption.HasAlternativeAv1Options(_allVideoStreams);
            RebuildVideoOptions();

            var audioOptions = AudioStreamOption.BuildOptions(streamManifest.GetAudioOnlyStreams());
            AudioStreams = new ObservableCollection<AudioStreamOption>(audioOptions);
            SelectedAudioStream = AudioStreams.FirstOrDefault();

            HasLoadedData = true;
        }
        catch (Exception)
        {
            LoadErrorMessage = "An unexpected error occurred while loading video data.";
        }
        finally
        {
            IsLoadingData = false;
        }
    }

    private void RebuildVideoOptions()
    {
        var previousSelection = SelectedVideoStream;
        var options = VideoStreamOption.BuildOptions(_allVideoStreams, ShowAv1Options);
        VideoStreams = new ObservableCollection<VideoStreamOption>(options);

        if (previousSelection != null)
        {
            SelectedVideoStream =
                options.FirstOrDefault(o => ReferenceEquals(o.Stream, previousSelection.Stream))
                ?? options.FirstOrDefault(o => o.Stream.VideoQuality.Label == previousSelection.Stream.VideoQuality.Label)
                ?? options.FirstOrDefault();
        }
        else
        {
            SelectedVideoStream = VideoStreamOption.SelectDefaultOption(options, _defaultQuality);
        }
    }

    private static string FormatDownloadSummary(VideoStreamOption? video, AudioStreamOption? audio)
    {
        if (video == null || audio == null)
            return string.Empty;

        var totalMb = video.Stream.Size.MegaBytes + audio.Stream.Size.MegaBytes;
        return $"Estimated total: {totalMb:F1} MB  ·  Audio: {audio.ShortLabel}";
    }

    private static string FormatDownloadStatus(double progress)
    {
        if (progress >= 96)
            return "Merging video and audio...";

        return $"Downloading... {progress:F0}%";
    }
}