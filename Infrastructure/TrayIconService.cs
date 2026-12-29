using System;
using System.Runtime.InteropServices;

namespace DesktopWidgets.Infrastructure;

/// <summary>
/// Pure Win32 system tray icon (Shell_NotifyIconW + native popup menu) with zero
/// dependency on System.Windows.Forms or System.Drawing/GDI+.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private const int WM_APP = 0x8000;
    private const int WM_TRAYICON = WM_APP + 101;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_CONTEXTMENU = 0x007B;
    private const int WM_DESTROY = 0x0002;

    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;
    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;
    private const uint NIF_INFO = 0x00000010;
    private const uint NIIF_WARNING = 0x00000002;

    private const uint MF_STRING = 0x00000000;
    private const uint MF_CHECKED = 0x00000008;
    private const uint MF_SEPARATOR = 0x00000800;
    private const uint TPM_RETURNCMD = 0x0100;
    private const uint TPM_RIGHTBUTTON = 0x0002;
    private const uint TPM_NONOTIFY = 0x0080;

    private const int CMD_TOGGLE_LOCK = 1;
    private const int CMD_RESET_POSITIONS = 2;
    private const int CMD_SETTINGS = 3;
    private const int CMD_TOGGLE_STARTUP = 4;
    private const int CMD_EXIT = 5;

    private const uint IDI_APPLICATION = 32512;

    private readonly WndProcDelegate _wndProc;
    private readonly string _className;
    private IntPtr _hwnd;
    private IntPtr _hIcon;
    private bool _ownsIcon;
    private bool _isLocked;
    private bool _isStartupEnabled;
    private bool _disposed;
    private NOTIFYICONDATAW _nid;

    public event Action? ToggleLockRequested;
    public event Action? ResetPositionsRequested;
    public event Action? OpenSettingsRequested;
    public event Action? ToggleStartupRequested;
    public event Action? ExitRequested;

    public TrayIconService(bool isLocked, bool isStartupEnabled)
    {
        _isLocked = isLocked;
        _isStartupEnabled = isStartupEnabled;
        _wndProc = WindowProc;
        _className = "DesktopWidgets_Tray_" + Guid.NewGuid().ToString("N");

        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = GetModuleHandleW(null),
            lpszClassName = _className
        };
        RegisterClassExW(ref wc);

        // Message-only window (HWND_MESSAGE = -3) — invisible, zero graphics surface.
        _hwnd = CreateWindowExW(0, _className, "DesktopWidgetsTray", 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, wc.hInstance, IntPtr.Zero);

        _hIcon = CreateWidgetIcon();
        if (_hIcon == IntPtr.Zero)
        {
            _hIcon = LoadIconW(IntPtr.Zero, new IntPtr(IDI_APPLICATION));
            _ownsIcon = false;
        }
        else
        {
            _ownsIcon = true;
        }

        _nid = new NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAYICON,
            hIcon = _hIcon,
            szTip = "Desktop Widgets"
        };

        Shell_NotifyIconW(NIM_ADD, ref _nid);
    }

    public void UpdateState(bool isLocked, bool isStartupEnabled)
    {
        _isLocked = isLocked;
        _isStartupEnabled = isStartupEnabled;
    }

    public void ShowBalloonNotification(string title, string message)
    {
        if (_disposed || _hwnd == IntPtr.Zero) return;

        var infoData = _nid;
        infoData.uFlags = NIF_INFO;
        infoData.szInfoTitle = title.Length > 63 ? title[..63] : title;
        infoData.szInfo = message.Length > 255 ? message[..255] : message;
        infoData.dwInfoFlags = NIIF_WARNING;
        infoData.uTimeoutOrVersion = 6000;

        Shell_NotifyIconW(NIM_MODIFY, ref infoData);
    }

    private IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_TRAYICON)
        {
            int evt = (int)(lParam.ToInt64() & 0xFFFF);
            if (evt is WM_RBUTTONUP or WM_CONTEXTMENU)
            {
                ShowContextMenu();
                return IntPtr.Zero;
            }
            if (evt == WM_LBUTTONDBLCLK)
            {
                OpenSettingsRequested?.Invoke();
                return IntPtr.Zero;
            }
        }
        else if (msg == WM_DESTROY)
        {
            return IntPtr.Zero;
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void ShowContextMenu()
    {
        IntPtr menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;

        try
        {
            uint lockFlags = MF_STRING | (_isLocked ? MF_CHECKED : 0);
            AppendMenuW(menu, lockFlags, new UIntPtr(CMD_TOGGLE_LOCK),
                _isLocked ? Loc.TrayUnlock : Loc.TrayLock);

            AppendMenuW(menu, MF_STRING, new UIntPtr(CMD_RESET_POSITIONS), Loc.TrayReset);
            AppendMenuW(menu, MF_STRING, new UIntPtr(CMD_SETTINGS), Loc.TraySettings);

            uint startupFlags = MF_STRING | (_isStartupEnabled ? MF_CHECKED : 0);
            AppendMenuW(menu, startupFlags, new UIntPtr(CMD_TOGGLE_STARTUP), Loc.TrayStartup);

            AppendMenuW(menu, MF_SEPARATOR, UIntPtr.Zero, null);
            AppendMenuW(menu, MF_STRING, new UIntPtr(CMD_EXIT), Loc.TrayExit);

            GetCursorPos(out POINT pt);
            SetForegroundWindow(_hwnd);

            uint cmd = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_NONOTIFY, pt.X, pt.Y, _hwnd, IntPtr.Zero);
            PostMessageW(_hwnd, 0, IntPtr.Zero, IntPtr.Zero);

            switch ((int)cmd)
            {
                case CMD_TOGGLE_LOCK:
                    ToggleLockRequested?.Invoke();
                    break;
                case CMD_RESET_POSITIONS:
                    ResetPositionsRequested?.Invoke();
                    break;
                case CMD_SETTINGS:
                    OpenSettingsRequested?.Invoke();
                    break;
                case CMD_TOGGLE_STARTUP:
                    ToggleStartupRequested?.Invoke();
                    break;
                case CMD_EXIT:
                    ExitRequested?.Invoke();
                    break;
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    /// <summary>
    /// Creates a crisp 16x16 RGBA tray icon directly from memory pixels (zero GDI+/System.Drawing).
    /// </summary>
    private static IntPtr CreateWidgetIcon()
    {
        const int size = 16;
        uint[] pixels = new uint[size * size]; // BGRA premultiplied

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                // Rounded outer square
                bool cornerCut =
                    (x < 2 && y < 2 && (2 - x) + (2 - y) > 2) ||
                    (x > 13 && y < 2 && (x - 13) + (2 - y) > 2) ||
                    (x < 2 && y > 13 && (2 - x) + (y - 13) > 2) ||
                    (x > 13 && y > 13 && (x - 13) + (y - 13) > 2);

                if (cornerCut) continue;

                uint color = 0xFF203E76; // Deep blue base

                // Top bar (clock widget glyph)
                if (x >= 3 && x <= 12 && y >= 3 && y <= 6) color = 0xFFF2F6FF;
                // Bottom-left card (media glyph - soft accent blue)
                else if (x >= 3 && x <= 6 && y >= 8 && y <= 12) color = 0xFF70B2FF;
                // Bottom-right card (calendar glyph)
                else if (x >= 8 && x <= 12 && y >= 8 && y <= 12) color = 0xFFE6EEFF;

                pixels[y * size + x] = color;
            }
        }

        IntPtr hColor = CreateBitmap(size, size, 1, 32, pixels);
        byte[] maskBytes = new byte[size * 4]; // all zeros = opaque according to alpha
        IntPtr hMask = CreateBitmap(size, size, 1, 1, maskBytes);
        if (hColor == IntPtr.Zero || hMask == IntPtr.Zero)
        {
            if (hColor != IntPtr.Zero) DeleteObject(hColor);
            if (hMask != IntPtr.Zero) DeleteObject(hMask);
            return IntPtr.Zero;
        }

        var iconInfo = new ICONINFO
        {
            fIcon = true,
            xHotspot = 0,
            yHotspot = 0,
            hbmMask = hMask,
            hbmColor = hColor
        };

        IntPtr hIcon = CreateIconIndirect(ref iconInfo);
        DeleteObject(hColor);
        DeleteObject(hMask);
        return hIcon;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_hwnd != IntPtr.Zero)
        {
            Shell_NotifyIconW(NIM_DELETE, ref _nid);
            DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }

        if (_ownsIcon && _hIcon != IntPtr.Zero)
        {
            Win32Interop.DestroyIcon(_hIcon);
            _hIcon = IntPtr.Zero;
        }

        UnregisterClassW(_className, GetModuleHandleW(null));
    }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public uint xHotspot;
        public uint yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool UnregisterClassW(string lpClassName, IntPtr hInstance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenuEx(IntPtr hMenu, uint fuFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll")]
    private static extern IntPtr CreateIconIndirect(ref ICONINFO piconinfo);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateBitmap(int nWidth, int nHeight, uint cPlanes, uint cBitsPerPel, uint[] lpvBits);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateBitmap(int nWidth, int nHeight, uint cPlanes, uint cBitsPerPel, byte[] lpvBits);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);
}
