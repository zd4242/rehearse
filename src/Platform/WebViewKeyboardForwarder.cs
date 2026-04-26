using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Rehearse.Platform;

/// <summary>
/// Prevents any window in the native WebView hierarchy from capturing keyboard focus.
/// Subclasses the companion HWND and all its Chromium descendants, intercepting
/// WM_SETFOCUS on any of them and immediately redirecting focus back to the Avalonia
/// window so HotkeyService receives all key events through the normal routing pipeline.
/// </summary>
public sealed class WebViewKeyboardForwarder : IDisposable
{
    private delegate nint WndProcDelegate(nint hwnd, uint msg, nint wParam, nint lParam);
    private delegate bool EnumChildProc(nint hwnd, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll")]
    private static extern nint CallWindowProc(nint lpPrevWndFunc, nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern nint SetFocus(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(nint hWndParent, EnumChildProc lpEnumFunc, nint lParam);

    private const int  GWLP_WNDPROC = -4;
    private const uint WM_SETFOCUS  = 0x0007;
    private const uint WM_NCDESTROY = 0x0082;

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
    /// beneath it. Any window that receives WM_SETFOCUS will redirect focus to Avalonia.
    /// </summary>
    public void SetCompanionHwnd(nint companionHwnd)
    {
        if (_companionHwnd == companionHwnd) return;

        UninstallAll();
        _companionHwnd = companionHwnd;

        if (companionHwnd != IntPtr.Zero && _appHwnd != IntPtr.Zero)
        {
            SubclassOne(companionHwnd);
            EnumChildWindows(companionHwnd, _enumProc, 0);
        }
    }

    public void Uninstall() => UninstallAll();
    public void Dispose()   => UninstallAll();

    private void SubclassOne(nint hwnd)
    {
        if (_origProcs.ContainsKey(hwnd)) return;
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

        if (msg == WM_NCDESTROY)
        {
            if (_origProcs.TryRemove(hwnd, out var op))
                SetWindowLongPtr(hwnd, GWLP_WNDPROC, op);
            return op != 0 ? CallWindowProc(op, hwnd, msg, wParam, lParam) : 0;
        }

        return origProc != 0 ? CallWindowProc(origProc, hwnd, msg, wParam, lParam) : 0;
    }
}
