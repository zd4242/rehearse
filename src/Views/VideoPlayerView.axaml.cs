using SongLibrary.ViewModels;

namespace SongLibrary.Views;

public partial class VideoPlayerView : UserControl
{
    public VideoPlayerView()
    {
        InitializeComponent();

        webView.WebViewInitialized += () =>
        {
            if (DataContext is VideoPlayerViewModel vm)
            {
                vm.WebView = webView;
            }
        };
    }
}