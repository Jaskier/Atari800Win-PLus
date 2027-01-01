using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Atari800.NET.Emulator.Native;

/// <summary>Win32 cursor helpers for mouse capture: the OS pointer is held
/// centred over the emulated screen each frame, so its offset from the centre
/// is exactly the movement of that frame (the classic capture trick).</summary>
[SupportedOSPlatform("windows")]
internal static class Win32Mouse
{
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out POINT p);

    [DllImport("user32.dll")]
    public static extern bool SetCursorPos(int x, int y);
}
