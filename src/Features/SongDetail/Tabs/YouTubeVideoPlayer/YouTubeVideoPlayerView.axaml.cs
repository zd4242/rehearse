using Avalonia.ReactiveUI;

namespace Rehearse.Features.SongDetail.Tabs.YouTubeVideoPlayer;

public partial class YouTubeVideoPlayerView : ReactiveUserControl<YouTubeVideoPlayerViewModel>
{
    public YouTubeVideoPlayerView()
    {
        InitializeComponent();

        webView.WebViewInitialized += () =>
        {
            if (DataContext is YouTubeVideoPlayerViewModel vm)
            {
                vm.WebView = webView;
            }
        };
    }
}