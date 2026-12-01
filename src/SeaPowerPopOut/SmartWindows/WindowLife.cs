using System.Runtime.CompilerServices;
using Noesis;
using UnityEngine.SceneManagement;
using GameWindow = SeapowerUI.Window;

namespace SeaPowerPopOut.SmartWindows;

/// <summary>
/// Whether a game window the features keep is still alive, answered from managed state only. Asking the window itself
/// (IsLoaded, IsVisible, its parent) reads its native Noesis element; once the scene's Noesis view is torn down that
/// element is gone while the managed object lives on, and the read crashes the game in Noesis.dll (hub groups 46 and 50,
/// Pop-Out 1.4.1 to 2.0.1). So the features ask here first: a window counts as gone after its Unloaded event and after
/// any scene unload since it was seen, and only a live window is touched.
/// </summary>
internal static class WindowLife
{
    private sealed class Mark
    {
        public bool Unloaded;
        public int Scene;
    }

    private static readonly ConditionalWeakTable<GameWindow, Mark> Marks = new ConditionalWeakTable<GameWindow, Mark>();
    private static int scene;
    private static bool hooked;

    /// <summary>Every window the features hear about passes here first.</summary>
    public static void Watch(GameWindow window)
    {
        if (!hooked)
        {
            hooked = true;
            // a scene unload tears down its Noesis view without an Unloaded event on each window
            SceneManager.sceneUnloaded += _ => scene++;
        }
        if (Marks.TryGetValue(window, out Mark mark))
        {
            mark.Unloaded = false;      // the same window loaded again (popped out or back)
            mark.Scene = scene;
            return;
        }
        Marks.Add(window, new Mark { Scene = scene });
        window.Loaded += OnLoaded;
        window.Unloaded += OnUnloaded;
    }

    /// <summary>The window behind a kept reference, only while it is alive.</summary>
    public static bool Alive(System.WeakReference<GameWindow> reference, out GameWindow window) =>
        reference.TryGetTarget(out window) && Alive(window);

    public static bool Alive(GameWindow window) =>
        window != null && Marks.TryGetValue(window, out Mark mark) && !mark.Unloaded && mark.Scene == scene;

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is GameWindow window && Marks.TryGetValue(window, out Mark mark))
        {
            mark.Unloaded = false;
            mark.Scene = scene;
        }
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is GameWindow window && Marks.TryGetValue(window, out Mark mark))
            mark.Unloaded = true;
    }
}
