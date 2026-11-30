using System;
using System.Collections.Generic;
using System.Linq;
using SeaPowerPopOut.SmartWindows;

namespace SeaPowerPopOut;

/// <summary>
/// Which kinds of window pop out, their size, and where each sits on the desktop. Keyed by the window content's view
/// model type ("FormationManagerViewModel"), so every sensor window or every unit status window shares one entry. The
/// places use the same store and text as the main screen's remembered layouts (<see cref="SavedLayouts"/>).
/// Kept in memory and written to the config at most every few seconds - a window drag changes it every frame; a hand
/// edit of the config while the game runs is overwritten by the next change.
/// </summary>
internal static class Layout
{
    private static readonly HashSet<string> Popped = new HashSet<string>();
    private static SavedLayouts placements = new SavedLayouts();
    private static SavedLayouts screenPlaces = new SavedLayouts();
    private static bool poppedChanged;

    public static void Load()
    {
        Popped.Clear();
        foreach (string name in Settings.PoppedWindows.Value.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            Popped.Add(name.Trim());
        placements = SavedLayouts.Parse(Settings.WindowPlacement.Value);
        screenPlaces = SavedLayouts.Parse(Settings.ScreenPlaces.Value);
        poppedChanged = false;
    }

    public static bool IsPopped(string kind) => Popped.Contains(kind);

    public static void SetPopped(string kind, bool popped)
    {
        if (popped ? Popped.Add(kind) : Popped.Remove(kind))
            poppedChanged = true;
    }

    /// <summary>NaN width / height = the window sizes itself.</summary>
    public static bool TryGetPlacement(string kind, out SavedLayout placement) => placements.TryGet(kind, out placement);

    public static void SetPlacement(string kind, SavedLayout placement) => placements.Set(kind, placement);

    /// <summary>Where the window sits on the desktop (pixels), once it was moved there.</summary>
    public static bool TryGetScreenPlace(string kind, out int x, out int y)
    {
        x = y = 0;
        if (!screenPlaces.TryGet(kind, out SavedLayout p) || float.IsNaN(p.X) || float.IsNaN(p.Y))
            return false;
        x = (int)p.X;
        y = (int)p.Y;
        return true;
    }

    public static void SetScreenPlace(string kind, int x, int y) =>
        screenPlaces.Set(kind, new SavedLayout { X = x, Y = y, W = float.NaN, H = float.NaN });

    /// <summary>Writes the config file if anything changed since the last save.</summary>
    public static void Save()
    {
        if (!poppedChanged && !placements.Dirty && !screenPlaces.Dirty)
            return;
        poppedChanged = false;
        placements.MarkSaved();
        screenPlaces.MarkSaved();
        Settings.ScreenPlaces.Value = screenPlaces.Serialize();
        Settings.PoppedWindows.Value = string.Join(",", Popped.OrderBy(k => k));
        Settings.WindowPlacement.Value = placements.Serialize();
        Rig.Log.Debug($"layout saved: popped [{Settings.PoppedWindows.Value}]");
    }
}
