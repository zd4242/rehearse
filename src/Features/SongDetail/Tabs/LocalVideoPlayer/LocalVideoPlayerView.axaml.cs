using Avalonia.ReactiveUI;

namespace Rehearse.Features.SongDetail.Tabs.LocalVideoPlayer;

public partial class LocalVideoPlayerView : ReactiveUserControl<LocalVideoPlayerViewModel>
{
    public LocalVideoPlayerView()
    {
        InitializeComponent();

        videoView.VideoClicked += () =>
        {
            if (DataContext is LocalVideoPlayerViewModel vm)
                vm.TogglePlayPause();
        };
    }
}
