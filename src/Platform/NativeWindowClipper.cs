using System.Runtime.InteropServices;
using Avalonia;

namespace Rehearse.Platform;

/// <summary>
/// Applies Win32 SetWindowRgn to native child HWNDs (e.g. WebView) so they clip to
/// rounded corners. Avalonia's ClipToBounds cannot affect native child windows.
/// </summary>
internal static class NativeWindowClipper
{
    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    private static extern nint GetParent(nint hWnd);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(nint hWnd, nint hRgn, bool bRedraw);

    [DllImport("gdi32.dll")]
    private static extern nint CreateRoundRectRgn(int x1, int y1, int x2, int y2, int cx, int cy);

    [DllImport("gdi32.dll")]
    private static extern nint CreateRectRgn(int x1, int y1, int x2, int y2);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    /// <summary>
    /// Finds the direct child of <paramref name="mainHwnd"/> (the NativeControlHost companion
    /// window) that sits under the given screen point. Walks GetParent up from the deepest
    /// window at that point to find the exact direct child of mainHwnd.
    /// </summary>
    public static nint FindCompanionWindow(nint mainHwnd, PixelPoint screenPoint)
    {
        var pt   = new POINT { X = screenPoint.X, Y = screenPoint.Y };
        var hwnd = WindowFromPoint(pt);

        if (hwnd == IntPtr.Zero || hwnd == mainHwnd) return IntPtr.Zero;

        var candidate = hwnd;
        for (var depth = 0; depth < 16; depth++)
        {
            var parent = GetParent(candidate);
            if (parent == mainHwnd) return candidate;
            if (parent == IntPtr.Zero || parent == candidate) return IntPtr.Zero;
            candidate = parent;
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// Clips <paramref name="hwnd"/> to a rounded rectangle.
    /// SetWindowRgn takes ownership of the region handle.
    /// </summary>
    public static void ApplyRoundedRegion(nint hwnd, int pixelWidth, int pixelHeight, int cornerRadiusPx)
    {
        var rgn = CreateRoundRectRgn(0, 0, pixelWidth, pixelHeight,
                                     cornerRadiusPx * 2, cornerRadiusPx * 2);
        SetWindowRgn(hwnd, rgn, true);
    }

    /// <summary>
    /// Makes <paramref name="hwnd"/> visually invisible by assigning it a zero-area clipping
    /// region. The HWND stays alive and findable via WindowFromPoint.
    /// Call <see cref="ApplyRoundedRegion"/> to restore visibility.
    /// </summary>
    public static void ApplyEmptyRegion(nint hwnd)
    {
        var rgn = CreateRectRgn(0, 0, 0, 0);
        SetWindowRgn(hwnd, rgn, true);
    }
}
