using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DesktopWidgets.Infrastructure;

/// <summary>
/// Pins a top-level WPF window to the Windows desktop layer WITHOUT SetParent so that
/// Windows 11 Acrylic blur (SetWindowCompositionAttribute), DPI scaling, and dragging work cleanly.
/// Ownership via GWLP_HWNDPARENT to Progman/SHELLDLL_DefView host keeps the window visible on Win+D,
/// while WM_WINDOWPOSCHANGING forces HWND_BOTTOM so it always stays behind normal app windows.
/// </summary>
public sealed class DesktopLayerHelper : IDisposable
{
    private static readonly uint TaskbarCreatedMessage = Win32Interop.RegisterWindowMessage("TaskbarCreated");

    private readonly Window _window;
    private HwndSource? _source;
    private IntPtr _hwnd;
    private bool _disposed;

    public bool PreventFocus { get; }

    public DesktopLayerHelper(Window window, bool preventFocus = true)
    {
        _window = window;
        PreventFocus = preventFocus;
    }

    public void Attach()
    {
        _hwnd = new WindowInteropHelper(_window).EnsureHandle();
        _source = HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(WndProc);

        ApplyExtendedStyles();
        ExcludeFromPeek();
        AttachToDesktopOwner();
        SendToBottom();
    }

    public void ReattachToDesktop()
    {
        if (_hwnd == IntPtr.Zero) return;
        AttachToDesktopOwner();
        SendToBottom();
    }

    public void SendToBottom()
    {
        if (_hwnd == IntPtr.Zero) return;
        Win32Interop.SetWindowPos(
            _hwnd,
            Win32Interop.HWND_BOTTOM,
            0, 0, 0, 0,
            Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE);
    }

    private void ApplyExtendedStyles()
    {
        long exStyle = Win32Interop.GetWindowLongPtr(_hwnd, Win32Interop.GWL_EXSTYLE).ToInt64();
        exStyle |= Win32Interop.WS_EX_TOOLWINDOW;
        exStyle &= ~Win32Interop.WS_EX_APPWINDOW;
        if (PreventFocus)
        {
            exStyle |= Win32Interop.WS_EX_NOACTIVATE;
        }

        Win32Interop.SetWindowLongPtr(_hwnd, Win32Interop.GWL_EXSTYLE, new IntPtr(exStyle));
    }

    private void ExcludeFromPeek()
    {
        int value = 1;
        Win32Interop.DwmSetWindowAttribute(_hwnd, Win32Interop.DWMWA_EXCLUDED_FROM_PEEK, ref value, sizeof(int));
    }

    private void AttachToDesktopOwner()
    {
        IntPtr owner = FindDesktopOwnerWindow();
        if (owner != IntPtr.Zero)
        {
            // Set owner (NOT parent): avoids breaking Acrylic & mouse drag on Win11
            // while preventing Win+D from hiding the widget.
            Win32Interop.SetWindowLongPtr(_hwnd, Win32Interop.GWLP_HWNDPARENT, owner);
        }
    }

    private static IntPtr FindDesktopOwnerWindow()
    {
        // Prefer the window directly hosting SHELLDLL_DefView (handles both Win10/11 WorkerW and Win11 24H2+ Progman).
        IntPtr shellHost = IntPtr.Zero;

        IntPtr progman = Win32Interop.FindWindow("Progman", null);
        if (progman != IntPtr.Zero && Win32Interop.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
        {
            return progman;
        }

        Win32Interop.EnumWindows((hWnd, _) =>
        {
            if (Win32Interop.FindWindowEx(hWnd, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            {
                shellHost = hWnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);

        if (shellHost != IntPtr.Zero)
        {
            return shellHost;
        }

        IntPtr shellWnd = Win32Interop.GetShellWindow();
        return shellWnd != IntPtr.Zero ? shellWnd : progman;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32Interop.WM_WINDOWPOSCHANGING && lParam != IntPtr.Zero)
        {
            var pos = Marshal.PtrToStructure<Win32Interop.WINDOWPOS>(lParam);
            if ((pos.flags & Win32Interop.SWP_NOZORDER) == 0 && pos.hwndInsertAfter != Win32Interop.HWND_BOTTOM)
            {
                pos.hwndInsertAfter = Win32Interop.HWND_BOTTOM;
                Marshal.StructureToPtr(pos, lParam, false);
            }
        }
        else if (PreventFocus && msg == Win32Interop.WM_MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(Win32Interop.MA_NOACTIVATE);
        }
        else if (msg == Win32Interop.WM_SYSCOMMAND && ((wParam.ToInt64() & 0xFFF0) == Win32Interop.SC_MINIMIZE))
        {
            // Never allow minimizing desktop widgets (e.g., via Win+D / Show Desktop).
            handled = true;
            return IntPtr.Zero;
        }
        else if (msg == TaskbarCreatedMessage && TaskbarCreatedMessage != 0)
        {
            ReattachToDesktop();
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _source?.RemoveHook(WndProc);
        _source = null;
    }
}
