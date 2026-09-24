using System.Collections.ObjectModel;
using System.Reactive.Concurrency;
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

    [Reactive] public ObservableCollection<IVideoStreamInfo> VideoStreams { get; set; } = [];
    [Reactive] public ObservableCollection<IAudioStreamInfo> AudioStreams { get; set; } = [];

    [Reactive] public IVideoStreamInfo? SelectedVideoStream { get; set; }
    [Reactive] public IAudioStreamInfo? SelectedAudioStream { get; set; }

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

        // Start loading immediately
        RxApp.MainThreadScheduler.Schedule(LoadDataAsync);
    }

    private async void LoadDataAsync()
    {
        IsLoadingData = true;
        LoadErrorMessage = null;

        try
        {
            // 1. Fetch Video Info (Title, etc) and Manifest in parallel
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

            // 2. Process Video Streams
            var videos = streamManifest.GetVideoOnlyStreams()
                .Where(s => s.Container == Container.Mp4)
                .OrderByDescending(s => s.VideoQuality);

            VideoStreams = new ObservableCollection<IVideoStreamInfo>(videos);

            // 3. Process Audio Streams
            var audios = streamManifest.GetAudioOnlyStreams()
                .OrderByDescending(s => s.Bitrate);

            AudioStreams = new ObservableCollection<IAudioStreamInfo>(audios);

            // 4. Set Defaults
            SelectedVideoStream = VideoStreams.FirstOrDefault();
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
}