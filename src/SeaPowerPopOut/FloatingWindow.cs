using System;
using Noesis;
using UnityEngine;
using GameWindow = SeapowerUI.Window;

namespace SeaPowerPopOut;

/// <summary>
/// One popped-out game window as a window of its own on the desktop. The game draws it into the pop-out picture
/// (see <see cref="FloatingBoard"/>); this window shows its part of that picture and hands the mouse back to the game's
/// UI, translated into the picture's pixels. Moving and resizing are done here, the Windows way, so a window goes
/// anywhere: across monitors, over the game, half off a screen.
/// </summary>
internal sealed class FloatingWindow
{
    private const int EdgePixels = 8;             // the resize band along the window's border
    private const int FarAway = -100000;          // a pointer position outside everything (hover ends)

    private enum Mode { None, Drag, Resize }

    private readonly FloatingBoard board;
    public readonly GameWindow Window;
    public readonly string Kind;
    /// <summary>Its window on the desktop now (<see cref="SteadyWindow"/> has three under Proton).</summary>
    public IntPtr Handle => desktop.Handle;
    private readonly SteadyWindow desktop;

    /// <summary>Where the game window's top left corner (with its resize frame) is on the desktop.</summary>
    public Vector2Int Place;
    /// <summary>The game window (with its frame) in the picture's pixels, this frame.</summary>
    public UnityEngine.Rect WindowRect;
    /// <summary>The part of the picture this window shows: the game window and its open menus.</summary>
    public UnityEngine.Rect Shown;
    public int ReadbacksPending;
    public bool Placed;                           // its first size is known and its place checked against the monitors
    public bool Dirty = true;
    /// <summary>Size factor for the monitor's Windows scaling, relative to the monitor windows first open on.</summary>
    public float Zoom = 1f;
    /// <summary>The game's World View: the world part of it takes the mouse for the 3D view (<see cref="WorldViewOut"/>).</summary>
    public readonly bool HoldsWorld;
    /// <summary>The World View's 3D picture in the picture's pixels, this frame (empty for other windows).</summary>
    public UnityEngine.Rect WorldRect;
    /// <summary>The World View's 3D picture element, found once.</summary>
    public SeapowerUI.Pip3DView WorldView;
    /// <summary>The last picture read back for this window (reused while the size stays).</summary>
    public byte[] Pixels;

    /// <summary>One of its menus is open (a tooltip does not count): the mouse is the menu's, also over the 3D picture.</summary>
    public bool MenuShown;
    /// <summary>Its width in the picture with room to grow, so the windows beside it stay put while it is resized.</summary>
    public float Slot;

    private const int LostReleaseFrames = 3;      // no button down for this long: the release of a drag got lost

    private bool leaveWatched;
    private bool resizeWaits;                     // the mouse moved: the new size is set once a frame
    private int framesUp;
    private Vector2Int moved;                     // how far drags have moved the window: a picture on its way moves along
    private Mode mode;
    private int edges;                            // 1 left, 2 right, 4 top, 8 bottom
    private Native.POINT startCursor;
    private Vector2Int startPlace;
    private Vector2 startSize;
    private Vector2Int? restorePlace;             // set while maximized: where it came from
    private Vector2 restoreSize;

    public FloatingWindow(FloatingBoard board, GameWindow window, string kind, Vector2Int place)
    {
        this.board = board;
        Window = window;
        Kind = kind;
        Place = place;
        HoldsWorld = WorldViewOut.IsWorldView(kind);
        desktop = new SteadyWindow("R.A.T.S. Pop-Out Windows", OnMessage);
    }

    public bool Alive => Handle != IntPtr.Zero;

    public void Destroy()
    {
        if (Handle == IntPtr.Zero)
            return;
        if (mode != Mode.None)
            Win32Window.Release();
        desktop.Destroy();
    }

    public bool Owns(IntPtr hwnd) => desktop.Owns(hwnd);

    public void Hide() => desktop.Hide();

    public void SetTopmost(bool topmost) => desktop.SetTopmost(topmost);

    public bool Resizing => mode == Mode.Resize;

    /// <summary>The player drags the window or one of its edges.</summary>
    public bool Busy => mode != Mode.None;

    /// <summary>Once a frame, before the game's UI lays itself out: the size the mouse asks for.</summary>
    public void FollowMouse()
    {
        if (mode == Mode.Resize && resizeWaits)
            ResizeTo(Win32Window.Cursor());
        resizeWaits = false;
    }

