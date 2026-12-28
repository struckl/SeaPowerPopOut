using System;
using System.Collections.Generic;
using Noesis;
using UnityEngine;
using ContextMenu = Noesis.ContextMenu;
using GameWindow = SeapowerUI.Window;

namespace SeaPowerPopOut;

/// <summary>
/// The windows on the pop-out screen, and whatever tooltip, context menu, drop-down or popup of the mod they have open:
/// each floating window shows its game window plus the menus that lie in its room of the picture.
/// </summary>
internal sealed class ScreenCutOut
{
    // A tooltip or menu that just closed may still be fading out.
    private const float ClosedGrace = 0.5f;

    /// <summary>An open menu or tooltip: its box in the picture's pixels and its window (null: not known).</summary>
    public readonly struct Overlay
    {
        public readonly UnityEngine.Rect Box;
        public readonly GameWindow Owner;
        public readonly bool Menu;                // takes the mouse; a tooltip does not

        public Overlay(UnityEngine.Rect box, GameWindow owner, bool menu)
        {
            Box = box;
            Owner = owner;
            Menu = menu;
        }
    }

    private readonly List<(UIElement element, GameWindow owner, float since)> overlays = new List<(UIElement, GameWindow, float)>();
    private readonly List<Overlay> open = new List<Overlay>();

    /// <summary>The windows on the pop-out screen, in the order they came.</summary>
    public List<GameWindow> Windows { get; } = new List<GameWindow>();

    public void Track(GameWindow window)
    {
        if (!Windows.Contains(window))
            Windows.Add(window);
    }

    /// <summary>A popup of its own (tooltip, menu, drop-down) that may reach past its window: shown while open.</summary>
    public void TrackOverlay(UIElement overlay)
    {
        for (int i = 0; i < overlays.Count; i++)
        {
            if (ReferenceEquals(overlays[i].element, overlay))
            {
                overlays[i] = (overlay, overlays[i].owner, Time.unscaledTime);
                return;
            }
        }
        overlays.Add((overlay, Owner(overlay), Time.unscaledTime));
    }

    /// <summary>The windows still on the screen (closed or sent back ones drop out; loading again adds them again).</summary>
    public List<GameWindow> Current()
    {
        Windows.RemoveAll(w => VisualTreeHelper.GetParent(w) == null);
        return Windows;
    }

    /// <summary>The menus and tooltips open now.</summary>
    public List<Overlay> Overlays()
    {
        open.Clear();
        for (int i = overlays.Count - 1; i >= 0; i--)
        {
            (UIElement element, GameWindow owner, float since) = overlays[i];
            if (IsOpen(element))
            {
                UnityEngine.Rect? r = Bounds(element is Popup popup ? popup.Child as FrameworkElement : element as FrameworkElement);
                if (r.HasValue)
                    open.Add(new Overlay(r.Value, owner, !(element is ToolTip)));
            }
            else if (Time.unscaledTime - since > ClosedGrace)
                overlays.RemoveAt(i);
        }
        return open;
    }

    public void Clear()
    {
        Windows.Clear();
        overlays.Clear();
    }

    /// <summary>
    /// The game window an overlay was opened from: up its tree, and from a popup, menu or tooltip on to what it is
    /// placed at (a sub menu's tree ends at its menu).
    /// </summary>
    internal static GameWindow Owner(UIElement overlay)
    {
        DependencyObject d = overlay;
        for (int steps = 0; d != null && steps < 200; steps++)
        {
            if (d is GameWindow window)
                return window;
            UIElement target = d is Popup p ? p.PlacementTarget : d is ContextMenu m ? m.PlacementTarget : d is ToolTip t ? t.PlacementTarget : null;
            d = target ?? VisualTreeHelper.GetParent(d);
        }
        return null;
    }

    /// <summary>An element's box in its view's pixels, or null while it has no size.</summary>
    public static UnityEngine.Rect? Bounds(FrameworkElement element)
    {
        if (element == null || element.ActualWidth <= 0f || element.ActualHeight <= 0f)
            return null;
        Point a = element.PointToScreen(new Point(0f, 0f));
        Point b = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
        return UnityEngine.Rect.MinMaxRect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
    }

    private static bool IsOpen(UIElement overlay) => overlay switch
    {
        Popup popup => popup.IsOpen,
        ToolTip tip => tip.IsOpen,
        ContextMenu menu => menu.IsOpen,
        _ => false,
    };
}
