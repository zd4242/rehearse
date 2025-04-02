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
    private YoutubePlayerController? _youtubePlayerController;
    private bool _initialized = false;
    private bool _isDisposed = false;

    [Reactive] public bool IsWebViewVisible { get; private set; } = true;

    private WebView? _webView;
    public WebView? WebView
    {
        get => _webView;
        set
        {
            _webView = value;
            TryInitialize();
        }
    }

    public string? _videoUrl;
    public string? VideoUrl
    {
        get => _videoUrl;
        set
        {
            _videoUrl = value;
            TryInitialize();
        }
    }

    // Commands
    // public ReactiveCommand<Unit, Unit> PlayPauseCommand { get; }
    // public ReactiveCommand<Unit, Unit> SkipForwardCommand { get; }
    // public ReactiveCommand<Unit, Unit> SkipBackwardCommand { get; }

    public VideoPlayerViewModel(IModalService modalService, ILoggingService loggingService)
    {
        _modalService = modalService;
        _loggingService = loggingService;

        Disposables.Add(
            _modalService.WhenAnyValue(x => x.IsModalOpen)
                .ObserveOn(RxApp.MainThreadScheduler) // Ensure updates happen on UI thread
                .Subscribe(isModalOpen =>
                {
                    IsWebViewVisible = !isModalOpen;
                    _loggingService.Debug($"WebView visibility set to: {IsWebViewVisible}");
                })
        );
    }

    public void TryInitialize()
    {
        if (_isDisposed || _initialized || WebView == null || string.IsNullOrEmpty(VideoUrl))
            return;

        var videoId = GetYoutubeVideoId(VideoUrl);
        if (string.IsNullOrWhiteSpace(videoId))
        {
            _loggingService.Warning("Couldn't find youtube video ID from given video URL.");
            return;
        }

        try
        {
            //_youtubePlayerController = new YoutubePlayerController(WebView, videoId);
            _youtubePlayerController = new YoutubePlayerController(WebView, "QEJpZjg8GuA"); // Using test ID for now
            _initialized = true;
            _loggingService.Information($"YoutubePlayerController initialized for video ID: {videoId}");
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Failed to initialize YoutubePlayerController: {ex.Message}", ex);
        }
    }

    private string? GetYoutubeVideoId(string url)
    {
        // Regular expression to match YouTube video IDs in various URL formats
        var pattern = @"(?:https?:\/\/)?(?:www\.)?(?:youtube\.com\/(?:[^\/\n\s]+\/\S+\/|(?:v|e(?:mbed)?)\/|\S*?[?&]v=)|youtu\.be\/)([a-zA-Z0-9_-]{11})";
        var regex = new Regex(pattern, RegexOptions.Compiled);
        var match = regex.Match(url);

        if (match.Success)
        {
            return match.Groups[1].Value;
        }
        return null;
    }

    protected override void Dispose(bool disposing)
    {
        if (!_isDisposed)
        {
            if (disposing)
            {
                // Stop the video playback
                _youtubePlayerController?.StopVideo();

                // Clear WebView content
                try
                {
                    if (_webView != null)
                    {
                        _webView.LoadHtml("<html><body></body></html>");
                        _loggingService.Debug("WebView content cleared.");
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

                _youtubePlayerController = null;
                _webView = null;
            }

            _isDisposed = true;
            base.Dispose(disposing);
            _loggingService.Debug("VideoPlayerViewModel disposed.");
        }
    }
}