using System.Collections.Generic;
using UnityEngine;

namespace SeaPowerPopOut;

/// <summary>
/// Where a floating window may go on the desktop: moved or resized, it snaps to every monitor's edges and to the
/// other popped-out windows (unless Shift is held, or the setting is off) and never hangs out into empty space.
/// </summary>
internal static class DesktopSnap
{
    private const float SnapPixels = 24f;          // desktop pixels

    /// <summary>
    /// A dragged window's place: snapped to every monitor's edges and to the other windows (unless Shift is held), and
    /// never out into empty space. The snap works from where the mouse wants the window, so dragging on past a monitor
    /// edge lets go of it and the window crosses onto the next monitor.
    /// </summary>
    public static Vector2Int Move(IReadOnlyList<FloatingWindow> windows, FloatingWindow moving, Vector2Int wanted, Native.POINT cursor)
    {
        List<Native.RECT> areas = Win32Window.WorkAreas();
        var r = new UnityEngine.Rect(wanted.x, wanted.y, moving.WindowRect.width, moving.WindowRect.height);
        if (Settings.Snap.Value && !Win32Window.ShiftHeld())
            r.position = new Vector2(SnapAxis(windows, r, areas, moving, horizontal: true), SnapAxis(windows, r, areas, moving, horizontal: false));
        if (!Covered(r, areas))
            r.position = Inside(r, Win32Window.WorkAreaAt(cursor));
        return new Vector2Int(Mathf.RoundToInt(r.x), Mathf.RoundToInt(r.y));
    }

    /// <summary>
    /// The window's position on one axis with whichever of its two edges is nearer to a snap target snapped
    /// (<see cref="SnapEdge"/>: monitor edges, other windows' edges).
    /// </summary>
    private static float SnapAxis(IReadOnlyList<FloatingWindow> windows, UnityEngine.Rect r, List<Native.RECT> areas, FloatingWindow moving, bool horizontal)
    {
        float lo = horizontal ? r.xMin : r.yMin, hi = horizontal ? r.xMax : r.yMax;
        float dLo = SnapEdge(windows, lo, r, areas, moving, horizontal) - lo;
        float dHi = SnapEdge(windows, hi, r, areas, moving, horizontal) - hi;
        float d = dLo == 0f ? dHi : dHi == 0f ? dLo : Mathf.Abs(dLo) <= Mathf.Abs(dHi) ? dLo : dHi;
        return lo + d;
    }

    /// <summary>
    /// A resized window's box (desktop pixels): each dragged edge snaps to monitor edges and to the other windows'
    /// edges (unless Shift is held), and never reaches out into empty space.
    /// </summary>
    public static UnityEngine.Rect Resize(IReadOnlyList<FloatingWindow> windows, FloatingWindow moving, UnityEngine.Rect r, int edges, Native.POINT cursor)
    {
        List<Native.RECT> areas = Win32Window.WorkAreas();
        if (Settings.Snap.Value && !Win32Window.ShiftHeld())
        {
            if ((edges & 1) != 0) r.xMin = SnapEdge(windows, r.xMin, r, areas, moving, horizontal: true);
            if ((edges & 2) != 0) r.xMax = SnapEdge(windows, r.xMax, r, areas, moving, horizontal: true);
            if ((edges & 4) != 0) r.yMin = SnapEdge(windows, r.yMin, r, areas, moving, horizontal: false);
            if ((edges & 8) != 0) r.yMax = SnapEdge(windows, r.yMax, r, areas, moving, horizontal: false);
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
    private static float SnapEdge(IReadOnlyList<FloatingWindow> windows, float edge, UnityEngine.Rect r, List<Native.RECT> areas, FloatingWindow moving, bool horizontal)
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

    /// <summary>A window's place, kept off empty space: pushed onto the monitor at its top left corner when it hangs out.</summary>
    public static Vector2Int Keep(Vector2Int place, Vector2 size)
    {
        var r = new UnityEngine.Rect(place.x, place.y, size.x, size.y);
        if (Covered(r, Win32Window.WorkAreas()))
            return place;
        Vector2 p = Inside(r, Win32Window.WorkAreaAt(new Native.POINT { X = place.x, Y = place.y }));
        return new Vector2Int(Mathf.RoundToInt(p.x), Mathf.RoundToInt(p.y));
    }

    /// <summary>The window pushed inside one monitor (its top left corner, when it is bigger than the monitor).</summary>
    private static Vector2 Inside(UnityEngine.Rect r, Native.RECT a) => new Vector2(
        Mathf.Max(a.Left, Mathf.Min(r.x, a.Right - r.width)),
        Mathf.Max(a.Top, Mathf.Min(r.y, a.Bottom - r.height)));
}
