using Avalonia.Threading;
using Avalonia.ReactiveUI;
using Rehearse.Platform;

namespace Rehearse.Features.SongDetail.Tabs.YouTubeVideoPlayer;

public partial class YouTubeVideoPlayerView : ReactiveUserControl<YouTubeVideoPlayerViewModel>
{
    private readonly NativeHostCornerClipper _cornerClipper;
    private WebViewKeyboardForwarder? _keyboardForwarder;

    public YouTubeVideoPlayerView()
    {
        InitializeComponent();

        _cornerClipper = new NativeHostCornerClipper(webView, playerCard);
        _cornerClipper.Clipped += hwnd => _keyboardForwarder?.SetCompanionHwnd(hwnd);

        webView.WebViewInitialized += () =>
        {
            if (DataContext is YouTubeVideoPlayerViewModel vm)
                vm.WebView = webView;

            Dispatcher.UIThread.Post(_cornerClipper.ScheduleClipWithRetry);
        };

        webView.SizeChanged += (_, _) => _cornerClipper.Clip();

        // HWND discovery: the WebView is hidden (IsVisible=false) during the Loading state,
        // so WindowFromPoint can't find it at Loaded/WebViewInitialized time. Retry when the
        // player first becomes visible (CanShowPlayer=true → IsVisible=true). Modal open/close
        // no longer affects IsVisible, so this only fires for content state transitions.
        webView.GetObservable(IsVisibleProperty).Subscribe(visible =>
        {
            if (visible && _cornerClipper.CompanionHwnd == IntPtr.Zero)
                _cornerClipper.ScheduleClipWithRetry();
        });

        // If the player finished loading while an ancestor (e.g. SongDetailView behind Settings)
        // was hidden, WindowFromPoint couldn't find the companion HWND until it becomes visible.
        webView.EffectiveViewportChanged += (_, _) =>
        {
            if (webView.IsEffectivelyVisible)
            {
                if (_cornerClipper.CompanionHwnd == IntPtr.Zero)
                    _cornerClipper.ScheduleClipWithRetry();

                if (DataContext is YouTubeVideoPlayerViewModel vm)
                    vm.NotifyWebViewVisible();
            }
        };

        this.Loaded += (_, _) =>
        {
            _cornerClipper.ScheduleClipWithRetry();

            var hwnd = TopLevel.GetTopLevel(this)?.TryGetPlatformHandle()?.Handle;
            if (hwnd is { } h)
            {
                _keyboardForwarder ??= new WebViewKeyboardForwarder();
                _keyboardForwarder.Install(h);
                if (_cornerClipper.CompanionHwnd != IntPtr.Zero)
                    _keyboardForwarder.SetCompanionHwnd(_cornerClipper.CompanionHwnd);
            }
        };

        this.Unloaded += (_, _) =>
        {
            _keyboardForwarder?.Uninstall();
            // Force HWND re-discovery on next load — the companion window position can be
            // stale after the ItemsControl rearranges visual containers during a tab reorder.
            _cornerClipper.Reset();
        };
    }

    // Called by the parent tab drag logic to hide the native WebView HWND before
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

        _cornerClipper.ScheduleClipWithRetry();
    }
}
