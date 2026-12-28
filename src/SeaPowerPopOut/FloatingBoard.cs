using System;
using System.Collections.Generic;
using Noesis;
using SeaPower;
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
    private const float Gap = 480f;               // room around each window in the picture for its menus and panels (window units)
    private const int TextureStep = 1024;         // the picture grows in steps, not at every resize
    private const float SlotStep = 512f;          // a window's room in the picture grows in steps: its neighbours stay put
    private const int MaxTexture = 16384;
    private const int Cascade = 40;               // pixels between windows opening at the default place
    private const float TopmostCheckInterval = 0.5f;
    // A read-back takes two or three frames; with one at a time the World View, or a window being resized, would show
    // every third frame only.
    private const int SmoothReadbacks = 4;
    private const int OpaqueCheckStep = 16;       // pixels between the samples of the World View's alpha

    private readonly List<FloatingWindow> windows = new List<FloatingWindow>();
    private readonly FrameworkElement root;
    private readonly ItemsControl items;
    private readonly Action clicked;
    private RenderTexture texture;
    private float scale = 1f;
    private float baseDpi = 96f;
    private bool topmost;
    private float nextTopmostCheck;
    private float nextRefresh;
    private bool drawnSinceRefresh;
    private bool hidden, glass;
    private int grownFrame = -1;                  // the picture is new, and empty until the next frame is drawn

    /// <summary>A window dragged out of the game: when it opens here, the drag goes on in its own window.</summary>
    public static string DragOnArrival;

    public NoesisView View { get; set; }

    public FloatingBoard(FrameworkElement root, ItemsControl items, Action clicked)
    {
        this.root = root;
        this.items = items;
        this.clicked = clicked;
    }

    public IReadOnlyList<FloatingWindow> Windows => windows;

    /// <summary>The picture the game draws the windows into; replaced when it has to grow.</summary>
    public RenderTexture Texture => texture ??= NewTexture(TextureStep, TextureStep);

    /// <summary>Pixels per window unit in the picture (and so on the desktop).</summary>
    public float Scale { set => scale = Mathf.Max(0.1f, value); }

    /// <summary>The monitor whose Windows scaling the window size is made for; others scale from it.</summary>
    public void SetBaseMonitor(Native.RECT area) =>
        baseDpi = Win32Window.DpiAt(new Native.POINT { X = (area.Left + area.Right) / 2, Y = (area.Top + area.Bottom) / 2 });

    public bool Owns(IntPtr hwnd) => windows.Exists(w => w.Owns(hwnd));

    public bool IsMaximized(GameWindow window) => windows.Exists(w => ReferenceEquals(w.Window, window) && w.Maximized);

    public FloatingWindow Find(GameWindow window) => windows.Find(w => ReferenceEquals(w.Window, window));

    /// <summary>
    /// A click on a window brings it in front of the other popped-out windows, as Windows does with its own: otherwise a
    /// menu it opens can land behind the window beside it.
    /// </summary>
    internal void Raise(FloatingWindow w)
    {
        if (w.Alive)
            Win32Window.BringToFront(w.Handle, topmost);
    }

    public bool IsFloating(GameWindow window) => windows.Exists(w => ReferenceEquals(w.Window, window));

    /// <summary>The floating window that holds the game's World View, if it is popped out and shown.</summary>
    public FloatingWindow WorldHolder() => hidden ? null : windows.Find(w => w.HoldsWorld && w.Alive);

    /// <summary>Where the World View's 3D picture is in the picture this frame (its element is looked up once).</summary>
    private static void FindWorld(FloatingWindow w)
    {
        if (w.WorldView == null || !w.WorldView.IsLoaded)
            w.WorldView = SmartWindows.VisualSearch.First<SeapowerUI.Pip3DView>(w.Window);
        w.WorldRect = ScreenCutOut.Bounds(w.WorldView) ?? default;
    }

    /// <summary>The player drags a window or one of its edges.</summary>
    public bool Busy => windows.Exists(w => w.Busy);

    /// <summary>Once a frame, before the game's UI lays itself out: a window being resized takes the size the mouse asks for.</summary>
    public void FollowMouse()
    {
        foreach (FloatingWindow w in windows)
            w.FollowMouse();
    }

    /// <summary>
    /// Once a frame, after the game drew: windows come and go with the game windows, the picture is laid out, and
    /// every window whose part changed asks the graphics card for its pixels.
    /// </summary>
    public void Update(List<GameWindow> gameWindows, List<ScreenCutOut.Overlay> overlays)
    {
        Follow(gameWindows);
        foreach (FloatingWindow w in windows)
            w.Tick();
        if (hidden)
            return;
        LayOut();
        // New pixels at the refresh rate (setting); a window whose part changed (menu opened) gets them at once.
        drawnSinceRefresh |= View != null && View.NeedsRendering;
        bool refresh = Time.unscaledTime >= nextRefresh;
        if (refresh)
            nextRefresh = Time.unscaledTime + 1f / Mathf.Max(1f, Mathf.Round(Settings.RefreshRate.Value));
        // The World View follows the game frame by frame, or its option to draw the 3D view every second or fourth one.
        bool worldDrawn = CameraManager.Main != null && CameraManager.Main.enabled;
        foreach (FloatingWindow w in windows)
        {
            if (!w.Alive)
                continue;
            if (w.HoldsWorld)
            {
                FindWorld(w);
                if (worldDrawn)
                    w.Dirty = true;
            }
            UnityEngine.Rect shown = Union(w, overlays);
            if (shown != w.Shown)
            {
                w.Shown = shown;
                w.Dirty = true;
            }
            if (refresh && drawnSinceRefresh)
                w.Dirty = true;
            if (w.Dirty && Time.frameCount != grownFrame && w.ReadbacksPending < (w.HoldsWorld || w.Resizing ? SmoothReadbacks : 1))
                Read(w);
        }
        if (refresh)
            drawnSinceRefresh = false;
    }

    /// <summary>Hotkey: every popped-out window disappears, or comes back.</summary>
    public void ToggleHidden()
    {
        hidden = !hidden;
        foreach (FloatingWindow w in windows)
        {
            if (hidden)
                w.Hide();
            else
                w.Dirty = true;
        }
        Rig.Log.Info(hidden ? "Popped-out windows hidden." : "Popped-out windows shown again.");
    }

    public bool Glass => glass;

    /// <summary>
    /// Glass mode (menu entry or key): the windows turn see-through and let every click through to the game, except on
    /// their title bars, where the menu can end it again. Again to end it.
    /// </summary>
    public void ToggleGlass()
    {
        glass = !glass;
        foreach (FloatingWindow w in windows)
            w.Dirty = true;
        Rig.Log.Info(glass ? "Glass mode on: popped-out windows let clicks through (title bars excepted)." : "Glass mode off.");
    }

    /// <summary>A point of the picture lies on the window's title bar (its buttons included).</summary>
    internal bool InTitleBar(FloatingWindow w, Vector2 p)
    {
        UnityEngine.Rect? header = ScreenCutOut.Bounds(w.Window.HeaderThumb);
        return header.HasValue && p.y >= w.WindowRect.yMin && p.y <= header.Value.yMax
            && p.x >= w.WindowRect.xMin && p.x <= w.WindowRect.xMax;
    }

    /// <summary>Menu entry: the window fills its monitor, or comes back from that.</summary>
    internal void ToggleMaximize(GameWindow window) => Find(window)?.ToggleMaximize();

    /// <summary>After a click into a window: a text field that got the focus gets the keyboard; else the game keeps it.</summary>
    internal void FocusAfterClick(FloatingWindow w)
    {
        UIElement focused = root.Keyboard?.FocusedElement;
        if (focused is TextBox || focused is PasswordBox)
        {
            Win32Window.Activate(w.Handle);
            ActivateView();
        }
        else if (Win32Window.IsForeground(w.Handle))
            ReturnKeyboard();
    }

    private static readonly HarmonyLib.AccessTools.FieldRef<NoesisView, View> UiView =
        HarmonyLib.AccessTools.FieldRefAccess<NoesisView, View>("_uiView");

    /// <summary>One of the floating windows is the active window (a text field in it has the keyboard).</summary>
    internal bool HasKeyboard() => windows.Exists(w => Win32Window.IsForeground(w.Handle));

    /// <summary>The view takes keys again after Unity deactivated it (it thinks the game lost the focus).</summary>
    internal void ActivateView()
    {
        if (View != null)
            UiView(View)?.Activate();
    }

    /// <summary>The keyboard goes back to the game's own window.</summary>
    internal void ReturnKeyboard()
    {
        if (windows.Exists(w => Win32Window.IsForeground(w.Handle)))
            Win32Window.Activate(Native.MainWindow);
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
                w.SetTopmost(top);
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

    /// <summary>Sets a resized window's size (frame included, pixels); returns the size it can take.</summary>
    internal Vector2 Resize(FloatingWindow w, Vector2 wanted)
    {
        GameWindow window = w.Window;
        float unit = scale * w.Zoom;
        float frameX = w.WindowRect.width - window.ActualWidth * unit;
        float frameY = w.WindowRect.height - window.ActualHeight * unit;
        float width = Mathf.Max(wanted.x - frameX, Mathf.Max(window.MinWidth, 40f) * unit) / unit;
        float height = Mathf.Max(wanted.y - frameY, Mathf.Max(window.MinHeight, 30f) * unit) / unit;
        if (!float.IsInfinity(window.MaxWidth)) width = Mathf.Min(width, window.MaxWidth);
        if (!float.IsInfinity(window.MaxHeight)) height = Mathf.Min(height, window.MaxHeight);
        window.Width = width;
        window.Height = height;
        return new Vector2(width * unit + frameX, height * unit + frameY);
    }

    /// <summary>The open windows of a loaded layout take its places and sizes.</summary>
    public void Arrange(SmartWindows.SavedLayouts set)
    {
        foreach (FloatingWindow w in windows)
        {
            if (!set.TryGet(w.Kind, out SmartWindows.SavedLayout p))
                continue;
            w.Place = new Vector2Int((int)p.X, (int)p.Y);
            if (!float.IsNaN(p.W)) w.Window.Width = p.W;
            if (!float.IsNaN(p.H)) w.Window.Height = p.H;
            w.Dirty = true;
        }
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
        string kind = (PopOutScreen.Instance?.ItemOf(window) ?? window.DataContext)?.GetType().Name ?? "";
        var w = new FloatingWindow(this, window, kind, StartPlace(kind));
        if (!w.Alive)
        {
            Rig.Log.Warn($"{kind}: its own desktop window could not be made - it stays hidden.");
            return;
        }
        windows.Add(w);
        if (DragOnArrival == kind)
        {
            DragOnArrival = null;
            if (Win32Window.LeftButtonHeld())
                w.ContinueDrag();
        }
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
        int monitor = Mathf.RoundToInt(Settings.Monitor.Value);
        int wanted = monitor <= 0 ? 1 : monitor - 1;
        Native.RECT area = areas[Mathf.Clamp(wanted, 0, areas.Count - 1)];
        int step = Cascade * (windows.Count + 1);
        return new Vector2Int(area.Left + step, area.Top + step);
    }

    /// <summary>
    /// The windows side by side in the picture (in its pixels), each with room around it, and the picture big enough.
    /// The game's maximize button maximizes on the window's monitor instead of over the whole picture.
    /// </summary>
    private void LayOut()
    {
        float room = Gap * scale, x = room, height = 0f;
        foreach (FloatingWindow w in windows)
        {
            GameWindow window = w.Window;
            // Measured before anything moves: where the picture just drawn has it.
            w.WindowRect = ScreenCutOut.Bounds(Frame(window)) ?? default;
            FollowScaling(w);
            if (window.Maximized)
            {
                window.Maximized = false;
                w.ToggleMaximize();
            }
            float unit = scale * w.Zoom;
            if (Math.Abs(window.X - x / unit) > 0.5f) window.X = x / unit;
            if (Math.Abs(window.Y - room / unit) > 0.5f) window.Y = room / unit;
            if (!w.Placed && w.WindowRect.width > 0f)
            {
                // A remembered place may not fit the window's size or today's monitors: it opens fully on one.
                w.Place = DesktopSnap.Keep(w.Place, w.WindowRect.size);
                w.Placed = true;
            }
            float slot = Mathf.Ceil(Mathf.Max(w.WindowRect.width, window.ActualWidth * unit) / SlotStep) * SlotStep;
            w.Slot = w.Resizing ? Mathf.Max(w.Slot, slot) : slot;
            x += w.Slot + room;
            height = Mathf.Max(height, w.WindowRect.height);
        }
        Grow(Mathf.CeilToInt(x), Mathf.CeilToInt(height + 2f * room));
    }

    /// <summary>
    /// A window on a monitor with other Windows scaling (125 % beside 100 %) is drawn that much bigger, so it keeps its
    /// size to the eye when it crosses over, as Windows' own windows do.
    /// </summary>
    private void FollowScaling(FloatingWindow w)
    {
        if (w.WindowRect.width <= 0f || items == null)
            return;
        Vector2Int centre = w.ToDesktop(w.WindowRect.center);
        float zoom = Win32Window.DpiAt(new Native.POINT { X = centre.x, Y = centre.y }) / baseDpi;
        if (Mathf.Abs(zoom - w.Zoom) < 0.01f)
            return;
        if (!(items.ItemContainerGenerator.ContainerFromItem(PopOutScreen.Instance?.ItemOf(w.Window) ?? w.Window.DataContext) is FrameworkElement container))
            return;
        container.LayoutTransform = Mathf.Abs(zoom - 1f) < 0.01f ? null : new ScaleTransform(zoom, zoom);
        w.Zoom = zoom;
        w.Dirty = true;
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
        grownFrame = Time.frameCount;
        root.InvalidateVisual();                  // drawn again even when nothing in it changes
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

    /// <summary>
    /// The window with its frame and every open menu or tooltip of its own; one of unknown owner (the unit menu opens
    /// at the mouse) goes with the window nearest to it.
    /// </summary>
    private UnityEngine.Rect Union(FloatingWindow w, List<ScreenCutOut.Overlay> overlays)
    {
        w.MenuShown = false;
        UnityEngine.Rect r = w.WindowRect;
        if (r.width <= 0f || r.height <= 0f)
            return default;
        foreach (ScreenCutOut.Overlay overlay in overlays)
        {
            UnityEngine.Rect o = overlay.Box;
            if (overlay.Owner != null ? !ReferenceEquals(overlay.Owner, w.Window) : Nearest(o) != w)
                continue;
            w.MenuShown |= overlay.Menu;
            r = UnityEngine.Rect.MinMaxRect(Mathf.Min(r.xMin, o.xMin), Mathf.Min(r.yMin, o.yMin), Mathf.Max(r.xMax, o.xMax), Mathf.Max(r.yMax, o.yMax));
        }
        int x0 = Mathf.Max(0, Mathf.FloorToInt(r.xMin)), y0 = Mathf.Max(0, Mathf.FloorToInt(r.yMin));
        int x1 = Mathf.Min(Texture.width, Mathf.CeilToInt(r.xMax)), y1 = Mathf.Min(Texture.height, Mathf.CeilToInt(r.yMax));
        return x1 > x0 && y1 > y0 ? new UnityEngine.Rect(x0, y0, x1 - x0, y1 - y0) : default;
    }

    private FloatingWindow Nearest(UnityEngine.Rect o)
    {
        FloatingWindow best = null;
        float far = float.MaxValue;
        foreach (FloatingWindow w in windows)
        {
            float d = Mathf.Abs(Mathf.Clamp(o.center.x, w.WindowRect.xMin, w.WindowRect.xMax) - o.center.x);
            if (d < far)
            {
                far = d;
                best = w;
            }
        }
        return best;
    }

    private void Read(FloatingWindow w)
    {
        UnityEngine.Rect r = w.Shown;
        if (r.width <= 0f || r.height <= 0f)
        {
            w.Hide();
            w.Dirty = false;
            return;
        }
        w.Dirty = false;
        w.ReadbacksPending++;
        int width = (int)r.width, height = (int)r.height;
        // Unity reads textures bottom row first.
        int y = Texture.height - (int)r.yMax;
        Func<Vector2Int> place = w.PlaceOf(r);
        AsyncGPUReadback.Request(Texture, 0, (int)r.xMin, width, y, height, 0, 1, UnityEngine.TextureFormat.BGRA32,
            request => Arrived(w, request, r, place));
    }

    /// <summary>
    /// The window's own box (its resize frame is fully transparent) gets alpha 1 where it has none: invisible, but
    /// Windows hands a layered window only the clicks on pixels that are not fully transparent.
    /// </summary>
    private static void Solidify(byte[] pixels, int width, int height, FloatingWindow w, UnityEngine.Rect shown)
    {
        RectInt window = Inside(w.WindowRect, shown, width, height);
        // The World View comes every frame and is nearly all 3D picture: that part is skipped while it is opaque.
        RectInt world = Inside(w.WorldRect, shown, width, height);
        if (!Opaque(pixels, width, height, world))
            world = default;
        for (int y = window.yMin; y < window.yMax; y++)
        {
            bool skip = y >= world.yMin && y < world.yMax;
            SolidifyRow(pixels, width, height, y, window.xMin, skip ? world.xMin : window.xMax);
            if (skip)
                SolidifyRow(pixels, width, height, y, world.xMax, window.xMax);
        }
    }

    private static void SolidifyRow(byte[] pixels, int width, int height, int y, int x0, int x1)
    {
        int row = (height - 1 - y) * width * 4;       // rows come bottom first
        for (int a = row + x0 * 4 + 3; a < row + x1 * 4; a += 4)
        {
            if (pixels[a] == 0)
                pixels[a] = 1;
        }
    }

    private static bool Opaque(byte[] pixels, int width, int height, RectInt part)
    {
        for (int y = part.yMin; y < part.yMax; y += OpaqueCheckStep)
        {
            for (int x = part.xMin; x < part.xMax; x += OpaqueCheckStep)
            {
                if (pixels[((height - 1 - y) * width + x) * 4 + 3] == 0)
                    return false;
            }
        }
        return true;
    }

    /// <summary>A rectangle of the picture in the pixels of the part read back.</summary>
    private static RectInt Inside(UnityEngine.Rect r, UnityEngine.Rect shown, int width, int height)
    {
        int x0 = Mathf.Clamp(Mathf.FloorToInt(r.xMin - shown.xMin), 0, width), x1 = Mathf.Clamp(Mathf.CeilToInt(r.xMax - shown.xMin), x0, width);
        int y0 = Mathf.Clamp(Mathf.FloorToInt(r.yMin - shown.yMin), 0, height), y1 = Mathf.Clamp(Mathf.CeilToInt(r.yMax - shown.yMin), y0, height);
        return new RectInt(x0, y0, x1 - x0, y1 - y0);
    }

    private void Arrived(FloatingWindow w, AsyncGPUReadbackRequest request, UnityEngine.Rect r, Func<Vector2Int> place)
    {
        w.ReadbacksPending--;
        w.Dirty |= request.hasError;              // the picture was replaced meanwhile
        if (!w.Alive || request.hasError || hidden)
            return;
        int width = (int)r.width, height = (int)r.height;
        // One buffer per window, kept while its size stays: the World View arrives every frame.
        Unity.Collections.NativeArray<byte> data = request.GetData<byte>();
        if (data.Length < width * height * 4)
            return;
        if (w.Pixels == null || w.Pixels.Length != data.Length)
            w.Pixels = new byte[data.Length];
        data.CopyTo(w.Pixels);
        Solidify(w.Pixels, width, height, w, r);
        byte alpha = glass ? (byte)Mathf.RoundToInt(Mathf.Clamp01(Settings.GlassOpacity.Value) * 255f) : (byte)255;
        w.Present(r, place(), alpha);
    }
}
