using System;
using System.Runtime.InteropServices;

namespace SeaPowerPopOut;

/// <summary>The few Win32 calls the game's window and the floating windows share.</summary>
internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
        public bool Contains(RECT r) => r.Left >= Left && r.Top >= Top && r.Right <= Right && r.Bottom <= Bottom;
        public override string ToString() => $"{Left},{Top} {Width}x{Height}";
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X, Y;
    }

    /// <summary>The smallest rectangle around both.</summary>
    public static RECT Union(RECT a, RECT b) => new RECT
    {
        Left = Math.Min(a.Left, b.Left), Top = Math.Min(a.Top, b.Top),
        Right = Math.Max(a.Right, b.Right), Bottom = Math.Max(a.Bottom, b.Bottom),
    };

    private const uint GA_ROOT = 2;
    private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1), HWND_NOTOPMOST = new IntPtr(-2);
    private const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010, SWP_NOOWNERZORDER = 0x0200;

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();

    private static readonly uint Pid = GetCurrentProcessId();

    /// <summary>The game's own window, captured at startup while it is the only one. Owner of the floating windows.</summary>
    public static IntPtr MainWindow { get; private set; }

    public static void CaptureMainWindow()
    {
        try { MainWindow = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle; }
        catch { MainWindow = IntPtr.Zero; }       // the process could not be asked: the floating windows have no owner
    }

    private static bool IsOwn(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        return pid == Pid;
    }

    /// <summary>The top-level window of this process under the mouse pointer, or zero.</summary>
    public static IntPtr OwnWindowUnderCursor()
    {
        if (!GetCursorPos(out POINT p))
            return IntPtr.Zero;
        IntPtr hwnd = GetAncestor(WindowFromPoint(p), GA_ROOT);
        return hwnd != IntPtr.Zero && IsOwn(hwnd) ? hwnd : IntPtr.Zero;
    }

    /// <summary>One of the game's windows has the keyboard (the player is in the game, not in another program).</summary>
    public static bool GameInForeground()
    {
        IntPtr hwnd = GetForegroundWindow();
        return hwnd != IntPtr.Zero && IsOwn(hwnd);
    }

    public static void SetTopmost(IntPtr hwnd, bool topmost) =>
        SetWindowPos(hwnd, topmost ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0,
                     SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
}