    /// <summary>Once a frame, after the game drew.</summary>
    public void Tick()
    {
        framesUp = mode == Mode.None || Win32Window.LeftButtonHeld() ? 0 : framesUp + 1;
        if (framesUp >= LostReleaseFrames)
        {
            Win32Window.Release();
            EndMode();
        }
        desktop.Tick();
    }

    /// <summary>Where a part of the picture drawn now belongs on the desktop, also once later drags moved the window.</summary>
    public Func<Vector2Int> PlaceOf(UnityEngine.Rect part)
    {
        Vector2Int at = ToDesktop(part.min) - moved;
        return () => at + moved;
    }

    /// <summary>Shows the pixels read back for a part of the picture at a place on the desktop.</summary>
    public void Present(UnityEngine.Rect part, Vector2Int at, byte alpha)
    {
        var place = new Native.RECT { Left = at.x, Top = at.y, Right = at.x + (int)part.width, Bottom = at.y + (int)part.height };
        if (!desktop.Present(Pixels, place, alpha, mode == Mode.Resize))
            Dirty = true;
    }

    /// <summary>Desktop position of a point of the picture, as this window places it.</summary>
    public Vector2Int ToDesktop(Vector2 picture) =>
        new Vector2Int(Place.x + Mathf.RoundToInt(picture.x - WindowRect.xMin), Place.y + Mathf.RoundToInt(picture.y - WindowRect.yMin));

    /// <summary>The pointer as a point of the picture, wherever it is.</summary>
    public Vector2 PictureAtCursor() => ToPicture(LocalCursor());

