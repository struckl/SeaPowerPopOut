using System;
using System.Collections.Generic;
using UnityEngine;
using GameWindow = SeapowerUI.Window;

namespace SeaPowerPopOut.SmartWindows;

/// <summary>
/// Remembers the position and size of the windows named in the settings and puts them back when they open again.
/// Several windows of one kind open shifted, so they don't cover each other. Windows on the pop-out screen are
/// left to <see cref="Layout"/>.
/// </summary>
internal static class WindowMemory
{
    public static readonly Feature Feature = new Feature
    {
        Switch = () => SmartSettings.RememberWindows.Value,
        Start = Start,
        WindowLoaded = WindowLoaded,
        Update = SaveWhenDue,
        Save = Save,
    };

    private const float SaveDelay = 1f;

    private static PatternList patterns;      // which windows are "remembered": the look reads it too, so it does not wait for Start
    private static SavedLayouts layouts;
    private static readonly List<Entry> Open = new List<Entry>();
    private static float dirtySince = -1f;

    private sealed class Entry
    {
        public WeakReference<GameWindow> Window;
        public string Pattern;
    }

    public static bool Active => layouts != null;

    private static PatternList Patterns => patterns ?? (patterns = new PatternList(SmartSettings.WindowPatterns.Value));

    /// <summary>The remembered-window pattern of a window (the key of its layout and look), or null.</summary>
    public static string PatternOf(GameWindow window) => Patterns.Match(WindowNames.Of(window));

    private static void Start()
    {
        layouts = SavedLayouts.Parse(SmartSettings.Layouts.Value);
    }

    private static void WindowLoaded(GameWindow window)
    {
        string[] names = WindowNames.Of(window);
        string pattern = Patterns.Match(names);
        Rig.Log.Debug($"window loaded: {string.Join(" / ", names)} -> {pattern ?? "not remembered"}");
        if (pattern == null)
            return;

        int alreadyOpen = CountOpen(pattern);
        Open.Add(new Entry { Window = new WeakReference<GameWindow>(window), Pattern = pattern });

        // Only the first window of a pattern keeps the saved layout; the shifted ones must not overwrite it.
        bool primary = alreadyOpen == 0;
        if (layouts.TryGet(pattern, out SavedLayout saved) && !FullscreenMap(window))
            Apply(window, saved, alreadyOpen);

        // The map on the whole screen is the game's own mode, not a size the player chose: it is never remembered.
        window.PositionChanged += (s, e) => { if (primary && !FullscreenMap(window)) Remember(window, pattern); };
        window.SizeChanged += (s, e) => { if (primary && !FullscreenMap(window)) Remember(window, pattern); };
        window.WindowMaximized += (s, e) => { if (primary && !FullscreenMap(window)) RememberMaximized(pattern, true); };
        window.WindowUnmaximized += (s, e) => { if (primary && !FullscreenMap(window)) RememberMaximized(pattern, false); };
    }

    /// <summary>Writes the layouts to the config a moment after the last change.</summary>
    private static void SaveWhenDue()
    {
        if (dirtySince >= 0f && Time.unscaledTime - dirtySince >= SaveDelay)
            Save();
    }

    private static void Save()
    {
        if (!layouts.Dirty)
        {
            dirtySince = -1f;
            SmartSettings.Flush(now: true);
            return;
        }
        SmartSettings.Layouts.Value = layouts.Serialize();
        layouts.MarkSaved();
        dirtySince = -1f;
        SmartSettings.Flush(now: true);
        Rig.Log.Debug("smart windows: layouts saved");
    }

    /// <summary>The remembered layouts as they are now (a copy, for a desktop snapshot).</summary>
    public static SavedLayouts SnapshotLayouts() => SavedLayouts.Parse(layouts == null ? "" : layouts.Serialize());

    /// <summary>Makes the given layouts the remembered ones and moves the open windows there (desktop switch).</summary>
    public static void ApplyLayouts(SavedLayouts incoming)
    {
        if (!Active)
            return;
        foreach (KeyValuePair<string, SavedLayout> entry in incoming.All)
            layouts.Set(entry.Key, entry.Value);
        if (layouts.Dirty && dirtySince < 0f)
            dirtySince = Time.unscaledTime;

        var done = new HashSet<string>();
        foreach (Entry open in Open)
        {
            if (!WindowLife.Alive(open.Window, out GameWindow window) || FullscreenMap(window)
                || !done.Add(open.Pattern))
                continue;
            if (!layouts.TryGet(open.Pattern, out SavedLayout saved))
                continue;
            if (!saved.Maximized && window.Maximized)
                window.Maximized = false;
            Apply(window, saved, 0);
        }
    }

