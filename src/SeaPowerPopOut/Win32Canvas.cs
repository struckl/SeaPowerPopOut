using System;
using System.Runtime.InteropServices;

namespace SeaPowerPopOut;

internal static partial class Win32Window
{
    /// <summary>
    /// The bitmap a floating window shows, kept from frame to frame while its size stays. The picture may be smaller; the
    /// rest is transparent.
    /// </summary>
    public sealed class Canvas : IDisposable
    {
        public readonly int Width, Height;
        private readonly IntPtr memory, bitmap, before, bits;
        private Native.RECT drawn;                // where the picture is in the canvas
        private bool shown;

        public Canvas(int width, int height)
        {
            Width = width;
            Height = height;
            var header = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER)),
                biWidth = width,
                biHeight = height,                // positive: bottom-up rows, as Unity reads a texture back
                biPlanes = 1,
                biBitCount = 32,
            };
            IntPtr screen = GetDC(IntPtr.Zero);
            memory = CreateCompatibleDC(screen);
            bitmap = CreateDIBSection(screen, ref header, 0, out bits, IntPtr.Zero, 0);
            ReleaseDC(IntPtr.Zero, screen);
            if (bitmap != IntPtr.Zero)
                before = SelectObject(memory, bitmap);
        }

        /// <summary>
        /// Takes a picture (BGRA, premultiplied alpha, bottom row first) at <paramref name="at"/> in the canvas (its last rows
        /// may reach past the canvas), and makes the canvas the window's picture, its top left corner at x, y on the desktop.
        /// </summary>
        public void PutInto(IntPtr hwnd, int x, int y, byte[] pixels, Native.RECT at, byte alpha)
        {
            if (bitmap == IntPtr.Zero)
                return;
            int pictureHeight = at.Height;
            at.Bottom = Math.Min(at.Bottom, Height);
            Native.RECT changed = shown ? Native.Union(drawn, at) : new Native.RECT { Right = Width, Bottom = Height };
            if (at.Left > drawn.Left || at.Top > drawn.Top || at.Right < drawn.Right || at.Bottom < drawn.Bottom)
                ClearDrawn();
            for (int row = 0; row < at.Height; row++)
                Marshal.Copy(pixels, (pictureHeight - 1 - row) * at.Width * 4, RowAt(at.Left, at.Top + row), at.Width * 4);
            drawn = at;
            Update(hwnd, x, y, alpha, changed);
            shown = true;
        }

        /// <summary>Turns the window's picture see-through as a whole.</summary>
        public void Blank(IntPtr hwnd, int x, int y)
        {
            ClearDrawn();
            Update(hwnd, x, y, 0, new Native.RECT { Right = Width, Bottom = Height });
        }

        private IntPtr RowAt(int x, int y) => new IntPtr(bits.ToInt64() + ((long)(Height - 1 - y) * Width + x) * 4);

        private void ClearDrawn()
        {
            var clear = new byte[drawn.Width * 4];
            for (int y = drawn.Top; y < drawn.Bottom; y++)
                Marshal.Copy(clear, 0, RowAt(drawn.Left, y), clear.Length);
        }

        private void Update(IntPtr hwnd, int x, int y, byte alpha, Native.RECT changed)
        {
            // The parameters go by pointer: each in memory of its own for the call.
            using var dst = new Pinned(new Native.POINT { X = x, Y = y });
            using var src = new Pinned(new Native.POINT());
            using var size = new Pinned(new SIZE { cx = Width, cy = Height });
            using var blend = new Pinned(new BLENDFUNCTION { BlendOp = AC_SRC_OVER, SourceConstantAlpha = alpha, AlphaFormat = AC_SRC_ALPHA });
            using var dirty = new Pinned(changed);
            var info = new UPDATELAYEREDWINDOWINFO
            {
                cbSize = (uint)Marshal.SizeOf(typeof(UPDATELAYEREDWINDOWINFO)),
                pptDst = dst.Address, psize = size.Address, hdcSrc = memory, pptSrc = src.Address,
                pblend = blend.Address, dwFlags = ULW_ALPHA, prcDirty = dirty.Address,
            };
            UpdateLayeredWindowIndirect(hwnd, ref info);
        }

        public void Dispose()
        {
            if (bitmap != IntPtr.Zero)
            {
                SelectObject(memory, before);
                DeleteObject(bitmap);
            }
            DeleteDC(memory);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UPDATELAYEREDWINDOWINFO
    {
        public uint cbSize;
        public IntPtr hdcDst, pptDst, psize, hdcSrc, pptSrc;
        public uint crKey;
        public IntPtr pblend;
        public uint dwFlags;
        public IntPtr prcDirty;
    }

    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindowIndirect(IntPtr hwnd, ref UPDATELAYEREDWINDOWINFO info);

    /// <summary>A structure at a fixed address until it is disposed.</summary>
    private readonly struct Pinned : IDisposable
    {
        private readonly GCHandle handle;
        public Pinned(object value) => handle = GCHandle.Alloc(value, GCHandleType.Pinned);
        public IntPtr Address => handle.AddrOfPinnedObject();
        public void Dispose() => handle.Free();
    }
}
