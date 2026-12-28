using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace SeaPowerPopOut;

/// <summary>
/// The desktop window of a popped-out window, without a flash when its size changes.
/// <para>Windows changes a layered window's size and picture in one step. Wine and Proton do not: a window that changes
/// size on the screen shows a blank white surface until the picture is there. So under Wine a new size goes into a second,
/// still hidden window, which then appears under the first one; that one leaves a moment later. While the player drags an
/// edge the window has transparent room around the picture, and only the picture in it changes until the room is used up.</para>
/// <para>Under Wine no window here ever covers a whole monitor: Wine hands such a one to the desktop as a fullscreen window,
/// which takes the clicks and the focus from the game.</para>
/// </summary>
internal sealed class SteadyWindow
{
    private const int CoverMs = 80;               // the old window stays over the new one until that is surely on the screen
    private const int Room = 512;                 // transparent pixels on each side of the picture while an edge is dragged

    private sealed class Side
    {
        public IntPtr Handle;
        public Win32Window.Canvas Canvas;
        public int X, Y;                          // the window's corner on the desktop
        public bool Roomy;                        // made for a drag: bigger than its picture

        public Side(string title, Win32Window.WndProc handler) => Handle = Win32Window.Create(title, handler);

        public Native.RECT Area => new Native.RECT { Left = X, Top = Y, Right = X + (Canvas?.Width ?? 0), Bottom = Y + (Canvas?.Height ?? 0) };

        /// <summary>Gives the window a picture; a hidden one stays hidden.</summary>
        public void Draw(byte[] pixels, Native.RECT picture, Native.RECT area, byte alpha)
        {
            if (Canvas == null || Canvas.Width != area.Width || Canvas.Height != area.Height)
            {
                Canvas?.Dispose();
                Canvas = new Win32Window.Canvas(area.Width, area.Height);
            }
            X = area.Left;
            Y = area.Top;
            var inside = new Native.RECT
            {
                Left = picture.Left - X, Top = picture.Top - Y, Right = picture.Right - X, Bottom = picture.Bottom - Y,
            };
            Canvas.PutInto(Handle, X, Y, pixels, inside, alpha);
        }

        public void MoveBy(int dx, int dy) => Win32Window.MoveTo(Handle, X += dx, Y += dy);

        public void Destroy()
        {
            if (Handle != IntPtr.Zero)
                Win32Window.Destroy(Handle);
            Handle = IntPtr.Zero;
            Canvas?.Dispose();
            Canvas = null;
        }
    }

    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Side[] sides;                // one on Windows, three under Wine
    private readonly bool steady;
    private Side front;
    private Side cover;                           // the window from before a change of size, still over front
    private Side pressed;                         // see-through, but the mouse button pressed in it is still down
    private Native.RECT lastPicture, lastArea;
    private Native.POINT pictureAt;               // the picture's corner on the desktop
    private long coverEnd;

    public SteadyWindow(string title, Win32Window.WndProc handler)
    {
        steady = Win32Window.UnderWine;
        sides = new Side[steady ? 3 : 1];
        for (int i = 0; i < sides.Length; i++)
            sides[i] = new Side(title, handler);
        front = sides[0];
    }

    /// <summary>The window on the screen now; another one after a change of size under Wine.</summary>
    public IntPtr Handle => front.Handle;

    /// <summary>Two windows change places: the mouse capture moves over, which must not end a drag.</summary>
    public bool Swapping { get; private set; }

    public bool Owns(IntPtr hwnd) => hwnd != IntPtr.Zero && Array.Exists(sides, s => s.Handle == hwnd);

    /// <summary>A point in one of its windows as a point of the picture.</summary>
    public Native.POINT ToPicture(IntPtr hwnd, Native.POINT p)
    {
        Side side = Array.Find(sides, s => s.Handle == hwnd) ?? front;
        return new Native.POINT { X = p.X + side.X - pictureAt.X, Y = p.Y + side.Y - pictureAt.Y };
    }

    /// <summary>
    /// Shows a picture at a place on the desktop. <paramref name="resizing"/>: its size is about to change again. False = the
    /// last change of size is not through yet: ask again with the next picture.
    /// </summary>
    public bool Present(byte[] pixels, Native.RECT picture, byte alpha, bool resizing)
    {
        bool roomy = steady && resizing;
        Native.RECT area = !steady ? picture : roomy ? DragArea(picture) : OffFullScreen(picture);
        bool sameSize = front.Canvas != null && front.Canvas.Width == area.Width && front.Canvas.Height == area.Height;
        bool swap = steady && front.Canvas != null && !sameSize;
        if (swap && cover != null)
            return false;
        pictureAt = new Native.POINT { X = picture.Left, Y = picture.Top };
        if (swap)
        {
            Side next = Array.Find(sides, s => s != front && s != pressed);
            next.Draw(pixels, picture, area, alpha);
            SwapTo(next);
        }
        else
        {
            front.Draw(pixels, picture, area, alpha);
            Win32Window.Show(front.Handle);
        }
        front.Roomy = roomy;
        return true;
    }

