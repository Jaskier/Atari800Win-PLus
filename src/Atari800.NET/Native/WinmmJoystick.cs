using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Atari800.NET.Native;

/// <summary>
/// Physical gamepad source via winmm joyGetPosEx - the portable-adjacent
/// equivalent of the Win32 port's numen joystick polling. Stick 0/1 map to
/// Atari ports 0/1 (per-port remapping is Faza 4 item 22). Produces the
/// core's PORTB-style active-low mask: bits 0=up 1=down 2=left 3=right
/// 4=trigger, 1 = released (idle 0xFF).
/// </summary>
[SupportedOSPlatform("windows")]
internal static partial class WinmmJoystick
{
    [DllImport("winmm.dll", EntryPoint = "joyGetPosEx")]
    private static extern uint JoyGetPosEx(uint joystickId, ref JOYINFOEX info);

    [DllImport("winmm.dll", EntryPoint = "joyGetDevCaps")]
    private static extern uint JoyGetDevCaps(uint joystickId, out JOYCAPS caps, uint size);

    [StructLayout(LayoutKind.Sequential)]
    private struct JOYINFOEX
    {
        public uint dwSize, dwFlags, dwXpos, dwYpos, dwZpos, dwRpos,
                    dwUpos, dwVpos, dwButtons, dwButtonNumbers,
                    dwPOVHeader, dwPOVs, dwCount;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct JOYCAPS
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 16)] public string szPname;
        public uint wXmin, wXmax, wYmin, wYmax, wZmin, wZmax, wRmin, wRmax,
                    wUmin, wUmax, wVmin, wVmax;
        public uint wCaps, wMaxAxes, wNumAxes, wMaxButtons, wNumButtons;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szOEMVxd;
        public ushort wOEMData;
    }

    private const uint JOYERR_NOERROR = 0;
    private const uint JOY_RETURNALL = 0x000000FF;
    private const uint POV_CENTERED = 0xFFFF;

    // Dead zone: value beyond 25 % of the range from centre toward an end.
    private static bool Inside(uint value, uint lo, uint hi, bool lowSide)
    {
        if (hi <= lo) return false;
        uint span = hi - lo;
        return lowSide ? value < lo + span / 4 : value > hi - span / 4;
    }

    /// <summary>Active-low stick mask for one Windows stick; 0xFF when no pad.</summary>
    public static byte ReadMask(int stickId)
    {
        if (!OperatingSystem.IsWindows()) return 0xFF;
        if (JoyGetDevCaps((uint)stickId, out JOYCAPS caps, (uint)Marshal.SizeOf<JOYCAPS>()) != JOYERR_NOERROR)
            return 0xFF; // no pad on this id - leave the port idle

        var info = new JOYINFOEX { dwSize = (uint)Marshal.SizeOf<JOYINFOEX>(), dwFlags = JOY_RETURNALL };
        if (JoyGetPosEx((uint)stickId, ref info) != JOYERR_NOERROR) return 0xFF;

        int mask = 0x1F; // all released
        // 25 % dead zone around each axis centre, calibrated from device ranges.
        uint xLo = caps.wXmax > caps.wXmin ? caps.wXmin : 0, xHi = caps.wXmax > caps.wXmin ? caps.wXmax : 65535;
        uint yLo = caps.wYmax > caps.wYmin ? caps.wYmin : 0, yHi = caps.wYmax > caps.wYmin ? caps.wYmax : 65535;
        if (Inside(info.dwYpos, yLo, yHi, true)) mask &= ~1;   // up
        if (Inside(info.dwYpos, yLo, yHi, false)) mask &= ~2;  // down
        if (Inside(info.dwXpos, xLo, xHi, true)) mask &= ~4;   // left
        if (Inside(info.dwXpos, xLo, xHi, false)) mask &= ~8;  // right

        // Right-stick axes (U/V) drive the same directions when the left stick is neutral.
        if ((mask & 0x0F) == 0x0F)
        {
            uint uLo = caps.wUmax > caps.wUmin ? caps.wUmin : 0, uHi = caps.wUmax > caps.wUmin ? caps.wUmax : 65535;
            uint vLo = caps.wVmax > caps.wVmin ? caps.wVmin : 0, vHi = caps.wVmax > caps.wVmin ? caps.wVmax : 65535;
            if (Inside(info.dwVpos, vLo, vHi, true)) mask &= ~1;
            if (Inside(info.dwVpos, vLo, vHi, false)) mask &= ~2;
            if (Inside(info.dwUpos, uLo, uHi, true)) mask &= ~4;
            if (Inside(info.dwUpos, uLo, uHi, false)) mask &= ~8;
        }
        if ((info.dwButtons & 3) != 0) mask &= ~0x10; // trigger 1 or 2 = fire

        // POV hat (only when no analog direction is already active).
        if (info.dwPOVs != POV_CENTERED && (mask & 0x0F) == 0x0F)
        {
            uint pov = info.dwPOVs / 100; // degrees
            if (pov >= 315 || pov < 45) mask &= ~1;
            else if (pov >= 45 && pov < 135) mask &= ~2;
            else if (pov >= 135 && pov < 225) mask &= ~4;
            else mask &= ~8;
        }
        return (byte)mask;
    }
}
