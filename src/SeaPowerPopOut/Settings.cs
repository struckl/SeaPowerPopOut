using BepInEx.Configuration;

namespace SeaPowerPopOut;

/// <summary>
/// BepInEx config at <c>BepInEx/config/dev.sewerlabs.seapowerpopout.cfg</c>. Sections are numbered so they sort in
/// the order a player would look for them. Section 3 is written by the mod itself (which windows are popped out and
/// where they sit); editing it by hand works too.
/// </summary>
internal static class Settings
{
    public static ConfigEntry<int> Monitor;
    public static ConfigEntry<float> Scale;
    public static ConfigEntry<bool> UnlimitedSize;
    public static ConfigEntry<bool> OnTop;
    public static ConfigEntry<bool> Snap;

    public static ConfigEntry<string> PoppedWindows;
    public static ConfigEntry<string> WindowPlacement;
    public static ConfigEntry<string> ScreenPlaces;

    public static ConfigEntry<bool> WideCorners;

    /// <summary>Binds the entries after Rig.Settings has opened the file and bound "1. General".</summary>
    public static void Bind(ConfigFile file)
    {
        Monitor = file.Bind("2. Pop-out screen", "Monitor", 0,
            new ConfigDescription("Monitor a popped-out window first opens on (after that it stays where you put it). " +
                                  "0 = automatic: the first monitor the game doesn't use, else the game's. 1 = the game's " +
                                  "monitor, 2 = the next one, 3 the one after, in Windows' order.",
                                  new AcceptableValueRange<int>(0, 8)));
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

        PoppedWindows = file.Bind("3. Remembered layout", "Popped-out windows", "",
            "Windows that open on the pop-out screen (written by the mod when you use the pop-out button). " +
            "Clear it to bring every window back to the main screen.");
        WindowPlacement = file.Bind("3. Remembered layout", "Window placement", "",
            "Size of each popped-out window: Name=x,y,width,height, x and y unused (written by the mod).");
        ScreenPlaces = file.Bind("3. Remembered layout", "Window places on the desktop", "",
            "Where each popped-out window sits on the desktop, in pixels: Name=x,y (written by the mod).");

        WideCorners = file.Bind("4. All windows", "Wide resize corners", true,
            "The last bit of every window edge resizes diagonally (both sides at once), not just the tiny square " +
            "outside the corner. On both screens.");
    }
}
