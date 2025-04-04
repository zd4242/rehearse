using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Text.RegularExpressions;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using SongLibrary.Services.Contracts;
using WebViewControl;

namespace SongLibrary.ViewModels;

public class VideoPlayerViewModel : ViewModelBase
{
    private readonly IModalService _modalService;
    private readonly ILoggingService _loggingService;
    private bool _isInitializing = false;
    private bool _isDisposed = false;

    [Reactive] public WebView? WebView { get; set; }
    [Reactive] private YoutubePlayerController? YoutubePlayerController { get; set; }
    [Reactive] public string? VideoUrl { get; set; }
    [Reactive] public bool IsWebViewVisible { get; private set; } = true;

    [Reactive] public double CurrentTime { get; private set; }
    [Reactive] public double Duration { get; private set; }
    [Reactive] public string? PlayerState { get; private set; }
    [Reactive] public bool IsPlaying { get; private set; } // Derived state for convenience

    // Commands
    // public ReactiveCommand<Unit, Unit> PlayPauseCommand { get; }
    // public ReactiveCommand<Unit, Unit> SkipForwardCommand { get; }
    // public ReactiveCommand<Unit, Unit> SkipBackwardCommand { get; }

    public VideoPlayerViewModel(IModalService modalService, ILoggingService loggingService)
    {
        _modalService = modalService;
        _loggingService = loggingService;

        _modalService.WhenAnyValue(x => x.IsModalOpen)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(isModalOpen => IsWebViewVisible = !isModalOpen)
            .DisposeWith(Disposables);

        // Call `InitializeVideoPlayer` when we have both the WebView component and the video URL
        this.WhenAnyValue(x => x.WebView, x => x.VideoUrl)
            .Where(tuple => tuple.Item1 != null && !string.IsNullOrWhiteSpace(tuple.Item2))
            .Take(1) // Only initialize once
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(tuple => InitializeVideoPlayer(tuple.Item1!, tuple.Item2!)) // Non-null asserted due to Where filter
            .DisposeWith(Disposables);

        // Synchronize viewmodel's properties with the youtube player controller
        this.WhenAnyValue(x => x.YoutubePlayerController)
            .WhereNotNull()
            .Subscribe(controller =>
            {
                _loggingService.Debug("YoutubePlayerController detected. Setting up bindings.");

                controller.WhenAnyValue(x => x.CurrentTime)
                          .ObserveOn(RxApp.MainThreadScheduler)
                          .BindTo(this, vm => vm.CurrentTime)
                          .DisposeWith(Disposables);

                controller.WhenAnyValue(x => x.Duration)
                          .ObserveOn(RxApp.MainThreadScheduler)
                          .BindTo(this, vm => vm.Duration)
                          .DisposeWith(Disposables);

                controller.WhenAnyValue(x => x.PlayerState)
                          .ObserveOn(RxApp.MainThreadScheduler)
                          .Do(state => _loggingService.Information($"Player state changed: {state}")) // Add logging (remove later?)
                          .BindTo(this, vm => vm.PlayerState)
                          .DisposeWith(Disposables);

                // Derived state
                controller.WhenAnyValue(x => x.PlayerState)
                          .Select(state => state == "Playing")
                          .ObserveOn(RxApp.MainThreadScheduler)
                          .BindTo(this, vm => vm.IsPlaying)
                          .DisposeWith(Disposables);
            })
            .DisposeWith(Disposables);
    }

    private void InitializeVideoPlayer(WebView webView, string videoUrl)
    {
        if (_isInitializing || YoutubePlayerController != null)
            return; // Already initialized or initializing

        _isInitializing = true;

        var videoId = GetYoutubeVideoId(videoUrl);
        if (string.IsNullOrWhiteSpace(videoId))
        {
            _loggingService.Warning($"Couldn't find youtube video ID from URL: {videoUrl}");
            _isInitializing = false;
            return;
        }

        try
        {
            videoId = "QEJpZjg8GuA"; // TODO: Use test ID for now, remove latter

            YoutubePlayerController = new YoutubePlayerController(webView, videoId);

            _loggingService.Information($"YoutubePlayerController assigned for video ID: {videoId}");
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Failed to initialize YoutubePlayerController: {ex.Message}", ex);
            YoutubePlayerController = null; // Ensure it's null on failure
        }
        finally
        {
            _isInitializing = false;
        }
    }

    private string? GetYoutubeVideoId(string url)
    {
        // Regular expression to match YouTube video IDs in various URL formats
        var pattern = @"(?:https?:\/\/)?(?:www\.)?(?:youtube\.com\/(?:[^\/\n\s]+\/\S+\/|(?:v|e(?:mbed)?)\/|\S*?[?&]v=)|youtu\.be\/)([a-zA-Z0-9_-]{11})";
        var regex = new Regex(pattern, RegexOptions.Compiled);
        var match = regex.Match(url);

        if (match.Success && match.Groups.Count > 1)
            return match.Groups[1].Value;

        return null;
    }

    protected override void Dispose(bool disposing)
    {
        if (!_isDisposed)
        {
            if (disposing)
            {
                // Stop the video playback
                YoutubePlayerController?.StopVideo();

                // Clear WebView content (didn't seem to do this manually)
                try
                {
                    if (WebView != null)
                    {
                        WebView.LoadHtml(string.Empty);
                        _loggingService.Debug("WebView reference exists during ViewModel dispose.");
                    }
                }
                catch (ObjectDisposedException ode)
                {
                    _loggingService.Warning($"WebView was already disposed during cleanup: {ode.Message}");
                }
                catch (Exception ex)
                {
                    _loggingService.Error($"Error clearing WebView content during Dispose: {ex.Message}", ex);
                }

                YoutubePlayerController = null;
                WebView = null;
            }

            _isDisposed = true;
            base.Dispose(disposing);
            _loggingService.Debug("VideoPlayerViewModel disposed.");
        }
    }
}