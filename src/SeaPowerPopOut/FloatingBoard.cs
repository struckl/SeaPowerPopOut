using System;
using System.Collections.Generic;
using Noesis;
using UnityEngine;
using UnityEngine.Rendering;
using GameWindow = SeapowerUI.Window;

namespace SeaPowerPopOut;

/// <summary>
/// The pop-out picture and the floating windows that show it.
/// <para>The game draws every popped-out window into one picture of its own (a NoesisView rendering into a texture),
/// side by side with room around each for its menus and tooltips. Each window's part is read back from the graphics
/// card whenever the game drew something new and shown in that window's own desktop window
/// (<see cref="FloatingWindow"/>), which can sit anywhere: on any monitor, across two, over the game.</para>
/// </summary>
internal sealed class FloatingBoard
{
    private const float Gap = 160f;               // room around each window in the picture (window units)
    private const int TextureStep = 256;          // the picture grows in steps, not at every resize
    private const int MaxTexture = 16384;
    private const int Cascade = 40;               // pixels between windows opening at the default place
    private const float SnapPixels = 24f;          // desktop pixels
    private const float TopmostCheckInterval = 0.5f;

    private readonly List<FloatingWindow> windows = new List<FloatingWindow>();
    private readonly FrameworkElement root;
    private readonly Action clicked;
    private RenderTexture texture;
    private float scale = 1f;
    private bool topmost;
    private float nextTopmostCheck;

    public NoesisView View { get; set; }

    public FloatingBoard(FrameworkElement root, Action clicked)
    {
        this.root = root;
        this.clicked = clicked;
    }

    /// <summary>The picture the game draws the windows into; replaced when it has to grow.</summary>
    public RenderTexture Texture => texture ??= NewTexture(TextureStep, TextureStep);

    /// <summary>Pixels per window unit in the picture (and so on the desktop).</summary>
    public float Scale { set => scale = Mathf.Max(0.1f, value); }

    public bool Owns(IntPtr hwnd) => windows.Exists(w => w.Handle == hwnd);

    public bool IsFloating(GameWindow window) => windows.Exists(w => ReferenceEquals(w.Window, window));

    /// <summary>
    /// Once a frame, after the game drew: windows come and go with the game windows, the picture is laid out, and
    /// every window whose part changed asks the graphics card for its pixels.
    /// </summary>
    public void Update(List<GameWindow> gameWindows, List<UnityEngine.Rect> overlays)
    {
        Follow(gameWindows);
        LayOut();
        bool drawn = View != null && View.NeedsRendering;
        foreach (FloatingWindow w in windows)
        {
            if (!w.Alive)
                continue;
            UnityEngine.Rect shown = Union(w, overlays);
            if (shown != w.Shown)
            {
                w.Shown = shown;
                w.Dirty = true;
            }
            if ((drawn || w.Dirty) && !w.ReadbackPending)
                Read(w);
        }
    }

    public void KeepOnTop(bool wanted)
    {
        if (Time.unscaledTime < nextTopmostCheck)
            return;
        nextTopmostCheck = Time.unscaledTime + TopmostCheckInterval;
        bool top = wanted && Native.GameInForeground();
        if (top == topmost)
            return;
        topmost = top;
        foreach (FloatingWindow w in windows)
        {
            if (w.Alive)
                Native.SetTopmost(w.Handle, top);
        }
    }

    public void Clear()
    {
        foreach (FloatingWindow w in windows)
            w.Destroy();
        windows.Clear();
        if (texture != null)
        {
            texture.Release();
            UnityEngine.Object.Destroy(texture);
            texture = null;
        }
    }

    internal void Clicked() => clicked?.Invoke();

    /// <summary>The point of the picture is on the window's title bar (and not on one of its buttons).</summary>
    internal bool OverHeader(GameWindow window, Vector2 p)
    {
        if (window.Maximized || window.HeaderThumb == null)
            return false;
        HitTestResult hit = VisualTreeHelper.HitTest(root, new Point(p.x, p.y));
        for (DependencyObject d = hit.VisualHit; d != null; d = VisualTreeHelper.GetParent(d))
        {
            if (d is ButtonBase)
                return false;
            if (ReferenceEquals(d, window.HeaderThumb))
                return true;
        }
        return false;
    }

