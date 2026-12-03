using BepInEx.Configuration;
using UnityEngine;

namespace SeaPowerPopOut;

/// <summary>
/// BepInEx config at <c>BepInEx/config/dev.sewerlabs.seapowerpopout.cfg</c>. Sections are numbered so they sort in
/// the order a player would look for them. Section 3 is written by the mod itself (which windows are popped out and
/// where they sit); editing it by hand works too.
/// </summary>
internal static class Settings
{
    public static ConfigEntry<float> Monitor;           // whole numbers; float so the Options tab can show a slider
    public static ConfigEntry<float> Scale;
    public static ConfigEntry<bool> UnlimitedSize;
    public static ConfigEntry<bool> OnTop;
    public static ConfigEntry<bool> Snap;
    public static ConfigEntry<float> RefreshRate;       // whole numbers, as Monitor
    public static ConfigEntry<float> WorldViewRate;     // whole numbers, as Monitor
    public static ConfigEntry<bool> DragOut;
    public static ConfigEntry<KeyboardShortcut> HideKey;
    public static ConfigEntry<KeyboardShortcut> GlassKey;
    public static ConfigEntry<float> GlassOpacity;
    public static readonly ConfigEntry<string>[] LayoutSlots = new ConfigEntry<string>[3];

    public static ConfigEntry<string> PoppedWindows;
    public static ConfigEntry<string> WindowPlacement;
    public static ConfigEntry<string> ScreenPlaces;

    public static ConfigEntry<bool> WideCorners;

    /// <summary>Binds the entries after Rig.Settings has opened the file and bound "1. General".</summary>
    public static void Bind(ConfigFile file)
    {
        Monitor = file.Bind("2. Pop-out screen", "Monitor", 0f,
            new ConfigDescription("Monitor a popped-out window first opens on (after that it stays where you put it). " +
                                  "0 = automatic: the first monitor the game doesn't use, else the game's. 1 = the game's " +
                                  "monitor, 2 = the next one, 3 the one after, in Windows' order.",
                                  new AcceptableValueRange<float>(0f, 8f)));
        Scale = file.Bind("2. Pop-out screen", "UI scale", 1.0f,
            new ConfigDescription("Size of the popped-out windows relative to the game's own UI scale (which already " +
                                  "adapts to the size of the monitor they first open on).",
                                  new AcceptableValueRange<float>(0.5f, 3f)));
        UnlimitedSize = file.Bind("2. Pop-out screen", "Unlimited window size", true,
            "A popped-out window can be resized beyond the game's maximum size.");
        OnTop = file.Bind("2. Pop-out screen", "Always on top", true,
            "While you're in the game, the popped-out windows stay above other programs. " +
            "Switch to another program and they become normal windows again.");
        Snap = file.Bind("2. Pop-out screen", "Snap windows", true,
            "Dragged popped-out windows snap to each other's edges and to the monitor's edges. Hold Shift to move freely.");
        RefreshRate = file.Bind("2. Pop-out screen", "Refresh rate", 15f,
            new ConfigDescription("How often a popped-out window shows what the game drew new, per second. Moving and " +
                                  "resizing stay smooth at any rate; higher costs a little more frame time.",
                                  new AcceptableValueRange<float>(5f, 60f)));
        WorldViewRate = file.Bind("2. Pop-out screen", "World View rate", 30f,
            new ConfigDescription("How often the popped-out World View (the 3D picture) shows a new frame, per second. " +
                                  "Higher is smoother and costs more frame time.",
                                  new AcceptableValueRange<float>(5f, 60f)));
        DragOut = file.Bind("2. Pop-out screen", "Drag out to pop", true,
            "Drag a window by its title bar out of the game's window (onto another monitor) and it pops out there.");
        HideKey = file.Bind("2. Pop-out screen", "Hide or show key", new KeyboardShortcut(KeyCode.P, KeyCode.LeftControl, KeyCode.LeftShift),
            "Hides every popped-out window, and shows them again.");
        GlassKey = file.Bind("2. Pop-out screen", "Glass mode key", new KeyboardShortcut(KeyCode.G, KeyCode.LeftControl, KeyCode.LeftShift),
            "Glass mode: the popped-out windows turn see-through and every click goes through them to the game. Again to end it.");
        GlassOpacity = file.Bind("2. Pop-out screen", "Glass opacity", 0.6f,
            new ConfigDescription("How solid the windows are in glass mode (1 = fully).", new AcceptableValueRange<float>(0.1f, 1f)));

        PoppedWindows = file.Bind("3. Remembered layout", "Popped-out windows", "",
            "Windows that open on the pop-out screen (written by the mod when you use the pop-out button). " +
            "Clear it to bring every window back to the main screen.");
        WindowPlacement = file.Bind("3. Remembered layout", "Window placement", "",
            "Size of each popped-out window: Name=x,y,width,height, x and y unused (written by the mod).");
        ScreenPlaces = file.Bind("3. Remembered layout", "Window places on the desktop", "",
            "Where each popped-out window sits on the desktop, in pixels: Name=x,y (written by the mod).");
        for (int i = 0; i < LayoutSlots.Length; i++)
            LayoutSlots[i] = file.Bind("3. Remembered layout", $"Layout {i + 1}", "",
                "A saved set of popped-out windows (title bar menu > Layouts): Name=x,y,width,height (written by the mod).");

        WideCorners = file.Bind("4. All windows", "Wide resize corners", true,
            "The last bit of every window edge resizes diagonally (both sides at once), not just the tiny square " +
            "outside the corner. On both screens.");
    }
}
