using System;

namespace Atari800.NET.Emulator.Native;

/// <summary>
/// OS-appropriate physical gamepad source: winmm on Windows, evdev on Linux,
/// idle (0xFF) elsewhere. Stick id = Windows stick 0-3 / Nth evdev joystick.
/// </summary>
internal static class Gamepad
{
    public static byte ReadMask(int stickId) =>
        OperatingSystem.IsWindows() ? WinmmJoystick.ReadMask(stickId)
      : OperatingSystem.IsLinux()   ? EvdevGamepad.ReadMask(stickId)
      : (byte)0xFF; // macOS: not implemented — keyboard input still works
}
