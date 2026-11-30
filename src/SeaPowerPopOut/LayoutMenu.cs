using System;
using Noesis;
using SeaPowerPopOut.SmartWindows;
using GameWindow = SeapowerUI.Window;

namespace SeaPowerPopOut;

using static PopupFrame;

/// <summary>
/// The "Layouts" entry in a popped-out window's title bar menu: three slots, each a saved set of popped-out windows with
/// their places and sizes (e.g. one for anti-submarine work, one for air operations). Save keeps what is out now; Load
/// brings exactly that set out and puts each window where it was.
/// </summary>
internal static class LayoutMenu
{
    // Three stacked panes.
    private const string Icon = "M1,1 H11 V4 H1 Z M1,6 H11 V8 H1 Z M1,10 H11 V11 H1 Z";

    public static void AddButton(GameWindow window, Action<int> load, Action<int> save, Func<int, bool> stored)
    {
        Loc.Reload();
        TitleMenu.Set(window, "layouts", 2, Loc.Get("layouts_tip"), Icon, anchor => Open(anchor, load, save, stored));
    }

    private static void Open(UIElement anchor, Action<int> load, Action<int> save, Func<int, bool> stored)
    {
        Border frame = Frame(10f, 200f);
        var popup = new Popup { Child = frame, PlacementTarget = anchor, Placement = PlacementMode.Bottom, StaysOpen = false };
        frame.Tag = popup;                                  // the Back row finds the popup to close here
        Build(frame, popup, load, save, stored);
        Show(popup, anchor);
    }

    private static void Build(Border frame, Popup popup, Action<int> load, Action<int> save, Func<int, bool> stored)
    {
        var body = new StackPanel();
        body.Children.Add(TitleMenu.BackRow(frame));
        body.Children.Add(Text(Loc.Get("layouts_title"), bold: true));
        for (int i = 0; i < Settings.LayoutSlots.Length; i++)
        {
            int slot = i;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0f, 3f, 0f, 1f) };
            TextBlock name = Text(string.Format(Loc.Get("layout_n"), slot + 1));
            name.Width = 80f;
            row.Children.Add(name);
            Button loadButton = Plain(Loc.Get("layout_load"), 0f);
            loadButton.IsEnabled = stored(slot);
            loadButton.Margin = new Thickness(0f, 0f, 4f, 0f);
            loadButton.Click += (s, e) => { popup.IsOpen = false; load(slot); };
            row.Children.Add(loadButton);
            Button saveButton = Plain(Loc.Get("layout_save"), 0f);
            saveButton.Click += (s, e) => { save(slot); Build(frame, popup, load, save, stored); };
            row.Children.Add(saveButton);
            body.Children.Add(row);
        }
        frame.Child = body;
    }
}
