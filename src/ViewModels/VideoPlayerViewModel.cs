using System.Text.RegularExpressions;
using SongLibrary.Services.Contracts;
using WebViewControl;

namespace SongLibrary.ViewModels;

public class VideoPlayerViewModel : ViewModelBase
{
    private readonly ILoggingService _loggingService;
    private YoutubePlayerController? _youtubeVideoController;
    private bool _initialized = false;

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

    public VideoPlayerViewModel(ILoggingService loggingService)
    {
        _loggingService = loggingService;
    }

    public void TryInitialize()
    {
        if (_initialized || WebView == null || string.IsNullOrEmpty(VideoUrl))
            return;

        var videoId = GetYoutubeVideoId(VideoUrl);
        if (string.IsNullOrWhiteSpace(videoId))
        {
            _loggingService.Warning("Couldn't find youtube video ID from given video URL.");
            return;
        }

        // _youtubeVideoController = new YoutubePlayerController(WebView, videoId); 
        _youtubeVideoController = new YoutubePlayerController(WebView, "QEJpZjg8GuA");
        _initialized = true;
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
}