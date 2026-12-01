using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Noesis;
using SeaPowerPopOut.SmartWindows;
using GameWindow = SeapowerUI.Window;

namespace SeaPowerPopOut;

/// <summary>What the pop-out screen offers beyond the pop-out button: hotkeys, dragging a window out, saved layouts.</summary>
internal sealed partial class PopOutScreen
{
    private static readonly ConditionalWeakTable<GameWindow, object> DragOutHooked = new ConditionalWeakTable<GameWindow, object>();

    // A pane with a glint, an eye, a window with its title bar.
    private const string GlassIcon = "M1,1 H11 V11 H1 Z M3,8 L8,3 M6,9 L9,6";
    private const string HideIcon = "M1,6 C3,2 9,2 11,6 C9,10 3,10 1,6 Z M5,6 A1,1 0 1 1 7,6 A1,1 0 1 1 5,6 Z";
    private const string MaxIcon = "M1,1 H11 V11 H1 Z M1,3.5 H11";

    /// <summary>
    /// Every key and gesture also has a button (his rule): glass mode and hide / show in every window's title bar menu
    /// (a window on the main screen brings hidden ones back), maximize in a popped-out window's.
    /// </summary>
    private void AddEntries(GameWindow window, bool popped)
    {
        SmartWindows.TitleMenu.Set(window, "glass", 3, $"{Loc.Get("glass_tip")} ({KeyText(Settings.GlassKey.Value)})", GlassIcon,
            anchor => board?.ToggleGlass());
        SmartWindows.TitleMenu.Set(window, "hide", 4, $"{Loc.Get("hide_tip")} ({KeyText(Settings.HideKey.Value)})", HideIcon,
            anchor => board?.ToggleHidden());
        if (popped)
            SmartWindows.TitleMenu.Set(window, "maximize", 1, Loc.Get("maximize_tip"), MaxIcon, anchor => board?.ToggleMaximize(window));
    }

    /// <summary>A key as players write it: Ctrl+Shift+G.</summary>
    internal static string KeyText(BepInEx.Configuration.KeyboardShortcut key)
    {
        if (key.MainKey == UnityEngine.KeyCode.None)
            return "no key";
        string[] order = { "Ctrl", "Shift", "Alt" };
        var parts = key.Modifiers.Select(m => m.ToString().Replace("Left", "").Replace("Right", "").Replace("Control", "Ctrl"))
            .OrderBy(m => Array.IndexOf(order, m) < 0 ? 9 : Array.IndexOf(order, m)).ToList();
        parts.Add(key.MainKey.ToString().Replace("Alpha", ""));
        return string.Join("+", parts);
    }

    /// <summary>Once a frame: the hide / show and glass mode keys.</summary>
    private void CheckHotkeys()
    {
        if (board == null)
            return;
        if (Settings.HideKey.Value.IsDown())
            board.ToggleHidden();
        if (Settings.GlassKey.Value.IsDown())
            board.ToggleGlass();
    }

    /// <summary>The game lost the focus to one of our windows (a text field there is typed into): its view stays active.</summary>
    internal void KeepTyping(NoesisView view)
    {
        if (board != null && ReferenceEquals(view, board.View) && board.HasKeyboard())
            board.ActivateView();
    }

    /// <summary>A window on the main screen pops out when its title bar is dragged out of the game's window.</summary>
    private void HookDragOut(GameWindow window)
    {
        Thumb thumb = window.HeaderThumb;
        if (thumb == null || DragOutHooked.TryGetValue(window, out _))
            return;
        DragOutHooked.Add(window, new object());
        thumb.DragDelta += (sender, args) => DraggedOut(window, thumb);
    }

    private void DraggedOut(GameWindow window, Thumb thumb)
    {
        if (!Settings.DragOut.Value || !OnMainScreen(window))
            return;
        Native.POINT c = Win32Window.Cursor();
        Native.RECT game = Win32Window.GameWindowRect();
        if (c.X >= game.Left && c.X < game.Right && c.Y >= game.Top && c.Y < game.Bottom)
            return;
        object content = window.DataContext;
        string kind = Kind(content);
        if (content == null || StayHome.Contains(kind))
            return;
        thumb.CancelDrag();
        // The title bar lands under the pointer; the drag goes on in the window's own window once it is there.
        Layout.SetScreenPlace(kind, c.X - TitleGrab, c.Y - TitleGrab / 4);
        FloatingBoard.DragOnArrival = kind;
        deferred.Enqueue(() => Move(content, toPopOut: true, remember: true));
    }

