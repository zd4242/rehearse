using System.Windows.Input;
using ReactiveUI;
using SongLibrary.Models;
using WebViewControl;

namespace SongLibrary.ViewModels;

public class VideoPlayerViewModel : ViewModelBase
{
    private YouTubePlayerController? _controller;
    private readonly WebView _webView;

    private double _playbackSpeed = 1.0;
    public double PlaybackSpeed
    {
        get => _playbackSpeed;
        set => this.RaiseAndSetIfChanged(ref _playbackSpeed, value);
    }

    private double _volume = 100;
    public double Volume
    {
        get => _volume;
        set
        {
            this.RaiseAndSetIfChanged(ref _volume, value);
            _controller?.SetVolume((int)value);
        }
    }

    public ICommand PlayPauseCommand { get; }
    public ICommand PreviousSectionCommand { get; }
    public ICommand NextSectionCommand { get; }

    public VideoPlayerViewModel(WebView webView)
    {
        _webView = webView;
        _controller = new YouTubePlayerController(_webView);

        PlayPauseCommand = ReactiveCommand.Create(() => _controller?.PlayPauseVideo());
        PreviousSectionCommand = ReactiveCommand.Create(() => { /* TODO */ });
        NextSectionCommand = ReactiveCommand.Create(() => { /* TODO */ });
    }

    public void LoadVideo(string? url)
    {
        if (!string.IsNullOrEmpty(url))
        {
            _controller?.SetAddress(url);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _controller = null;
        }
        base.Dispose(disposing);
    }
}