    private IntPtr OnMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (desktop.Swapping && msg == Win32Window.WM_CAPTURECHANGED)
            return IntPtr.Zero;
        // The World View's 3D picture: its mouse goes on to the game.
        bool world = HoldsWorld && mode == Mode.None && WorldViewOut.Message(this, msg, wParam, lParam);
        Native.POINT local = desktop.ToPicture(hwnd, Win32Window.PointOf(lParam));
        return world || OnPointer(msg, wParam, lParam, local) || OnButton(msg, local) || OnKey(msg, wParam)
            ? IntPtr.Zero : OnWindow(hwnd, msg, wParam, lParam);
    }

    /// <summary>Pointer moves, the wheel and the end of a drag. True = handled.</summary>
    private bool OnPointer(uint msg, IntPtr wParam, IntPtr lParam, Native.POINT local)
    {
        switch (msg)
        {
            case Win32Window.WM_MOUSEMOVE:
                MouseMoved(local);
                return true;
            case Win32Window.WM_MOUSEWHEEL:
                Wheel(Win32Window.PointOf(lParam), Win32Window.WheelDelta(wParam));
                return true;
            case Win32Window.WM_MOUSELEAVE:
                leaveWatched = false;
                if (mode == Mode.None)
                    board.View?.MouseMove(FarAway, FarAway);
                return true;
            case Win32Window.WM_CAPTURECHANGED:
                EndMode();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Hit test, activation and cursor; anything else as Windows does it.</summary>
    private IntPtr OnWindow(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case Win32Window.WM_NCHITTEST:
                // Glass mode: the window lets clicks through to the game (the game's window is ours too, same
                // thread), except on its title bar and while one of its menus is open: so the menu can end it again.
                if (board.Glass && !MenuOpen && !board.InTitleBar(this, ToPicture(LocalCursor())))
                    return new IntPtr(Win32Window.HTTRANSPARENT);
                return Win32Window.DefWindowProc(hwnd, msg, wParam, lParam);
            case Win32Window.WM_MOUSEACTIVATE:
                return new IntPtr(Win32Window.MA_NOACTIVATE);   // the game keeps the keyboard
            case Win32Window.WM_SETCURSOR:
                Win32Window.ShowCursor(CursorFor(EdgesAt(ToPicture(LocalCursor()))));
                return new IntPtr(1);
            default:
                return Win32Window.DefWindowProc(hwnd, msg, wParam, lParam);
        }
    }

    private bool OnButton(uint msg, Native.POINT local)
    {
        switch (msg)
        {
            case Win32Window.WM_LBUTTONDOWN: LeftDown(local); return true;
            case Win32Window.WM_LBUTTONUP: LeftUp(local); return true;
            case Win32Window.WM_LBUTTONDBLCLK: DoubleClick(local); return true;
            case Win32Window.WM_RBUTTONDOWN:
                board.Raise(this);
                Button(local, MouseButton.Right, down: true, twice: false);
                return true;
            case Win32Window.WM_RBUTTONUP: Button(local, MouseButton.Right, down: false, twice: false); return true;
            case Win32Window.WM_MBUTTONDOWN: Button(local, MouseButton.Middle, down: true, twice: false); return true;
            case Win32Window.WM_MBUTTONUP: Button(local, MouseButton.Middle, down: false, twice: false); return true;
            default: return false;
        }
    }

    /// <summary>
    /// Keys arrive only while a text field of this window has the keyboard (see <see cref="FloatingBoard.FocusAfterClick"/>).
    /// Esc gives the keyboard back to the game.
    /// </summary>
    private bool OnKey(uint msg, IntPtr wParam)
    {
        int vk = wParam.ToInt32();
        switch (msg)
        {
            case Win32Window.WM_KEYDOWN:
            case Win32Window.WM_SYSKEYDOWN:
                if (KeyMap.FromVirtualKey(vk) is Key down && down != Key.None)
                    board.View?.KeyDown(down);
                if (vk == 0x1B)
                    board.ReturnKeyboard();
                return true;
            case Win32Window.WM_KEYUP:
            case Win32Window.WM_SYSKEYUP:
                if (KeyMap.FromVirtualKey(vk) is Key up && up != Key.None)
                    board.View?.KeyUp(up);
                return true;
            case Win32Window.WM_CHAR:
                if (vk >= 32)                     // control characters come as keys (Back, Enter, Esc)
                    board.View?.Char((uint)vk);
                return true;
            default:
                return false;
        }
    }

    private Native.POINT LocalCursor()
    {
        Native.POINT p = Win32Window.Cursor();
        Vector2Int origin = ToDesktop(Shown.min);
        return new Native.POINT { X = p.X - origin.x, Y = p.Y - origin.y };
    }

    private Vector2 ToPicture(Native.POINT local) => new Vector2(Shown.xMin + local.X, Shown.yMin + local.Y);

    private void MouseMoved(Native.POINT local)
    {
        if (!leaveWatched)
        {
            Win32Window.WatchLeave(Handle);
            leaveWatched = true;
        }
        if (mode == Mode.Drag)
            DragTo(Win32Window.Cursor());
        else if (mode == Mode.Resize)
            resizeWaits = true;
        else
        {
            Vector2 p = ToPicture(local);
            board.View?.MouseMove((int)p.x, (int)p.y);
        }
    }

    private void LeftDown(Native.POINT local)
    {
        Win32Window.Capture(Handle);
        board.Raise(this);
        board.Clicked();
        Vector2 p = ToPicture(local);
        edges = EdgesAt(p);
        if (edges != 0)
            Begin(Mode.Resize);
        else if (board.OverHeader(Window, p))
            Begin(Mode.Drag);
        else
        {
            board.View?.MouseButtonDown((int)p.x, (int)p.y, MouseButton.Left);
            board.FocusAfterClick(this);
        }
    }

    /// <summary>A double click on the title bar maximizes the window on its monitor (or restores it), as in Windows.</summary>
    private void DoubleClick(Native.POINT local)
    {
        Vector2 p = ToPicture(local);
        if (board.OverHeader(Window, p))
            ToggleMaximize();
        else
            Button(local, MouseButton.Left, down: true, twice: true);
    }

    /// <summary>Fills the work area of the window's monitor, or goes back to where and how big it was.</summary>
    public void ToggleMaximize()
    {
        if (restorePlace.HasValue)
        {
            Place = restorePlace.Value;
            board.Resize(this, restoreSize);
            restorePlace = null;
        }
        else
        {
            Vector2Int centre = ToDesktop(WindowRect.center);
            Native.RECT a = Win32Window.WorkAreaAt(new Native.POINT { X = centre.x, Y = centre.y });
            restorePlace = Place;
            restoreSize = WindowRect.size;
            Place = new Vector2Int(a.Left, a.Top);
            board.Resize(this, new Vector2(a.Width, a.Height));
        }
        board.Remember(this);
    }

    public bool Maximized => restorePlace.HasValue;

    /// <summary>One of its menus or popups is open: what is shown reaches past the window itself.</summary>
    private bool MenuOpen => MenuShown || Shown.width > WindowRect.width + 1f || Shown.height > WindowRect.height + 1f;

    /// <summary>Moved or resized by hand (more than a jitter of the mouse): no longer maximized.</summary>
    private void LeaveMaximized(Native.POINT cursor)
    {
        if (Mathf.Abs(cursor.X - startCursor.X) + Mathf.Abs(cursor.Y - startCursor.Y) > 4)
            restorePlace = null;
    }

    /// <summary>Goes on with a drag that began on the main screen (the window was dragged out of the game).</summary>
    public void ContinueDrag()
    {
        Win32Window.Capture(Handle);
        Begin(Mode.Drag);
    }

    private void LeftUp(Native.POINT local)
    {
        if (mode != Mode.None)
        {
            Win32Window.Release();                // WM_CAPTURECHANGED ends the move or resize
            return;
        }
        Win32Window.Release();
        Vector2 p = ToPicture(local);
        board.View?.MouseButtonUp((int)p.x, (int)p.y, MouseButton.Left);
    }

    private void Button(Native.POINT local, MouseButton button, bool down, bool twice)
    {
        Vector2 p = ToPicture(local);
        if (twice)
            board.View?.MouseDoubleClick((int)p.x, (int)p.y, button);
        else if (down)
        {
            Win32Window.Capture(Handle);
            board.Clicked();
            board.View?.MouseButtonDown((int)p.x, (int)p.y, button);
        }
        else
        {
            Win32Window.Release();
            board.View?.MouseButtonUp((int)p.x, (int)p.y, button);
        }
    }

    private void Wheel(Native.POINT desktop, short delta)
    {
        Vector2Int origin = ToDesktop(Shown.min);
        Vector2 p = ToPicture(new Native.POINT { X = desktop.X - origin.x, Y = desktop.Y - origin.y });
        board.View?.MouseWheel((int)p.x, (int)p.y, delta);
    }

    private void Begin(Mode next)
    {
        mode = next;
        startCursor = Win32Window.Cursor();
        startPlace = Place;
        startSize = WindowRect.size;
    }

    private void EndMode()
    {
        if (mode == Mode.None)
            return;
        // Up to where the button was let go: with the game stuttering, the last moves may not have come.
        Native.POINT cursor = Win32Window.Cursor();
        resizeWaits |= cursor.X != startCursor.X || cursor.Y != startCursor.Y;
        FollowMouse();
        mode = Mode.None;
        edges = 0;
        Dirty = true;                             // the room a resize had around the picture goes
        board.Remember(this);
    }

    private void DragTo(Native.POINT cursor)
    {
        LeaveMaximized(cursor);
        var wanted = new Vector2Int(startPlace.x + cursor.X - startCursor.X, startPlace.y + cursor.Y - startCursor.Y);
        Vector2Int before = Place;
        Place = DesktopSnap.Move(board.Windows, this, wanted, cursor);
        moved += Place - before;
        Vector2Int at = ToDesktop(Shown.min);
        desktop.MoveTo(at.x, at.y);
    }

    private void ResizeTo(Native.POINT cursor)
    {
        LeaveMaximized(cursor);
        float dx = cursor.X - startCursor.X, dy = cursor.Y - startCursor.Y;
        var r = UnityEngine.Rect.MinMaxRect(
            startPlace.x + ((edges & 1) != 0 ? dx : 0f), startPlace.y + ((edges & 4) != 0 ? dy : 0f),
            startPlace.x + startSize.x + ((edges & 2) != 0 ? dx : 0f), startPlace.y + startSize.y + ((edges & 8) != 0 ? dy : 0f));
        r = DesktopSnap.Resize(board.Windows, this, r, edges, cursor);
        Vector2 size = board.Resize(this, r.size);
        // The edge held still stays put; a size the window could not take moves the dragged edge back.
        Place = new Vector2Int(
            (edges & 1) != 0 ? Mathf.RoundToInt(r.xMax - size.x) : startPlace.x,
            (edges & 4) != 0 ? Mathf.RoundToInt(r.yMax - size.y) : startPlace.y);
    }

    /// <summary>The pointer is on an edge that resizes the window.</summary>
    public bool CursorOnEdge() => EdgesAt(PictureAtCursor()) != 0;

    /// <summary>Which edges of the game window (with its frame) a point of the picture is on.</summary>
    private int EdgesAt(Vector2 p)
    {
        if (mode == Mode.Resize)
            return edges;
        UnityEngine.Rect r = WindowRect;
        if (Window.Maximized || p.x < r.xMin - 1f || p.x > r.xMax + 1f || p.y < r.yMin - 1f || p.y > r.yMax + 1f)
            return 0;
        int e = 0;
        if (p.x < r.xMin + EdgePixels) e |= 1;
        else if (p.x > r.xMax - EdgePixels) e |= 2;
        if (p.y < r.yMin + EdgePixels) e |= 4;
        else if (p.y > r.yMax - EdgePixels) e |= 8;
        return e;
    }

    private static int CursorFor(int e) => e switch
    {
        1 or 2 => Win32Window.IDC_SIZEWE,
        4 or 8 => Win32Window.IDC_SIZENS,
        5 or 10 => Win32Window.IDC_SIZENWSE,
        6 or 9 => Win32Window.IDC_SIZENESW,
        _ => Win32Window.IDC_ARROW,
    };
}