    /// <summary>
    /// A dragged window's place: snapped to every monitor's edges and to the other windows (unless Shift is held), and
    /// never out into empty space. The snap works from where the mouse wants the window, so dragging on past a monitor
    /// edge lets go of it and the window crosses onto the next monitor.
    /// </summary>
    internal Vector2Int Snap(FloatingWindow moving, Vector2Int wanted, Native.POINT cursor)
    {
        List<Native.RECT> areas = Win32Window.WorkAreas();
        var r = new UnityEngine.Rect(wanted.x, wanted.y, moving.WindowRect.width, moving.WindowRect.height);
        if (Settings.Snap.Value && !Win32Window.ShiftHeld())
            r.position = new Vector2(SnapAxis(r, areas, moving, horizontal: true), SnapAxis(r, areas, moving, horizontal: false));
        if (!Covered(r, areas))
            r.position = Inside(r, Win32Window.WorkAreaAt(cursor));
        return new Vector2Int(Mathf.RoundToInt(r.x), Mathf.RoundToInt(r.y));
    }

    /// <summary>
    /// The window's position on one axis with whichever of its two edges is nearer to a snap target snapped
    /// (<see cref="SnapEdge"/>: monitor edges, other windows' edges).
    /// </summary>
    private float SnapAxis(UnityEngine.Rect r, List<Native.RECT> areas, FloatingWindow moving, bool horizontal)
    {
        float lo = horizontal ? r.xMin : r.yMin, hi = horizontal ? r.xMax : r.yMax;
        float dLo = SnapEdge(lo, r, areas, moving, horizontal) - lo;
        float dHi = SnapEdge(hi, r, areas, moving, horizontal) - hi;
        float d = dLo == 0f ? dHi : dHi == 0f ? dLo : Mathf.Abs(dLo) <= Mathf.Abs(dHi) ? dLo : dHi;
        return lo + d;
    }

    /// <summary>
    /// A resized window's box (desktop pixels): each dragged edge snaps to monitor edges and to the other windows'
    /// edges (unless Shift is held), and never reaches out into empty space.
    /// </summary>
    internal UnityEngine.Rect SnapResize(FloatingWindow moving, UnityEngine.Rect r, int edges, Native.POINT cursor)
    {
        List<Native.RECT> areas = Win32Window.WorkAreas();
        if (Settings.Snap.Value && !Win32Window.ShiftHeld())
        {
            if ((edges & 1) != 0) r.xMin = SnapEdge(r.xMin, r, areas, moving, horizontal: true);
            if ((edges & 2) != 0) r.xMax = SnapEdge(r.xMax, r, areas, moving, horizontal: true);
            if ((edges & 4) != 0) r.yMin = SnapEdge(r.yMin, r, areas, moving, horizontal: false);
            if ((edges & 8) != 0) r.yMax = SnapEdge(r.yMax, r, areas, moving, horizontal: false);
        }
        if (Covered(r, areas))
            return r;
        Native.RECT a = Win32Window.WorkAreaAt(cursor);
        if ((edges & 1) != 0) r.xMin = Mathf.Max(r.xMin, a.Left);
        if ((edges & 2) != 0) r.xMax = Mathf.Min(r.xMax, a.Right);
        if ((edges & 4) != 0) r.yMin = Mathf.Max(r.yMin, a.Top);
        if ((edges & 8) != 0) r.yMax = Mathf.Min(r.yMax, a.Bottom);
        return r;
    }

    /// <summary>The nearest target for one dragged edge: a monitor edge or another window's edge beside it.</summary>
    private float SnapEdge(float edge, UnityEngine.Rect r, List<Native.RECT> areas, FloatingWindow moving, bool horizontal)
    {
        var nearest = new SmartWindows.WindowGeometry.Nearest(edge, SnapPixels);
        foreach (Native.RECT a in areas)
        {
            if (!Overlaps(r, new UnityEngine.Rect(a.Left, a.Top, a.Width, a.Height), !horizontal, 0f))
                continue;
            nearest.Try(horizontal ? a.Left : a.Top);
            nearest.Try(horizontal ? a.Right : a.Bottom);
        }
        foreach (FloatingWindow w in windows)
        {
            if (w == moving || !w.Alive)
                continue;
            var o = new UnityEngine.Rect(w.Place.x, w.Place.y, w.WindowRect.width, w.WindowRect.height);
            if (!Overlaps(r, o, !horizontal, SnapPixels))
                continue;
            nearest.Try(horizontal ? o.xMin : o.yMin);
            nearest.Try(horizontal ? o.xMax : o.yMax);
        }
        return nearest.Best;
    }

    /// <summary>The two boxes overlap (within <paramref name="reach"/>) along one axis.</summary>
    private static bool Overlaps(UnityEngine.Rect a, UnityEngine.Rect b, bool horizontal, float reach) =>
        horizontal ? a.xMin < b.xMax + reach && a.xMax > b.xMin - reach : a.yMin < b.yMax + reach && a.yMax > b.yMin - reach;

