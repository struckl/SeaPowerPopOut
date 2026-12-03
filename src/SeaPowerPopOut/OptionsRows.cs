using System;
using Rats.Rigging;
using SeaPowerPopOut.SmartWindows;

namespace SeaPowerPopOut;

/// <summary>
/// The Pop-Out Windows tab in the game's Options menu (the tab itself: Rig.Options, in R.A.T.S. Rigging): the settings a
/// player looks for, in the game instead of only in the config file. Keys can be changed in the config file only; the
/// tab names them, and every one of them also has a button in the title bar menu.
/// </summary>
internal static class OptionsRows
{
    public static void Fill(OptionsBuilder b)
    {
        b.Note("Changes apply at once and are kept by the mod (Accept and Revert on this page do not affect them).");
        Popped(b);
        Keys(b);
        MainScreen(b);
    }

    private static void Popped(OptionsBuilder b)
    {
        b.Header("Popped-out windows");
        b.Check("Always on top", Settings.OnTop,
            "While you are in the game, the popped-out windows stay above other programs.");
        b.Check("Snap windows", Settings.Snap,
            "Popped-out windows snap to monitor edges and to each other. Hold Shift to move freely.");
        b.Check("Drag out to pop", Settings.DragOut,
            "Drag a window by its title bar out of the game's window and it pops out there.");
        b.Check("Unlimited window size", Settings.UnlimitedSize,
            "A popped-out window can be made bigger than the game allows.");
        b.Slider("Refresh rate", "How often a popped-out window shows new content, per second. Moving stays smooth at any rate.",
            Settings.RefreshRate, 5f, 60f, 1f, v => Math.Round(v) + " / s");
        b.Slider("World View rate", "How often the popped-out World View (3D) shows a new frame, per second. Higher is smoother, costs more frame time.",
            Settings.WorldViewRate, 5f, 60f, 1f, v => Math.Round(v) + " / s");
        b.Slider("Size", "Size of the popped-out windows next to the game's own UI scale.",
            Settings.Scale, 0.5f, 3f, 0.05f, v => Math.Round(v * 100) + "%");
        b.Slider("Glass mode opacity", "How solid the windows are in glass mode.",
            Settings.GlassOpacity, 0.1f, 1f, 0.05f, v => Math.Round(v * 100) + "%");
        b.Slider("First monitor", "Where a window opens the first time; after that it stays where you put it. Auto: the first monitor the game does not use.",
            Settings.Monitor, 0f, 8f, 1f, v => v < 0.5f ? "auto" : Math.Round(v).ToString());
    }

    private static void Keys(OptionsBuilder b)
    {
        b.Header("Keys");
        b.Note($"Glass mode: {PopOutScreen.KeyText(Settings.GlassKey.Value)}. Hide / show all: {PopOutScreen.KeyText(Settings.HideKey.Value)}. " +
            "Both are also in every window's title bar menu. Change the keys in BepInEx/config/" + Plugin.Guid + ".cfg.");
    }

    private static void MainScreen(OptionsBuilder b)
    {
        b.Header("Windows on the main screen");
        b.Check("Wide resize corners", Settings.WideCorners,
            "The last bit of every window edge resizes diagonally, on both screens.");
        b.Check("Remember window places", SmartSettings.RememberWindows,
            "Windows open where you left them, also after a restart. Takes effect at the next start.");
        b.Check("Snap on the main screen", SmartSettings.SnapEnabled,
            "Windows on the main screen snap to the edges and to each other.");
        b.Check("Window clicks", SmartSettings.WindowClicks,
            "A click brings a window to the front; a double-click on its title bar maximizes it. Takes effect at the next start.");
        b.Note("More: title bar menu > Pop-Out Windows settings.");
    }
}
