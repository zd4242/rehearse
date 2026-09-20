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

            Dispatcher.UIThread.Post(ScheduleClipWithRetry);
        };

        webView.SizeChanged += (_, _) => ClipWebViewCorners();

        // HWND discovery: the WebView is hidden (IsVisible=false) during the Loading state,
        // so WindowFromPoint can't find it at Loaded/WebViewInitialized time. Retry when the
        // player first becomes visible (CanShowPlayer=true → IsVisible=true). Modal open/close
        // no longer affects IsVisible, so this only fires for content state transitions.
        webView.GetObservable(IsVisibleProperty).Subscribe(visible =>
        {
            if (visible && _companionHwnd == IntPtr.Zero)
                ScheduleClipWithRetry();
        });

        this.Loaded += (_, _) =>
        {
            ScheduleClipWithRetry();

            var hwnd = TopLevel.GetTopLevel(this)?.TryGetPlatformHandle()?.Handle;
            if (hwnd is { } h)
            {
                _keyboardForwarder ??= new WebViewKeyboardForwarder();
                _keyboardForwarder.Install(h);
            }
        };

        this.Unloaded += (_, _) =>
        {
            _keyboardForwarder?.Uninstall();
            // Force HWND re-discovery on next load — the companion window position can be
            // stale after the ItemsControl rearranges visual containers during a tab reorder.
            _companionHwnd = IntPtr.Zero;
        };
    }

    // Try immediately, then once more after 150ms if the companion HWND wasn't found yet.
    // Win32 ShowWindow runs in the native message pump independently of Avalonia's dispatcher,
    // so the immediate post can race ahead of it; the delayed retry is the backstop.
    private void ScheduleClipWithRetry()
    {
        Dispatcher.UIThread.Post(ClipWebViewCorners, DispatcherPriority.Background);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        timer.Tick += (s, _) =>
        {
            ((DispatcherTimer)s!).Stop();
            if (_companionHwnd == IntPtr.Zero)
                ClipWebViewCorners();
        };
        timer.Start();
    }

    // Called by the parent tab drag logic to hide the native WebView2 HWND before
    // entering the Win32 DnD modal loop, which otherwise corrupts the WebView rendering.
    internal void SetWebViewSuppressed(bool suppressed)
    {
        if (suppressed)
        {
            webView.IsVisible = false;
            return;
        }

        // Guard: if the parent tab is no longer selected (IsVisible=false), don't show the
        // native HWND — it would appear as a white rectangle over whatever tab is now active.
        if (!IsVisible)
            return;

        if (DataContext is YouTubeVideoPlayerViewModel vm && vm.CanShowPlayer)
            webView.IsVisible = true;

        ScheduleClipWithRetry();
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
        var radiusPx    = CornerRadiusInPixels(scaling);

        // Probe a point well inside the webView to locate the companion HWND.
        // Only runs once; once found it is cached and reused for all subsequent region calls.
        if (_companionHwnd == IntPtr.Zero)
        {
            var probe = webView.PointToScreen(new Point(8, 8));
            _companionHwnd = NativeWindowClipper.FindCompanionWindow(platformHandle.Handle, probe);
        }

        if (_companionHwnd != IntPtr.Zero)
        {
            NativeWindowClipper.ApplyRoundedRegion(_companionHwnd, pixelWidth, pixelHeight, radiusPx);
            _keyboardForwarder?.SetCompanionHwnd(_companionHwnd);
        }
    }

    // The card sits outside the counter-transform while the WebView sits inside it, so the
    // card's radius must be converted into the WebView's coordinate space before scaling to
    // device pixels — otherwise the native region's corners drift from the card's at any zoom
    // level other than 100%.
    private int CornerRadiusInPixels(double scaling)
    {
        var cardToWebView = playerCard.TransformToVisual(webView) ?? Matrix.Identity;
        return (int)Math.Round(playerCard.CornerRadius.TopLeft * cardToWebView.M11 * scaling);
    }
}
