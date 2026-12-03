using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SeaPowerPopOut;

/// <summary>
/// The Win32 side of a floating window: a borderless layered window owned by the game's window, shown with per-pixel
/// alpha. Fully transparent pixels let the mouse through to whatever lies below, so only the game window and its open
/// menus take clicks. Created on Unity's main thread, whose message loop also runs this window's messages.
/// </summary>
internal static class Win32Window
{
    public delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize, style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string lpszMenuName, lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int cx, cy; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth, biHeight;
        public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage;
        public int biXPelsPerMeter, biYPelsPerMeter;
        public uint biClrUsed, biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TRACKMOUSEEVENT { public uint cbSize, dwFlags; public IntPtr hwndTrack; public uint dwHoverTime; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO { public uint cbSize; public Native.RECT rcMonitor, rcWork; public uint dwFlags; }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref Native.RECT rect, IntPtr data);

    public const uint WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202, WM_LBUTTONDBLCLK = 0x0203,
        WM_RBUTTONDOWN = 0x0204, WM_RBUTTONUP = 0x0205, WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208,
        WM_MOUSEWHEEL = 0x020A, WM_MOUSELEAVE = 0x02A3, WM_SETCURSOR = 0x0020, WM_MOUSEACTIVATE = 0x0021,
        WM_CAPTURECHANGED = 0x0215, WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_CHAR = 0x0102,
        WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105, WM_NCHITTEST = 0x0084;
    public const int HTTRANSPARENT = -1;
    public const int MA_NOACTIVATE = 3;
    public const int IDC_ARROW = 32512, IDC_SIZENWSE = 32642, IDC_SIZENESW = 32643, IDC_SIZEWE = 32644, IDC_SIZENS = 32645;

