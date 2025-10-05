using Avalonia.Input;

namespace Rehearse.Features.Tabs.YouTubeVideoPlayer;

public partial class YouTubeVideoPlayerView : UserControl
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

    private void OnPlaybackRateWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not YouTubeVideoPlayerViewModel viewModel) 
            return;
        
        switch (e.Delta.Y)
        {
            case > 0:
                viewModel.YoutubePlayerController?.IncreasePlaybackRate(0.05);
                break;
            
            case < 0:
                viewModel.YoutubePlayerController?.DecreasePlaybackRate(0.05);
                break;
        }
    }

    private void OnNumLoopIntroTicksWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not YouTubeVideoPlayerViewModel viewModel)
            return;
        
        switch (e.Delta.Y)
        {
            case > 0:
                viewModel.IncreaseNumLoopIntroTicks();
                break;
            
            case < 0:
                viewModel.DecreaseNumLoopIntroTicks();
                break;
        }
    }
}