    private static void Apply(GameWindow window, SavedLayout saved, int alreadyOpen)
    {
        WinRect screen = HostArea.Of(window);
        // A size saved at a wider resolution would leave the window's right end and its buttons off a narrower screen.
        saved.W = FitTo(saved.W, screen.W);
        saved.H = FitTo(saved.H, screen.H);
        var target = new WinRect(saved.X, saved.Y,
            float.IsNaN(saved.W) ? window.ActualWidth : saved.W, float.IsNaN(saved.H) ? window.ActualHeight : saved.H);

        // Configs written before 2.1.0 can still hold the place the game parks a closing window at: the window then opens
        // where the game puts it, with its remembered size.
        if (WindowGeometry.Parked(target))
            Rig.Log.Debug($"smart windows: saved place of {window.Name} is off the screen ({saved.X:0},{saved.Y:0}), not used");
        else
            ApplyPlace(window, target, alreadyOpen, screen);

        if (!float.IsNaN(saved.W)) window.Width = saved.W;
        if (!float.IsNaN(saved.H)) window.Height = saved.H;
        if (saved.Maximized && alreadyOpen == 0 && window.CanResize)
            window.Maximized = true;
    }

    private static float FitTo(float size, float available) => size > available ? available : size;

    private static void ApplyPlace(GameWindow window, WinRect target, int alreadyOpen, WinRect screen)
    {
        // The map and World View windows are anchored to the bottom / right of their (taller than the screen) container.
        // The game applies that anchor in the window's Loaded handler, right AFTER this hook ran (Window.OnInitialized is
        // the first Loaded handler), and takes the position it finds then - ours - as the "gap" to the container's edge:
        // the remembered place was turned into "container height - window height - place", usually below the screen, and
        // remembered again. A window the game rebuilds (the World View when the map goes fullscreen <-> windowed) was
        // gone after that. The remembered place is absolute, so the anchor must not act on it.
        bool bottom = window.AnchorBottom, right = window.AnchorRight;
        if (HostArea.ReleaseAnchors(window))
            Rig.Log.Debug($"smart windows: anchors of {window.Name} released (bottom {bottom}, right {right})");
        float minVisible = SmartSettings.AllowDragOutside.Value ? SmartSettings.MinVisiblePixels.Value : target.W;
        target = WindowGeometry.Cascade(target, alreadyOpen, SmartSettings.CascadeOffset.Value, screen, minVisible, HostArea.TitleBarReach);

        if (!float.IsNaN(target.X)) window.X = target.X;
        if (!float.IsNaN(target.Y)) window.Y = target.Y;
    }

    private static void RememberMaximized(string pattern, bool maximized)
    {
        layouts.SetMaximized(pattern, maximized);
        if (layouts.Dirty && dirtySince < 0f)
            dirtySince = Time.unscaledTime;
    }

    private const float MinRememberedSize = 40f;

    private static bool FullscreenMap(GameWindow window) => GameWindows.MapOf(window)?.IsFullscreen == true;

    private static void Remember(GameWindow window, string pattern)
    {
        if (window.Maximized)
            return;
        // A window that is being built or hidden reports no size: that is not a layout.
        if ((!float.IsNaN(window.Width) && window.Width < MinRememberedSize)
            || (!float.IsNaN(window.Height) && window.Height < MinRememberedSize))
            return;
        // The place the game parks a closing window at is not a layout.
        float w = float.IsNaN(window.Width) ? window.ActualWidth : window.Width;
        float h = float.IsNaN(window.Height) ? window.ActualHeight : window.Height;
        if (WindowGeometry.Parked(new WinRect(window.X, window.Y, w, h)))
            return;
        // A Unit Reference window with its tree hidden is narrower and further right: save it as if the tree were shown.
        float hiddenTree = UnitReferenceLayout.HiddenTreeOffset(window);
        layouts.Set(pattern, new SavedLayout
        {
            X = window.X - hiddenTree,
            Y = window.Y,
            W = float.IsNaN(window.Width) ? float.NaN : window.Width + hiddenTree,
            H = float.IsNaN(window.Height) ? float.NaN : window.Height,
        });
        if (layouts.Dirty && dirtySince < 0f)
            dirtySince = Time.unscaledTime;
    }

    private static int CountOpen(string pattern)
    {
        int count = 0;
        for (int i = Open.Count - 1; i >= 0; i--)
        {
            if (!WindowLife.Alive(Open[i].Window, out GameWindow w))
            {
                Open.RemoveAt(i);
                continue;
            }
            if (Open[i].Pattern == pattern)
                count++;
        }
        return count;
    }
}
