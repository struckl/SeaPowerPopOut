using System;
using Noesis;

namespace SeaPowerPopOut.SmartWindows;

/// <summary>
/// The look and the opening of the mod's own popups (title bar menu, settings, look menu, upgrade list): one dark frame
/// with a grey edge, shown next to the element that opened it.
/// </summary>
internal static class PopupFrame
{
    public static Brush Brush(string argb)
    {
        ColorText.TryParse(argb, out byte a, out byte r, out byte g, out byte b);
        return new SolidColorBrush(Color.FromArgb(a, r, g, b));
    }

    public static Border Frame(float padding, float minWidth) => new Border
    {
        Background = Brush("#FF202020"),         // solid: over the desktop a popped-out window's menu shows nothing through
        BorderBrush = Brush("#FF808080"),
        BorderThickness = new Thickness(1f),
        Padding = new Thickness(padding),
        MinWidth = minWidth,
    };

    /// <summary>
    /// Opens <paramref name="popup"/> beside <paramref name="anchor"/>. Noesis only shows a popup that is part of the
    /// visual tree, so it lives in the anchor's panel while it is open. On the pop-out screen its window must also show
    /// it, or it is cut off. False when the anchor has no panel to hold it.
    /// </summary>
    public static bool Show(Popup popup, UIElement anchor, Action closed = null)
    {
        if (!(VisualTreeHelper.GetParent(anchor) is Panel host))
            return false;
        popup.Closed += (sender, args) =>
        {
            host.Children.Remove(popup);
            closed?.Invoke();
        };
        host.Children.Add(popup);
        popup.IsOpen = true;
        PopOutScreen.Instance?.PopupOpened(popup, anchor);
        return true;
    }

    /// <summary>A small button of a menu; width 0 = as wide as its text.</summary>
    public static Button Plain(string text, float width)
    {
        var button = new Button
        {
            Content = text,
            Padding = new Thickness(6f, 1f, 6f, 1f),
            Focusable = false,
        };
        if (width > 0f)
            button.Width = width;
        return button;
    }

    /// <summary>A line of text in a menu.</summary>
    public static TextBlock Text(string text, bool bold = false) => new TextBlock
    {
        Text = text,
        Foreground = Brush("#FFFFFFFF"),
        FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
        FontSize = 13f,
        Margin = new Thickness(0f, 4f, 0f, 2f),
    };
}
