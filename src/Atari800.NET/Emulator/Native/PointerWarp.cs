using System;
using System.Runtime.InteropServices;

namespace Atari800.NET.Emulator.Native;

/// <summary>
/// OS cursor position + warp, needed by the centre-recentre mouse-capture trick.
/// Windows: user32. Linux under X11/XWayland: libX11. A pure Wayland session gives
/// clients no pointer warp (XOpenDisplay fails) — <see cref="Available"/> is false
/// and the caller falls back to Avalonia relative-pointer deltas.
/// </summary>
internal static class PointerWarp
{
    public static bool Available =>
        OperatingSystem.IsWindows() || (OperatingSystem.IsLinux() && X11.Ok);

    public static bool TryGetPos(out int x, out int y)
    {
        x = y = 0;
        if (OperatingSystem.IsWindows())
        {
            if (!Win32Mouse.GetCursorPos(out var p)) return false;
            x = p.X; y = p.Y;
            return true;
        }
        return OperatingSystem.IsLinux() && X11.GetPos(out x, out y);
    }

    public static void Warp(int x, int y)
    {
        if (OperatingSystem.IsWindows()) { Win32Mouse.SetCursorPos(x, y); return; }
        if (OperatingSystem.IsLinux()) X11.Warp(x, y);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private static class X11
    {
        [DllImport("libX11.so.6")] private static extern IntPtr XOpenDisplay(IntPtr name);
        [DllImport("libX11.so.6")] private static extern IntPtr XDefaultRootWindow(IntPtr display);
        [DllImport("libX11.so.6")] private static extern int XQueryPointer(
            IntPtr display, IntPtr window, out IntPtr rootRet, out IntPtr childRet,
            out int rootX, out int rootY, out int winX, out int winY, out uint mask);
        [DllImport("libX11.so.6")] private static extern int XWarpPointer(
            IntPtr display, IntPtr srcWin, IntPtr dstWin,
            int srcX, int srcY, int srcW, int srcH, int dstX, int dstY);

        // Lazy single open: null on Wayland (no DISPLAY) -> Available stays false.
        public static readonly IntPtr Display = XOpenDisplaySafe();
        private static IntPtr _root;
        public static bool Ok => Display != IntPtr.Zero;

        private static IntPtr XOpenDisplaySafe()
        {
            try { return XOpenDisplay(IntPtr.Zero); }
            catch (DllNotFoundException) { return IntPtr.Zero; } // no libX11 installed
        }

        public static bool GetPos(out int x, out int y)
        {
            x = y = 0;
            if (!Ok) return false;
            if (_root == IntPtr.Zero) _root = XDefaultRootWindow(Display);
            return XQueryPointer(Display, _root, out _, out _, out x, out y, out _, out _, out _) != 0;
        }

        public static void Warp(int x, int y)
        {
            if (!Ok) return;
            if (_root == IntPtr.Zero) _root = XDefaultRootWindow(Display);
            // src=dst=None => coordinates are absolute on the target screen.
            XWarpPointer(Display, IntPtr.Zero, IntPtr.Zero, 0, 0, 0, 0, x, y);
        }
    }
}
