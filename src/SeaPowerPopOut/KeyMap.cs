using Noesis;

namespace SeaPowerPopOut;

/// <summary>Windows virtual-key codes to the UI's keys, for typing into a popped-out window's text fields.</summary>
internal static class KeyMap
{
    /// <summary>The UI's key for a virtual-key code, or <see cref="Key.None"/> for keys a text field does not use.</summary>
    public static Key FromVirtualKey(int vk)
    {
        if (vk >= 0x30 && vk <= 0x39) return Key.D0 + (vk - 0x30);
        if (vk >= 0x41 && vk <= 0x5A) return Key.A + (vk - 0x41);
        if (vk >= 0x60 && vk <= 0x69) return Key.NumPad0 + (vk - 0x60);
        if (vk >= 0x70 && vk <= 0x7B) return Key.F1 + (vk - 0x70);
        return vk switch
        {
            0x08 => Key.Back,
            0x09 => Key.Tab,
            0x0D => Key.Return,
            0x10 => Key.LeftShift,
            0x11 => Key.LeftCtrl,
            0x12 => Key.LeftAlt,
            0x1B => Key.Escape,
            0x20 => Key.Space,
            0x21 => Key.PageUp,
            0x22 => Key.PageDown,
            0x23 => Key.End,
            0x24 => Key.Home,
            0x25 => Key.Left,
            0x26 => Key.Up,
            0x27 => Key.Right,
            0x28 => Key.Down,
            0x2D => Key.Insert,
            0x2E => Key.Delete,
            _ => Key.None,
        };
    }
}