    private const uint CS_DBLCLKS = 0x0008;
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_EX_LAYERED = 0x00080000, WS_EX_TOOLWINDOW = 0x00000080, WS_EX_NOACTIVATE = 0x08000000,
        WS_EX_TRANSPARENT = 0x00000020;
    private const int GWL_EXSTYLE = -20;
    private const int MDT_EFFECTIVE_DPI = 0;
    private const int SW_HIDE = 0, SW_SHOWNOACTIVATE = 4;
    private const uint ULW_ALPHA = 2;
    private const byte AC_SRC_OVER = 0, AC_SRC_ALPHA = 1;
    private const uint TME_LEAVE = 2;
    private const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
    private static readonly IntPtr HWND_TOP = IntPtr.Zero, HWND_TOPMOST = new IntPtr(-1);
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int VK_SHIFT = 0x10;
    private const string ClassName = "RatsPopOutWindow";

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string className, string title, uint style, int x, int y,
        int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);
    [DllImport("user32.dll")] private static extern IntPtr SetCursor(IntPtr cursor);
    [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT e);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Native.POINT p);
    [DllImport("user32.dll")] private static extern short GetKeyState(int key);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("user32.dll")]
    private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dstDc, ref Native.POINT dst, ref SIZE size,
        IntPtr srcDc, ref Native.POINT src, uint key, ref BLENDFUNCTION blend, uint flags);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Native.POINT p, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER header, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Native.RECT rect);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    // Every window of the class sends its messages here; the delegate must live as long as the game.
    private static WndProc router;
    private static readonly Dictionary<IntPtr, WndProc> Handlers = new Dictionary<IntPtr, WndProc>();
    private static bool registered;

    /// <summary>A hidden floating window owned by the game's window; its messages go to <paramref name="handler"/>.</summary>
    public static IntPtr Create(string title, WndProc handler)
    {
        Register();
        IntPtr hwnd = CreateWindowEx(WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, ClassName, title, WS_POPUP,
            0, 0, 1, 1, Native.MainWindow, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        if (hwnd != IntPtr.Zero)
            Handlers[hwnd] = handler;
        return hwnd;
    }

    public static void Destroy(IntPtr hwnd)
    {
        Handlers.Remove(hwnd);
        DestroyWindow(hwnd);
    }

    public static bool Owns(IntPtr hwnd) => Handlers.ContainsKey(hwnd);

    private static void Register()
    {
        if (registered)
            return;
        router = Route;
        var wc = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf(typeof(WNDCLASSEX)),
            style = CS_DBLCLKS,
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(router),
            hInstance = GetModuleHandle(null),
            hCursor = LoadCursor(IntPtr.Zero, new IntPtr(IDC_ARROW)),
            lpszClassName = ClassName,
        };
        // A class left from an earlier load of the mod in this game is fine: its procedure is ours.
        RegisterClassEx(ref wc);
        registered = true;
    }

    private static IntPtr Route(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        // An exception must never leave a window procedure: it would take the game down.
        try
        {
            if (Handlers.TryGetValue(hwnd, out WndProc handler))
                return handler(hwnd, msg, wParam, lParam);
        }
        catch (Exception ex)
        {
            Rig.Log.Error($"floating window: {ex.Message}");
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    public static void Hide(IntPtr hwnd) => ShowWindow(hwnd, SW_HIDE);

    /// <summary>Puts the window in front of the others of its kind (the always-on-top ones when it is one of them).</summary>
    public static void BringToFront(IntPtr hwnd, bool topmost) =>
        SetWindowPos(hwnd, topmost ? HWND_TOPMOST : HWND_TOP, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);

    public static void MoveTo(IntPtr hwnd, int x, int y) =>
        SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);

    /// <summary>
    /// Shows <paramref name="pixels"/> (BGRA, premultiplied alpha, bottom row first) as the window's picture at
    /// <paramref name="x"/>, <paramref name="y"/> on the desktop.
    /// </summary>
    public static bool Present(IntPtr hwnd, byte[] pixels, int width, int height, int x, int y, byte alpha)
    {
        var header = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER)),
            biWidth = width,
            biHeight = height,                    // positive: bottom-up rows, as Unity reads a texture back
            biPlanes = 1,
            biBitCount = 32,
        };
        IntPtr screen = GetDC(IntPtr.Zero);
        IntPtr memory = CreateCompatibleDC(screen);
        IntPtr bitmap = CreateDIBSection(screen, ref header, 0, out IntPtr bits, IntPtr.Zero, 0);
        bool ok = false;
        if (bitmap != IntPtr.Zero)
        {
            Marshal.Copy(pixels, 0, bits, width * height * 4);
            IntPtr old = SelectObject(memory, bitmap);
            var dst = new Native.POINT { X = x, Y = y };
            var src = new Native.POINT();
            var size = new SIZE { cx = width, cy = height };
            var blend = new BLENDFUNCTION { BlendOp = AC_SRC_OVER, SourceConstantAlpha = alpha, AlphaFormat = AC_SRC_ALPHA };
            ok = UpdateLayeredWindow(hwnd, screen, ref dst, ref size, memory, ref src, 0, ref blend, ULW_ALPHA);
            SelectObject(memory, old);
            DeleteObject(bitmap);
        }
        DeleteDC(memory);
        ReleaseDC(IntPtr.Zero, screen);
        if (ok)
            ShowWindow(hwnd, SW_SHOWNOACTIVATE);
        return ok;
    }

    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr hwnd, ref Native.POINT p);

    /// <summary>Queues a message for the game's own window, as if it came from Windows (the World View's mouse).</summary>
    public static void PostToGame(uint msg, IntPtr wParam, IntPtr lParam) => PostMessage(Native.MainWindow, msg, wParam, lParam);

    /// <summary>A mouse message for the game's window at the pointer, in that window's client pixels.</summary>
    public static void PostToGameAtCursor(uint msg, IntPtr wParam)
    {
        Native.POINT p = Cursor();
        ScreenToClient(Native.MainWindow, ref p);
        PostToGame(msg, wParam, new IntPtr((p.X & 0xFFFF) | ((p.Y & 0xFFFF) << 16)));
    }

    /// <summary>A mouse button (0 left, 1 right, 2 middle, as Unity counts) is held right now.</summary>
    public static bool ButtonHeld(int button)
    {
        const int VK_LBUTTON = 0x01, VK_RBUTTON = 0x02, VK_MBUTTON = 0x04;
        int key = button == 0 ? VK_LBUTTON : button == 1 ? VK_RBUTTON : VK_MBUTTON;
        return (GetAsyncKeyState(key) & 0x8000) != 0;
    }

    public static void Capture(IntPtr hwnd) => SetCapture(hwnd);

    public static void Release() => ReleaseCapture();

    /// <summary>Asks for one WM_MOUSELEAVE when the pointer leaves the window.</summary>
    public static void WatchLeave(IntPtr hwnd)
    {
        var e = new TRACKMOUSEEVENT { cbSize = (uint)Marshal.SizeOf(typeof(TRACKMOUSEEVENT)), dwFlags = TME_LEAVE, hwndTrack = hwnd };
        TrackMouseEvent(ref e);
    }

    public static void ShowCursor(int id) => SetCursor(LoadCursor(IntPtr.Zero, new IntPtr(id)));

    public static Native.POINT Cursor()
    {
        GetCursorPos(out Native.POINT p);
        return p;
    }

    public static bool ShiftHeld() => (GetKeyState(VK_SHIFT) & 0x8000) != 0;

    /// <summary>The work area (desktop without the taskbar) of the monitor nearest to a point.</summary>
    public static Native.RECT WorkAreaAt(Native.POINT p)
    {
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf(typeof(MONITORINFO)) };
        GetMonitorInfo(MonitorFromPoint(p, MONITOR_DEFAULTTONEAREST), ref info);
        return info.rcWork;
    }

    /// <summary>
    /// The work areas of the monitors in Windows' order, the game's own first; the rest follow in Windows' order.
    /// </summary>
    public static List<Native.RECT> WorkAreas()
    {
        IntPtr game = MonitorFromWindow(Native.MainWindow, MONITOR_DEFAULTTONEAREST);
        var first = new List<Native.RECT>();
        var rest = new List<Native.RECT>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr dc, ref Native.RECT r, IntPtr data) =>
        {
            var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf(typeof(MONITORINFO)) };
            if (GetMonitorInfo(monitor, ref info))
                (monitor == game ? first : rest).Add(info.rcWork);
            return true;
        }, IntPtr.Zero);
        first.AddRange(rest);
        return first;
    }

    public static short WheelDelta(IntPtr wParam) => (short)((wParam.ToInt64() >> 16) & 0xFFFF);

    public static Native.POINT PointOf(IntPtr lParam)
    {
        long v = lParam.ToInt64();
        return new Native.POINT { X = (short)(v & 0xFFFF), Y = (short)((v >> 16) & 0xFFFF) };
    }

    /// <summary>The window takes the keyboard (a text field in it was clicked).</summary>
    public static void Activate(IntPtr hwnd) => SetForegroundWindow(hwnd);

    public static bool IsForeground(IntPtr hwnd) => GetForegroundWindow() == hwnd;

    /// <summary>Windows' scaling of the monitor at a point, in dots per inch (96 = 100 %).</summary>
    public static float DpiAt(Native.POINT p)
    {
        try
        {
            if (GetDpiForMonitor(MonitorFromPoint(p, MONITOR_DEFAULTTONEAREST), MDT_EFFECTIVE_DPI, out uint dpi, out _) == 0 && dpi > 0)
                return dpi;
        }
        catch (DllNotFoundException) { }          // older Windows without per-monitor scaling: one scale for all
        catch (EntryPointNotFoundException) { }
        return 96f;
    }

    /// <summary>The game's own window on the desktop.</summary>
    public static Native.RECT GameWindowRect()
    {
        GetWindowRect(Native.MainWindow, out Native.RECT r);
        return r;
    }

    /// <summary>The (logical) left mouse button is held right now, wherever the pointer is.</summary>
    public static bool LeftButtonHeld()
    {
        const int SM_SWAPBUTTON = 23, VK_LBUTTON = 0x01, VK_RBUTTON = 0x02;
        return (GetAsyncKeyState(GetSystemMetrics(SM_SWAPBUTTON) != 0 ? VK_RBUTTON : VK_LBUTTON) & 0x8000) != 0;
    }
}
