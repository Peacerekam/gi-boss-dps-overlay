using System;
using System.Runtime.InteropServices;

namespace StygianDps;

static class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFO { public int Size, W, H; public short Planes, Bits; public int Compression, ImageSize, Xppm, Yppm, Used, Important, Pad; }

    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string? cls, string title);
    [DllImport("user32")] public static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32")] public static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
    [DllImport("user32")] public static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
    [DllImport("user32")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
    [DllImport("user32")] public static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32")] public static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32")] public static extern IntPtr GetAncestor(IntPtr h, uint kind);
    [DllImport("user32")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr h);
    [DllImport("gdi32")] static extern IntPtr CreateDIBSection(IntPtr h, ref BITMAPINFO bi, uint use, out IntPtr bits, IntPtr sec, uint off);
    [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr h, IntPtr o);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32")] static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, uint rop);
    [DllImport("gdi32")] static extern bool GdiFlush();

    /// <summary>Copies a rectangle of the composited desktop, exactly like a screenshot. The game is never touched.</summary>
    public sealed class ScreenGrabber(Region region)
    {
        readonly IntPtr _screen = GetDC(IntPtr.Zero), _mem = CreateCompatibleDC(IntPtr.Zero);
        IntPtr _bmp, _bits, _old;
        Frame? _frame;

        /// <param name="ox">Screen position of the game's client area.</param>
        public Frame? Grab(int ox, int oy, int clientW, int clientH)
        {
            var (x, y, w, h) = region.In(clientW, clientH);
            x += ox; y += oy;
            if (_frame == null || _frame.Width != w || _frame.Height != h)
            {
                if (_bmp != IntPtr.Zero) { SelectObject(_mem, _old); DeleteObject(_bmp); }
                var bi = new BITMAPINFO { Size = 40, W = w, H = -h, Planes = 1, Bits = 32 };
                _bmp = CreateDIBSection(_screen, ref bi, 0, out _bits, IntPtr.Zero, 0);
                if (_bmp == IntPtr.Zero) return null;
                _old = SelectObject(_mem, _bmp);
                _frame = new Frame(w, h, region);
            }
            if (!BitBlt(_mem, 0, 0, w, h, _screen, x, y, 0x00CC0020)) return null;
            GdiFlush();
            Marshal.Copy(_bits, _frame.Data, 0, _frame.Data.Length);
            return _frame;
        }
    }
}
