using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Rehearse.Platform;

/// <summary>
/// Prevents any window in the native WebView hierarchy from capturing keyboard focus or
/// swallowing mouse back/forward (XButton) input. Subclasses the companion HWND and all its
/// Chromium descendants, redirecting WM_SETFOCUS back to Avalonia and forwarding XButton
/// messages to the Avalonia window so HotkeyService handles them through the normal pipeline.
/// </summary>
public sealed class WebViewKeyboardForwarder : IDisposable
{
    private delegate nint WndProcDelegate(nint hwnd, uint msg, nint wParam, nint lParam);
    private delegate bool EnumChildProc(nint hwnd, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll")]
    private static extern nint CallWindowProc(nint lpPrevWndFunc, nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern nint SetFocus(nint hWnd);

    [DllImport("user32.dll")]
    private static extern int MapWindowPoints(nint hWndFrom, nint hWndTo, ref POINT lpPoints, uint cPoints);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(nint hWndParent, EnumChildProc lpEnumFunc, nint lParam);

    private const int  GWLP_WNDPROC      = -4;
    private const uint WM_CREATE         = 0x0001;
    private const uint WM_SETFOCUS       = 0x0007;
    private const uint WM_NCDESTROY      = 0x0082;
    private const uint WM_XBUTTONDOWN    = 0x020B;
    private const uint WM_XBUTTONUP      = 0x020C;
    private const uint WM_XBUTTONDBLCLK  = 0x020D;
    private const uint WM_PARENTNOTIFY   = 0x0210;
    private const uint WM_APPCOMMAND     = 0x0319;
    private const int  APPCOMMAND_BROWSER_BACKWARD = 1;
    private const int  APPCOMMAND_BROWSER_FORWARD  = 2;

    private nint _appHwnd;
    private nint _companionHwnd;

    // hwnd → original WndProc for every window we've subclassed.
    private readonly ConcurrentDictionary<nint, nint> _origProcs = new();

    // GC anchors — delegates must stay alive as long as any subclass is active.
    private readonly WndProcDelegate _wndProc;
    private readonly EnumChildProc   _enumProc;

    public WebViewKeyboardForwarder()
    {
        _wndProc  = CompanionWndProc;
        _enumProc = (hwnd, _) => { SubclassOne(hwnd); return true; };
    }

    public void Install(nint appHwnd)
    {
        _appHwnd = appHwnd;
    }

    /// <summary>
    /// Installs WndProc subclasses on the companion HWND and every Chromium child window
    /// beneath it. Re-enumerates children if called again for the same companion HWND so
    /// lazily created Chromium render windows are also subclassed.
    /// </summary>
    public void SetCompanionHwnd(nint companionHwnd)
    {
        if (companionHwnd == IntPtr.Zero || _appHwnd == IntPtr.Zero)
        {
            UninstallAll();
            return;
        }

        if (_companionHwnd != companionHwnd)
        {
            UninstallAll();
            _companionHwnd = companionHwnd;
            SubclassOne(companionHwnd);
        }

        EnumChildWindows(companionHwnd, _enumProc, 0);
    }

    public void Uninstall() => UninstallAll();
    public void Dispose()   => UninstallAll();

    private void SubclassOne(nint hwnd)
    {
        if (hwnd == IntPtr.Zero || _origProcs.ContainsKey(hwnd))
            return;

        var procPtr = Marshal.GetFunctionPointerForDelegate(_wndProc);
        var orig    = SetWindowLongPtr(hwnd, GWLP_WNDPROC, procPtr);
        if (orig != 0)
            _origProcs[hwnd] = orig;
    }

    private void UninstallAll()
    {
        foreach (var (hwnd, orig) in _origProcs)
            SetWindowLongPtr(hwnd, GWLP_WNDPROC, orig);
        _origProcs.Clear();
        _companionHwnd = 0;
    }

    private nint CompanionWndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        _origProcs.TryGetValue(hwnd, out var origProc);

        if (msg == WM_SETFOCUS)
        {
            // Do NOT call the original proc here. If CEF receives WM_SETFOCUS it enters a
            // focused state and marks the active browser element (e.g. the play button).
            // Avalonia's NativeControlHost would then forward subsequent key events to CEF,
            // causing Space to fire both our PlayPause hotkey AND the browser's native
            // "activate focused element" behaviour — toggling twice and cancelling out.
            // Skipping the original proc keeps CEF unfocused so only Avalonia sees keys.
            SetFocus(_appHwnd);
            return 0;
        }

        if (msg is WM_XBUTTONDOWN or WM_XBUTTONUP or WM_XBUTTONDBLCLK)
        {
            if (_appHwnd != IntPtr.Zero)
            {
                var pt = UnpackPoint(lParam);
                MapWindowPoints(hwnd, _appHwnd, ref pt, 1);
                PostMessage(_appHwnd, msg, wParam, PackPoint(pt));
            }

            // Return TRUE without forwarding to CEF so Chromium doesn't consume or navigate history.
            return 1;
        }

        if (msg == WM_APPCOMMAND)
        {
            var appCommand = (int)((lParam >> 16) & 0x0FFF);
            if (appCommand is APPCOMMAND_BROWSER_BACKWARD or APPCOMMAND_BROWSER_FORWARD)
                return 1;
        }

        if (msg == WM_PARENTNOTIFY && (wParam & 0xFFFF) == WM_CREATE)
        {
            SubclassOne(lParam);
        }

        if (msg == WM_NCDESTROY)
        {
            if (_origProcs.TryRemove(hwnd, out var op))
                SetWindowLongPtr(hwnd, GWLP_WNDPROC, op);
            return op != 0 ? CallWindowProc(op, hwnd, msg, wParam, lParam) : 0;
        }

        return origProc != 0 ? CallWindowProc(origProc, hwnd, msg, wParam, lParam) : 0;
    }

    private static POINT UnpackPoint(nint lParam) => new()
    {
        X = unchecked((short)(lParam & 0xFFFF)),
        Y = unchecked((short)((lParam >> 16) & 0xFFFF))
    };

    private static nint PackPoint(POINT pt) =>
        (nint)(((pt.Y & 0xFFFF) << 16) | (pt.X & 0xFFFF));
}