    /// <summary>Every point along the window's border lies on some monitor: no part hangs out into empty space.</summary>
    private static bool Covered(UnityEngine.Rect r, List<Native.RECT> areas)
    {
        const float Step = 32f;
        int nx = Mathf.Max(1, Mathf.CeilToInt(r.width / Step)), ny = Mathf.Max(1, Mathf.CeilToInt(r.height / Step));
        for (int i = 0; i <= nx; i++)
        {
            float x = Mathf.Lerp(r.xMin, r.xMax - 1f, i / (float)nx);
            if (!OnSome(x, r.yMin, areas) || !OnSome(x, r.yMax - 1f, areas))
                return false;
        }
        for (int i = 0; i <= ny; i++)
        {
            float y = Mathf.Lerp(r.yMin, r.yMax - 1f, i / (float)ny);
            if (!OnSome(r.xMin, y, areas) || !OnSome(r.xMax - 1f, y, areas))
                return false;
        }
        return true;
    }

    private static bool OnSome(float x, float y, List<Native.RECT> areas) =>
        areas.Exists(a => x >= a.Left && x < a.Right && y >= a.Top && y < a.Bottom);

    /// <summary>The window pushed inside one monitor (its top left corner, when it is bigger than the monitor).</summary>
    private static Vector2 Inside(UnityEngine.Rect r, Native.RECT a) => new Vector2(
        Mathf.Max(a.Left, Mathf.Min(r.x, a.Right - r.width)),
        Mathf.Max(a.Top, Mathf.Min(r.y, a.Bottom - r.height)));

    /// <summary>Sets a resized window's size (frame included, pixels); returns the size it can take.</summary>
    internal Vector2 Resize(FloatingWindow w, Vector2 wanted)
    {
        GameWindow window = w.Window;
        float frameX = w.WindowRect.width - window.ActualWidth * scale;
        float frameY = w.WindowRect.height - window.ActualHeight * scale;
        float width = Mathf.Max(wanted.x - frameX, Mathf.Max(window.MinWidth, 40f) * scale) / scale;
        float height = Mathf.Max(wanted.y - frameY, Mathf.Max(window.MinHeight, 30f) * scale) / scale;
        if (!float.IsInfinity(window.MaxWidth)) width = Mathf.Min(width, window.MaxWidth);
        if (!float.IsInfinity(window.MaxHeight)) height = Mathf.Min(height, window.MaxHeight);
        window.Width = width;
        window.Height = height;
        return new Vector2(width * scale + frameX, height * scale + frameY);
    }

    internal void Remember(FloatingWindow w) => Layout.SetScreenPlace(w.Kind, w.Place.x, w.Place.y);

    private void Follow(List<GameWindow> gameWindows)
    {
        for (int i = windows.Count - 1; i >= 0; i--)
        {
            if (!gameWindows.Contains(windows[i].Window))
            {
                windows[i].Destroy();
                windows.RemoveAt(i);
            }
        }
        foreach (GameWindow window in gameWindows)
        {
            if (!IsFloating(window))
                Add(window);
        }
    }

    private void Add(GameWindow window)
    {
        string kind = window.DataContext?.GetType().Name ?? "";
        var w = new FloatingWindow(this, window, kind, StartPlace(kind));
        if (!w.Alive)
        {
            Rig.Log.Warn($"{kind}: its own desktop window could not be made - it stays hidden.");
            return;
        }
        windows.Add(w);
    }

    /// <summary>The remembered place, kept on a monitor that is still there; else the pop-out screen, cascaded.</summary>
    private Vector2Int StartPlace(string kind)
    {
        if (Layout.TryGetScreenPlace(kind, out int x, out int y))
        {
            Native.RECT near = Win32Window.WorkAreaAt(new Native.POINT { X = x, Y = y });
            return new Vector2Int(Mathf.Clamp(x, near.Left - 100, near.Right - 100), Mathf.Clamp(y, near.Top, near.Bottom - 40));
        }
        List<Native.RECT> areas = Win32Window.WorkAreas();
        int wanted = Settings.Monitor.Value <= 0 ? 1 : Settings.Monitor.Value - 1;
        Native.RECT area = areas[Mathf.Clamp(wanted, 0, areas.Count - 1)];
        int step = Cascade * (windows.Count + 1);
        return new Vector2Int(area.Left + step, area.Top + step);
    }

