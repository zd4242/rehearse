using System.Collections.ObjectModel;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Services.Contracts;
using YoutubeExplode.Videos.Streams;

namespace Rehearse.Features.Shared.Modals.YouTubeDownload;

public class YouTubeDownloadModalViewModel : ViewModelBase
{
    private readonly IYouTubeVideoDownloaderService _downloaderService;
    private readonly string _videoUrl;
    private IReadOnlyList<IVideoStreamInfo> _allVideoStreams = [];

    [Reactive] public ObservableCollection<VideoStreamOption> VideoStreams { get; set; } = [];
    [Reactive] public ObservableCollection<IAudioStreamInfo> AudioStreams { get; set; } = [];

    [Reactive] public VideoStreamOption? SelectedVideoStream { get; set; }
    [Reactive] public IAudioStreamInfo? SelectedAudioStream { get; set; }

    [Reactive] public bool ShowSmallerAv1Options { get; set; }
    [Reactive] public bool HasAlternativeAv1Options { get; set; }

    [Reactive] public double DownloadProgress { get; set; }
    [Reactive] public bool IsDownloading { get; set; }

    [Reactive] public bool IsLoadingData { get; set; }
    [Reactive] public string? LoadErrorMessage { get; set; }
    [Reactive] public string Title { get; set; } = "Loading video information...";
    public string? VideoTitle { get; private set; }

    public ICommand? ConfirmCommand { get; set; }
    public ICommand? CancelCommand { get; set; }

    public YouTubeDownloadModalViewModel(string videoUrl, IYouTubeVideoDownloaderService downloaderService)
    {
        _videoUrl = videoUrl;
        _downloaderService = downloaderService;

        this.WhenAnyValue(x => x.ShowSmallerAv1Options)
            .Skip(1)
            .Subscribe(_ => RebuildVideoOptions())
            .DisposeWith(Disposables);

        // Start loading immediately
        RxApp.MainThreadScheduler.Schedule(LoadDataAsync);
    }

    private async void LoadDataAsync()
    {
        IsLoadingData = true;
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
                Title = "Error";
                return;
            }

            VideoTitle = video.Title;
            Title = $"Download options for: {video.Title}";

            _allVideoStreams = VideoStreamOption.DeduplicateMp4Streams(streamManifest.GetVideoOnlyStreams());
            HasAlternativeAv1Options = VideoStreamOption.HasAlternativeAv1Options(_allVideoStreams);
            RebuildVideoOptions();

            var audios = streamManifest.GetAudioOnlyStreams()
                .OrderByDescending(s => s.Bitrate);

            AudioStreams = new ObservableCollection<IAudioStreamInfo>(audios);
            SelectedAudioStream = AudioStreams.FirstOrDefault();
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
        var options = VideoStreamOption.BuildOptions(_allVideoStreams, ShowSmallerAv1Options);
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
            SelectedVideoStream = options.FirstOrDefault();
        }
    }
}