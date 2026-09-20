using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.ReactiveUI;
using Rehearse.Platform;

namespace Rehearse.Features.SongDetail.Tabs.LocalVideoPlayer;

public partial class LocalVideoPlayerView : ReactiveUserControl<LocalVideoPlayerViewModel>
{
    private nint _companionHwnd;

    public LocalVideoPlayerView()
    {
        InitializeComponent();

        videoView.SizeChanged += (_, _) => ClipVideoViewCorners();

        this.Loaded += (_, _) =>
            Dispatcher.UIThread.Post(ClipVideoViewCorners, DispatcherPriority.Background);

        this.Unloaded += (_, _) => _companionHwnd = IntPtr.Zero;
    }

    internal void SetVideoSuppressed(bool suppressed)
    {
        if (suppressed)
        {
            videoView.IsVisible = false;
            return;
        }

        if (!IsVisible)
            return;

        videoView.IsVisible = true;
        Dispatcher.UIThread.Post(ClipVideoViewCorners, DispatcherPriority.Background);
    }

    private void ClipVideoViewCorners()
    {
        var topLevel = TopLevel.GetTopLevel(this);
        var platformHandle = topLevel?.TryGetPlatformHandle();
        if (platformHandle is null) return;

        var bounds = videoView.Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0) return;

        var scaling = topLevel!.RenderScaling;
        var pixelWidth  = (int)Math.Round(bounds.Width  * scaling);
        var pixelHeight = (int)Math.Round(bounds.Height * scaling);
        var radiusPx    = CornerRadiusInPixels(scaling);

        if (_companionHwnd == IntPtr.Zero)
        {
            var probe = videoView.PointToScreen(new Point(8, 8));
            _companionHwnd = NativeWindowClipper.FindCompanionWindow(platformHandle.Handle, probe);
        }

        if (_companionHwnd != IntPtr.Zero)
            NativeWindowClipper.ApplyRoundedRegion(_companionHwnd, pixelWidth, pixelHeight, radiusPx);
    }

    // The card sits outside the counter-transform while the VideoView sits inside it, so the
    // card's radius must be converted into the VideoView's coordinate space before scaling to
    // device pixels — otherwise the native region's corners drift from the card's at any zoom
    // level other than 100%.
    private int CornerRadiusInPixels(double scaling)
    {
        var cardToVideo = playerCard.TransformToVisual(videoView) ?? Matrix.Identity;
        return (int)Math.Round(playerCard.CornerRadius.TopLeft * cardToVideo.M11 * scaling);
    }
}
