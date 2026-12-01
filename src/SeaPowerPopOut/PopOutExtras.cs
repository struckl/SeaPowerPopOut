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

    private const int TitleGrab = 60;             // pixels from the window's top left corner to where it hangs on the pointer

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
