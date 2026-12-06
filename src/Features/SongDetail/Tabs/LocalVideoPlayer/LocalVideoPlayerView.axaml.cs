using Avalonia.ReactiveUI;
using Avalonia.Threading;
using Rehearse.Platform;

namespace Rehearse.Features.SongDetail.Tabs.LocalVideoPlayer;

public partial class LocalVideoPlayerView : ReactiveUserControl<LocalVideoPlayerViewModel>
{
    private readonly NativeHostCornerClipper _cornerClipper;
    private NativeVideoClickInterceptor? _clickInterceptor;

    public LocalVideoPlayerView()
    {
        InitializeComponent();

        _cornerClipper = new NativeHostCornerClipper(videoView, playerCard);
        _cornerClipper.Clipped += hwnd => _clickInterceptor?.SetCompanionHwnd(hwnd);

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

        this.Loaded += (_, _) =>
        {
            _cornerClipper.ScheduleClipWithRetry();

            var hwnd = TopLevel.GetTopLevel(this)?.TryGetPlatformHandle()?.Handle;
            if (hwnd is { } h)
            {
                _clickInterceptor ??= new NativeVideoClickInterceptor(OnVideoSurfaceClicked);
                _clickInterceptor.Install(h);
                if (_cornerClipper.CompanionHwnd != IntPtr.Zero)
                    _clickInterceptor.SetCompanionHwnd(_cornerClipper.CompanionHwnd);
            }
        };

        this.Unloaded += (_, _) =>
        {
            _clickInterceptor?.Uninstall();
            _cornerClipper.Reset();
        };
    }

    private void OnVideoSurfaceClicked()
    {
        // Post outside WndProc so LibVLC isn't re-entered synchronously from its window message pump.
        Dispatcher.UIThread.Post(() =>
        {
            if (DataContext is LocalVideoPlayerViewModel vm)
                vm.TogglePlayPause();
        });
    }
}
