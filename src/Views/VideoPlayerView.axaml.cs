using Avalonia.Input;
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

    private void OnPlaybackRateWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is VideoPlayerViewModel viewModel)
        {
            if (e.Delta.Y > 0)
            {
                viewModel.YoutubePlayerController?.IncreasePlaybackRate(0.05);
            }
            else if (e.Delta.Y < 0)
            {
                viewModel.YoutubePlayerController?.DecreasePlaybackRate(0.05);
            }
        }
    }

    private void OnNumLoopIntroTicksWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is VideoPlayerViewModel viewModel)
        {
            if (e.Delta.Y > 0)
            {
                viewModel.IncreaseNumLoopIntroTicks();
            }
            else if (e.Delta.Y < 0)
            {
                viewModel.DecreaseNumLoopIntroTicks();
            }
        }
    }
}