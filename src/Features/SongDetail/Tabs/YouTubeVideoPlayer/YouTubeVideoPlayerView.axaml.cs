using Avalonia.Threading;
using Avalonia.ReactiveUI;
using Rehearse.Platform;

namespace Rehearse.Features.SongDetail.Tabs.YouTubeVideoPlayer;

public partial class YouTubeVideoPlayerView : ReactiveUserControl<YouTubeVideoPlayerViewModel>
{
    private nint _companionHwnd;
    private WebViewKeyboardForwarder? _keyboardForwarder;

    public YouTubeVideoPlayerView()
    {
        InitializeComponent();

        webView.WebViewInitialized += () =>
        {
            if (DataContext is YouTubeVideoPlayerViewModel vm)
                vm.WebView = webView;

            // WebViewInitialized may fire off the UI thread
            Dispatcher.UIThread.Post(ClipWebViewCorners);
        };

        webView.SizeChanged += (_, _) => ClipWebViewCorners();

        // The companion HWND is hidden while IsVisible=false (CanShowPlayer binding).
        // WindowFromPoint skips hidden windows, so re-probe when the WebView becomes visible.
        webView.GetObservable(IsVisibleProperty).Subscribe(visible =>
        {
            if (visible)
                Dispatcher.UIThread.Post(ClipWebViewCorners, DispatcherPriority.Background);
        });

        // Loaded fires after the first render, by which point the companion HWND is
        // guaranteed to be positioned. Background priority gives one more frame of margin.
        this.Loaded += (_, _) =>
        {
            Dispatcher.UIThread.Post(ClipWebViewCorners, DispatcherPriority.Background);

            var hwnd = TopLevel.GetTopLevel(this)?.TryGetPlatformHandle()?.Handle;
            if (hwnd is { } h)
            {
                _keyboardForwarder ??= new WebViewKeyboardForwarder();
                _keyboardForwarder.Install(h);
            }
        };

        this.Unloaded += (_, _) => _keyboardForwarder?.Uninstall();
    }

    private void ClipWebViewCorners()
    {
        var topLevel = TopLevel.GetTopLevel(this);
        var platformHandle = topLevel?.TryGetPlatformHandle();
        if (platformHandle is null) return;

        var bounds = webView.Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0) return;

        var scaling = topLevel!.RenderScaling;
        var pixelWidth  = (int)Math.Round(bounds.Width  * scaling);
        var pixelHeight = (int)Math.Round(bounds.Height * scaling);

        // Probe a point well inside the webView to locate the companion HWND.
        // Only runs once; hidden HWNDs are invisible to WindowFromPoint, so this
        // is triggered again via the IsVisible subscription when CanShowPlayer becomes true.
        if (_companionHwnd == IntPtr.Zero)
        {
            var probe = webView.PointToScreen(new Point(8, 8));
            _companionHwnd = NativeWindowClipper.FindCompanionWindow(platformHandle.Handle, probe);
        }

        if (_companionHwnd != IntPtr.Zero)
        {
            NativeWindowClipper.ApplyRoundedRegion(_companionHwnd, pixelWidth, pixelHeight,
                                                   (int)Math.Round(10 * scaling));
            _keyboardForwarder?.SetCompanionHwnd(_companionHwnd);
        }
    }
}