    private const int TitleGrab = 60;

    private readonly List<(Popup popup, UIElement anchor, int tries)> folding = new List<(Popup, UIElement, int)>();
    private const int FoldTries = 10;              // frames to wait for a new menu's first layout

    /// <summary>
    /// A menu of ours on a popped-out window that would reach past its monitor's right edge opens to the left instead,
    /// its right edge under the button's: half of it on the next monitor was hard to read and to hit.
    /// </summary>
    private void FoldAtEdges()
    {
        for (int i = folding.Count - 1; i >= 0; i--)
        {
            (Popup popup, UIElement anchor, int tries) = folding[i];
            bool laidOut = popup.Child is FrameworkElement child && child.ActualWidth > 0f;
            if (!popup.IsOpen || board == null || laidOut || tries <= 0)
                folding.RemoveAt(i);
            else
                folding[i] = (popup, anchor, tries - 1);
            if (popup.IsOpen && board != null && laidOut)
                Fold(popup, anchor);
        }
    }

    private void Fold(Popup popup, UIElement anchor)
    {
        var child = (FrameworkElement)popup.Child;
        FloatingWindow w = board.Find(ScreenCutOut.Owner(anchor));
        UnityEngine.Rect? box = ScreenCutOut.Bounds(child), mark = ScreenCutOut.Bounds(anchor as FrameworkElement);
        if (w == null || !box.HasValue || !mark.HasValue || box.Value.xMax <= mark.Value.xMax)
            return;
        UnityEngine.Vector2Int markAt = w.ToDesktop(mark.Value.center);
        Native.RECT area = Win32Window.WorkAreaAt(new Native.POINT { X = markAt.x, Y = markAt.y });
        if (w.ToDesktop(new UnityEngine.Vector2(box.Value.xMax, box.Value.yMin)).x <= area.Right)
            return;
        float perUnit = box.Value.width / child.ActualWidth;   // picture pixels per layout unit
        popup.HorizontalOffset -= (box.Value.xMax - mark.Value.xMax) / perUnit;
    }             // pixels from the window's top left corner to where it hangs on the pointer

    private bool HasLayout(int slot) => !string.IsNullOrEmpty(Settings.LayoutSlots[slot].Value);

    /// <summary>Saves what is popped out now: each window's place on the desktop and its size.</summary>
    private void SaveLayout(int slot)
    {
        if (board == null)
            return;
        var set = new SavedLayouts();
        foreach (FloatingWindow w in board.Windows)
            set.Set(w.Kind, new SavedLayout { X = w.Place.x, Y = w.Place.y, W = w.Window.Width, H = w.Window.Height });
        Settings.LayoutSlots[slot].Value = set.Serialize();
        Rig.Log.Info($"Layout {slot + 1} saved: {string.Join(", ", board.Windows.Select(w => w.Kind))}");
    }

    /// <summary>
    /// Brings exactly the saved set out: windows of it that are open on the main screen pop out, popped-out ones not in
    /// it go back, and each window of it takes its saved place and size (now, or when it next opens).
    /// </summary>
    private void LoadLayout(int slot)
    {
        SavedLayouts set = SavedLayouts.Parse(Settings.LayoutSlots[slot].Value);
        foreach (string kind in set.Keys)
        {
            set.TryGet(kind, out SavedLayout p);
            Layout.SetScreenPlace(kind, (int)p.X, (int)p.Y);
            Layout.SetPlacement(kind, new SavedLayout { X = float.NaN, Y = float.NaN, W = p.W, H = p.H });
            Layout.SetPopped(kind, true);
        }
        var back = host?.Windows.Cast<object>().Where(c => !set.Keys.Contains(Kind(c))).ToList() ?? new List<object>();
        var outNow = MainHost?.Windows.Cast<object>().Where(c => set.Keys.Contains(Kind(c)) && !StayHome.Contains(Kind(c))).ToList() ?? new List<object>();
        foreach (object content in back)
            deferred.Enqueue(() => Move(content, toPopOut: false, remember: true));
        foreach (object content in outNow)
            deferred.Enqueue(() => Move(content, toPopOut: true, remember: true));
        board?.Arrange(set);
        Rig.Log.Info($"Layout {slot + 1} loaded: {string.Join(", ", set.Keys)}");
    }
}
