using Avalonia.Threading;

namespace Rehearse.Platform;

/// <summary>
/// Keeps a natively hosted control (WebView, VLC VideoView) clipped to the rounded corners of the
/// card around it. Avalonia can't clip native child windows, so the region is applied to the
/// NativeControlHost's companion HWND, which is located under the host and cached.
/// </summary>
internal sealed class NativeHostCornerClipper(Control host, Border card)
{
    private static readonly TimeSpan _retryDelay = TimeSpan.FromMilliseconds(150);

    public nint CompanionHwnd { get; private set; }

    /// <summary>
    /// Raised with the companion HWND after each successful clip, including delayed retries.
    /// </summary>
    public event Action<nint>? Clipped;

    /// <summary>
    /// Forces the companion HWND to be found again, e.g. after the host's container was re-attached
    /// and the native window may have moved.
    /// </summary>
    public void Reset() => CompanionHwnd = IntPtr.Zero;

    /// <summary>
    /// Clips now, then once more after a short delay if the companion HWND wasn't found yet. Win32
    /// ShowWindow runs in the native message pump independently of Avalonia's dispatcher, so the
    /// immediate attempt can race ahead of the window appearing.
    /// </summary>
    public void ScheduleClipWithRetry()
    {
        Dispatcher.UIThread.Post(() => Clip(), DispatcherPriority.Background);

        var timer = new DispatcherTimer { Interval = _retryDelay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (CompanionHwnd == IntPtr.Zero)
                Clip();
        };
        timer.Start();
    }

    /// <returns>Whether the companion HWND was found and clipped.</returns>
    public bool Clip()
    {
        var topLevel = TopLevel.GetTopLevel(host);
        var platformHandle = topLevel?.TryGetPlatformHandle();
        if (topLevel is null || platformHandle is null)
            return false;

        var bounds = host.Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return false;

        var scaling = topLevel.RenderScaling;
        var pixelWidth = (int)Math.Round(bounds.Width * scaling);
        var pixelHeight = (int)Math.Round(bounds.Height * scaling);

        // Probe a point well inside the host to locate the companion HWND.
        if (CompanionHwnd == IntPtr.Zero)
        {
            var probe = host.PointToScreen(new Point(8, 8));
            CompanionHwnd = NativeWindowClipper.FindCompanionWindow(platformHandle.Handle, probe);
        }

        if (CompanionHwnd == IntPtr.Zero)
            return false;

        NativeWindowClipper.ApplyRoundedRegion(CompanionHwnd, pixelWidth, pixelHeight, CornerRadiusInPixels(scaling));
        Clipped?.Invoke(CompanionHwnd);
        return true;
    }

    // The card sits outside the zoom counter-transform while the host sits inside it, so the card's
    // radius must be converted into the host's coordinate space before scaling to device pixels —
    // otherwise the native region's corners drift from the card's at any zoom level other than 100%.
    private int CornerRadiusInPixels(double scaling)
    {
        var cardToHost = card.TransformToVisual(host) ?? Matrix.Identity;
        return (int)Math.Round(card.CornerRadius.TopLeft * cardToHost.M11 * scaling);
    }
}
