using Avalonia.ReactiveUI;
using Rehearse.Platform;

namespace Rehearse.Features.SongDetail.Tabs.LocalVideoPlayer;

public partial class LocalVideoPlayerView : ReactiveUserControl<LocalVideoPlayerViewModel>
{
    private readonly NativeHostCornerClipper _cornerClipper;

    public LocalVideoPlayerView()
    {
        InitializeComponent();

        _cornerClipper = new NativeHostCornerClipper(videoView, playerCard);

        videoView.SizeChanged += (_, _) => _cornerClipper.Clip();

        // VideoView starts hidden behind the thumbnail overlay, so WindowFromPoint can't locate
        // its companion HWND until playback first reveals it.
        videoView.GetObservable(IsVisibleProperty).Subscribe(visible =>
        {
            if (visible && _cornerClipper.CompanionHwnd == IntPtr.Zero)
                _cornerClipper.ScheduleClipWithRetry();
        });

        videoView.EffectiveViewportChanged += (_, _) =>
        {
            if (videoView.IsEffectivelyVisible && _cornerClipper.CompanionHwnd == IntPtr.Zero)
                _cornerClipper.ScheduleClipWithRetry();
        };

        this.Loaded += (_, _) => _cornerClipper.ScheduleClipWithRetry();

        this.Unloaded += (_, _) => _cornerClipper.Reset();
    }
}
