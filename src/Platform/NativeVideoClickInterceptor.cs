using System.Runtime.InteropServices;

namespace Rehearse.Platform;

/// <summary>
/// Subclasses a native video host's companion HWND on the UI thread so left-clicking the video
/// surface (including LibVLC's child render window via WM_PARENTNOTIFY) triggers play/pause
/// without stealing keyboard focus from Avalonia hotkeys.
/// </summary>
internal sealed class NativeVideoClickInterceptor(Action onClicked) : IDisposable
{
    private delegate nint WndProcDelegate(nint hwnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll")]
    private static extern nint CallWindowProc(nint lpPrevWndFunc, nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern nint SetFocus(nint hWnd);

    [DllImport("user32.dll")]
    private static extern nint LoadCursor(nint hInstance, nint lpCursorName);

    [DllImport("user32.dll")]
    private static extern nint SetCursor(nint hCursor);

    private const int GWLP_WNDPROC = -4;
    private const uint WM_SETFOCUS = 0x0007;
    private const uint WM_SETCURSOR = 0x0020;
    private const uint WM_NCDESTROY = 0x0082;
    private const uint WM_LBUTTONDOWN = 0x0201;
    private const uint WM_LBUTTONDBLCLK = 0x0203;
    private const uint WM_PARENTNOTIFY = 0x0210;
    private const int HTCLIENT = 1;
    private const int IDC_HAND = 32649;

    private static readonly nint _handCursor = LoadCursor(IntPtr.Zero, IDC_HAND);

    private readonly Action _onClicked = onClicked;
    private WndProcDelegate? _wndProc;
    private nint _appHwnd;
    private nint _companionHwnd;
    private nint _origProc;

    public void Install(nint appHwnd)
    {
        _appHwnd = appHwnd;
    }

    public void SetCompanionHwnd(nint companionHwnd)
    {
        if (companionHwnd == IntPtr.Zero)
        {
            Uninstall();
            return;
        }

        if (_companionHwnd == companionHwnd && _origProc != IntPtr.Zero)
            return;

        Uninstall();

        _wndProc ??= CompanionWndProc;
        var procPtr = Marshal.GetFunctionPointerForDelegate(_wndProc);
        var orig = SetWindowLongPtr(companionHwnd, GWLP_WNDPROC, procPtr);
        if (orig != IntPtr.Zero)
        {
            _companionHwnd = companionHwnd;
            _origProc = orig;
        }
    }

    public void Uninstall()
    {
        if (_companionHwnd != IntPtr.Zero && _origProc != IntPtr.Zero)
            SetWindowLongPtr(_companionHwnd, GWLP_WNDPROC, _origProc);

        _companionHwnd = IntPtr.Zero;
        _origProc = IntPtr.Zero;
    }

    public void Dispose() => Uninstall();

    private nint CompanionWndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        var origProc = _origProc;

        if (msg == WM_SETFOCUS && _appHwnd != IntPtr.Zero)
        {
            SetFocus(_appHwnd);
            return IntPtr.Zero;
        }

        if (msg == WM_SETCURSOR && (lParam & 0xFFFF) == HTCLIENT)
        {
            SetCursor(_handCursor);
            return 1;
        }

        if (msg is WM_LBUTTONDOWN or WM_LBUTTONDBLCLK)
        {
            _onClicked();
        }
        else if (msg == WM_PARENTNOTIFY && (wParam & 0xFFFF) == WM_LBUTTONDOWN)
        {
            _onClicked();
        }

        if (msg == WM_NCDESTROY)
        {
            Uninstall();
            return origProc != IntPtr.Zero ? CallWindowProc(origProc, hwnd, msg, wParam, lParam) : IntPtr.Zero;
        }

        return origProc != IntPtr.Zero ? CallWindowProc(origProc, hwnd, msg, wParam, lParam) : IntPtr.Zero;
    }
}