    /// <summary>The windows side by side in the picture, each with room around it, and the picture big enough.</summary>
    private void LayOut()
    {
        float x = Gap, height = 0f;
        foreach (FloatingWindow w in windows)
        {
            GameWindow window = w.Window;
            if (Math.Abs(window.X - x) > 0.5f) window.X = x;
            if (Math.Abs(window.Y - Gap) > 0.5f) window.Y = Gap;
            x += window.ActualWidth + Gap;
            height = Mathf.Max(height, window.ActualHeight);
            w.WindowRect = ScreenCutOut.Bounds(Frame(window)) ?? default;
        }
        Grow(Mathf.CeilToInt(x * scale), Mathf.CeilToInt((height + 2f * Gap) * scale));
    }

    private static FrameworkElement Frame(GameWindow window) =>
        window.Visibility == Visibility.Visible && VisualTreeHelper.GetChildrenCount(window) > 0
            ? VisualTreeHelper.GetChild(window, 0) as FrameworkElement : null;

    private void Grow(int width, int height)
    {
        if (texture != null && texture.width >= width && texture.height >= height)
            return;
        int w = Mathf.Min(MaxTexture, Mathf.CeilToInt(Mathf.Max(width, texture?.width ?? 0) / (float)TextureStep) * TextureStep);
        int h = Mathf.Min(MaxTexture, Mathf.CeilToInt(Mathf.Max(height, texture?.height ?? 0) / (float)TextureStep) * TextureStep);
        RenderTexture old = texture;
        texture = NewTexture(w, h);
        if (View != null)
            View.Texture = texture;
        if (old != null)
        {
            old.Release();
            UnityEngine.Object.Destroy(old);
        }
        foreach (FloatingWindow f in windows)
            f.Dirty = true;
        Rig.Log.Debug($"pop-out picture {w}x{h}");
    }

    private static RenderTexture NewTexture(int width, int height)
    {
        // In linear colour space the game's UI is drawn to sRGB targets; read back that way the pixels come out as on screen.
        var readWrite = QualitySettings.activeColorSpace == ColorSpace.Linear ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Default;
        var t = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, readWrite) { name = "SeaPowerPopOut picture" };
        t.Create();
        return t;
    }

    /// <summary>The window with its frame and every open menu or tooltip that lies in its room of the picture.</summary>
    private UnityEngine.Rect Union(FloatingWindow w, List<UnityEngine.Rect> overlays)
    {
        UnityEngine.Rect r = w.WindowRect;
        if (r.width <= 0f || r.height <= 0f)
            return default;
        float roomMin = r.xMin - Gap * scale * 0.5f, roomMax = r.xMax + Gap * scale * 0.5f;
        foreach (UnityEngine.Rect o in overlays)
        {
            if (o.center.x >= roomMin && o.center.x < roomMax)
                r = UnityEngine.Rect.MinMaxRect(Mathf.Min(r.xMin, o.xMin), Mathf.Min(r.yMin, o.yMin), Mathf.Max(r.xMax, o.xMax), Mathf.Max(r.yMax, o.yMax));
        }
        int x0 = Mathf.Max(0, Mathf.FloorToInt(r.xMin)), y0 = Mathf.Max(0, Mathf.FloorToInt(r.yMin));
        int x1 = Mathf.Min(Texture.width, Mathf.CeilToInt(r.xMax)), y1 = Mathf.Min(Texture.height, Mathf.CeilToInt(r.yMax));
        return x1 > x0 && y1 > y0 ? new UnityEngine.Rect(x0, y0, x1 - x0, y1 - y0) : default;
    }

    private void Read(FloatingWindow w)
    {
        UnityEngine.Rect r = w.Shown;
        if (r.width <= 0f || r.height <= 0f)
        {
            Win32Window.Hide(w.Handle);
            w.Dirty = false;
            return;
        }
        w.Dirty = false;
        w.ReadbackPending = true;
        int width = (int)r.width, height = (int)r.height;
        // Unity reads textures bottom row first.
        int y = Texture.height - (int)r.yMax;
        AsyncGPUReadback.Request(Texture, 0, (int)r.xMin, width, y, height, 0, 1, UnityEngine.TextureFormat.BGRA32,
            request => Arrived(w, request, r));
    }

    private static void Arrived(FloatingWindow w, AsyncGPUReadbackRequest request, UnityEngine.Rect r)
    {
        w.ReadbackPending = false;
        if (!w.Alive || request.hasError)
            return;
        int width = (int)r.width, height = (int)r.height;
        byte[] pixels = request.GetData<byte>().ToArray();
        if (pixels.Length < width * height * 4)
            return;
        Vector2Int at = w.ToDesktop(r.min);
        Win32Window.Present(w.Handle, pixels, width, height, at.x, at.y);
    }
}