    /// <summary>Once a frame: the window from before a change of size leaves when the new one is on the screen.</summary>
    public void Tick()
    {
        if (cover != null && clock.ElapsedMilliseconds >= coverEnd)
            Uncover();
        if (pressed != null && !ButtonHeld())
        {
            Win32Window.Hide(pressed.Handle);
            pressed = null;
        }
    }

    /// <summary>Moves the picture's corner to x, y on the desktop.</summary>
    public void MoveTo(int x, int y)
    {
        int dx = x - pictureAt.X, dy = y - pictureAt.Y;
        cover?.MoveBy(dx, dy);
        front.MoveBy(dx, dy);
        pictureAt = new Native.POINT { X = x, Y = y };
    }

    public void Hide()
    {
        cover = pressed = null;
        foreach (Side side in sides)
            Win32Window.Hide(side.Handle);
    }

    public void SetTopmost(bool topmost)
    {
        foreach (Side side in sides)
            Native.SetTopmost(side.Handle, topmost);
    }

    public void Destroy()
    {
        foreach (Side side in sides)
            side.Destroy();
    }

    /// <summary>The window's place during a drag: it stays as it is while the picture fits, so nothing but the picture changes.</summary>
    private Native.RECT DragArea(Native.RECT picture)
    {
        if (front.Roomy && front.Area.Contains(picture))
            return front.Area;
        // Not out over the desktop's edge: Wine cuts a window off there.
        List<Native.RECT> monitors = Win32Window.WorkAreas();
        Native.RECT desktop = picture;
        foreach (Native.RECT monitor in monitors)
            desktop = Native.Union(desktop, monitor);
        var roomy = new Native.RECT
        {
            Left = Math.Max(desktop.Left, picture.Left - Room), Top = Math.Max(desktop.Top, picture.Top - Room),
            Right = Math.Min(desktop.Right, picture.Right + Room), Bottom = Math.Min(desktop.Bottom, picture.Bottom + Room),
        };
        return OffFullScreen(roomy, picture, monitors);
    }

    /// <summary>The window's place around a picture that stays: the picture's own, worked out once per place.</summary>
    private Native.RECT OffFullScreen(Native.RECT picture)
    {
        if (!picture.Equals(lastPicture))
        {
            lastPicture = picture;
            lastArea = OffFullScreen(picture, picture, Win32Window.WorkAreas());
        }
        return lastArea;
    }

    /// <summary>An area that covers a whole monitor ends a pixel short of it: beside the picture, else at its bottom row.</summary>
    private static Native.RECT OffFullScreen(Native.RECT area, Native.RECT picture, List<Native.RECT> monitors)
    {
        foreach (Native.RECT monitor in monitors)
        {
            if (!area.Contains(monitor))
                continue;
            if (picture.Top > monitor.Top) area.Top = monitor.Top + 1;
            else if (picture.Left > monitor.Left) area.Left = monitor.Left + 1;
            else if (picture.Right < monitor.Right) area.Right = monitor.Right - 1;
            else if (picture.Bottom <= monitor.Bottom) area.Bottom = monitor.Bottom - 1;
        }
        return area;
    }

    private void SwapTo(Side next)
    {
        cover = front;
        front = next;
        Win32Window.ShowUnder(front.Handle, cover.Handle);
        coverEnd = clock.ElapsedMilliseconds + CoverMs;
        Swapping = true;
        Win32Window.PassOn(cover.Handle, front.Handle);
        Swapping = false;
    }

    // X11 ties a press of the mouse to the window it began in: that one stays where it is until the release, only see-through.
    private void Uncover()
    {
        if (pressed == null && ButtonHeld())
        {
            pressed = cover;
            pressed.Canvas.Blank(pressed.Handle, pressed.X, pressed.Y);
        }
        else
            Win32Window.Hide(cover.Handle);
        cover = null;
    }

    private static bool ButtonHeld() => Win32Window.ButtonHeld(0) || Win32Window.ButtonHeld(1) || Win32Window.ButtonHeld(2);
}
