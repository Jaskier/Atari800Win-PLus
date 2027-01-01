using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Atari800.NET.Emulator.Native;

/// <summary>
/// Linux gamepad source via evdev (/dev/input/event*). Produces the same
/// active-low PORTB mask as <see cref="WinmmJoystick"/>: bits 0=up 1=down
/// 2=left 3=right 4=trigger, 1 = released (idle 0xFF). Stick id N = the Nth
/// joystick-class device in event-index order.
/// Requires read access to /dev/input (user in the "input" group); without it
/// every port simply stays idle. 64-bit struct layout (input_event = 24 B).
/// </summary>
[SupportedOSPlatform("linux")]
internal static class EvdevGamepad
{
    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int Open([MarshalAs(UnmanagedType.LPStr)] string path, int flags);
    [DllImport("libc", EntryPoint = "read", SetLastError = true)]
    private static extern long Read(int fd, byte[] buf, long count);
    [DllImport("libc", EntryPoint = "ioctl", SetLastError = true)]
    private static extern int Ioctl(int fd, nuint request, byte[] data);

    private const int O_RDONLY = 0, O_NONBLOCK = 0x800;
    private const int EV_SYN = 0x00, EV_KEY = 0x01, EV_ABS = 0x03;
    private const int ABS_X = 0x00, ABS_Y = 0x01, ABS_RX = 0x03, ABS_RY = 0x04,
                      ABS_HAT0X = 0x10, ABS_HAT0Y = 0x11;
    // BTN_0/BTN_1 (generic) and BTN_SOUTH/BTN_EAST (A/B) all count as fire.
    private const int BTN_0 = 0x120, BTN_1 = 0x121, BTN_SOUTH = 0x130, BTN_EAST = 0x131;

    // _IOC(_IOC_READ=2, 'E', nr, size)
    private static nuint Eviocgbit(int ev, int size) =>
        (nuint)((2u << 30) | ((uint)size << 16) | ((uint)'E' << 8) | (0x20 + (uint)ev));
    private static nuint Eviocgabs(int code) =>
        (nuint)((2u << 30) | (24u << 16) | ((uint)'E' << 8) | (0x40 + (uint)code));

    private const int EventSize = 24; // timeval(16) + u16 type + u16 code + s32 value (64-bit)

    private sealed class Pad
    {
        public int Fd;
        public int Mask = 0xFF;
        // last seen raw axis/hat values + calibration (EVIOCGABS)
        public int X, Y, Rx, Ry, HatX, HatY;
        public int Xmin, Xmax, Ymin, Ymax, Rxmin, Rxmax, Rymin, Rymax;
    }

    private static readonly Pad?[] Pads = new Pad?[4];
    private static List<string>? _joystickPaths;

    /// <summary>Active-low stick mask for the id-th evdev joystick; 0xFF when absent.</summary>
    public static byte ReadMask(int stickId)
    {
        if (stickId is < 0 or > 3) return 0xFF;
        Pads[stickId] ??= TryOpen(stickId);
        if (Pads[stickId] is { } pad) Poll(pad);
        return (byte)(Pads[stickId]?.Mask ?? 0xFF);
    }

    private static Pad? TryOpen(int stickId)
    {
        _joystickPaths = null; // rescan each time a slot fails, so hot-plug recovers
        var paths = _joystickPaths ??= ScanJoysticks();
        if (stickId >= paths.Count) return null;
        int fd = Open(paths[stickId], O_RDONLY | O_NONBLOCK);
        if (fd < 0) return null;
        var p = new Pad { Fd = fd };
        Calibrate(p, ABS_X, ref p.Xmin, ref p.Xmax);
        Calibrate(p, ABS_Y, ref p.Ymin, ref p.Ymax);
        Calibrate(p, ABS_RX, ref p.Rxmin, ref p.Rxmax);
        Calibrate(p, ABS_RY, ref p.Rymin, ref p.Rymax);
        return p;
    }

    /// <summary>/dev/input/event* in numeric order, keeping devices that report
    /// absolute axes and joystick/gamepad buttons.</summary>
    private static List<string> ScanJoysticks()
    {
        var result = new List<string>();
        if (!Directory.Exists("/dev/input")) return result;
        var events = new List<int>();
        foreach (var f in Directory.GetFiles("/dev/input", "event*"))
            if (int.TryParse(Path.GetFileName(f).AsSpan(5), out int n)) events.Add(n);
        events.Sort();
        foreach (int n in events)
        {
            string path = $"/dev/input/event{n}";
            int fd = Open(path, O_RDONLY | O_NONBLOCK);
            if (fd < 0) continue;
            try
            {
                var evBits = new byte[8];
                if (Ioctl(fd, Eviocgbit(EV_SYN, 8), evBits) < 0) continue;
                bool hasKey = (evBits[EV_KEY / 8] & (1 << (EV_KEY % 8))) != 0;
                bool hasAbs = (evBits[EV_ABS / 8] & (1 << (EV_ABS % 8))) != 0;
                if (!hasKey || !hasAbs) continue;
                var keyBits = new byte[128]; // KEY_MAX = 0x2FF -> 96 bytes needed
                if (Ioctl(fd, Eviocgbit(EV_KEY, keyBits.Length), keyBits) < 0) continue;
                bool isStick = false;
                for (int bit = BTN_0; bit <= BTN_EAST + 0x10 && bit / 8 < keyBits.Length; bit++)
                    if ((keyBits[bit / 8] & (1 << (bit % 8))) != 0) { isStick = true; break; }
                if (isStick) result.Add(path);
            }
            finally { Close(fd); }
        }
        return result;
    }

    [DllImport("libc", EntryPoint = "close")]
    private static extern int Close(int fd);

    private static void Calibrate(Pad p, int code, ref int min, ref int max)
    {
        var buf = new byte[24]; // struct input_absinfo
        if (Ioctl(p.Fd, Eviocgabs(code), buf) < 0) { min = 0; max = 0; return; }
        min = BitConverter.ToInt32(buf, 0);
        max = BitConverter.ToInt32(buf, 4);
    }

    private static void Poll(Pad p)
    {
        var buf = new byte[EventSize * 32];
        long got;
        while ((got = Read(p.Fd, buf, buf.Length)) > 0)
        {
            for (int off = 0; off + EventSize <= got; off += EventSize)
            {
                int type = BitConverter.ToUInt16(buf, off + 16);
                int code = BitConverter.ToUInt16(buf, off + 18);
                int value = BitConverter.ToInt32(buf, off + 20);
                switch (type)
                {
                    case EV_ABS:
                        switch (code)
                        {
                            case ABS_X: p.X = value; break;
                            case ABS_Y: p.Y = value; break;
                            case ABS_RX: p.Rx = value; break;
                            case ABS_RY: p.Ry = value; break;
                            case ABS_HAT0X: p.HatX = Math.Clamp(value, -1, 1); break;
                            case ABS_HAT0Y: p.HatY = Math.Clamp(value, -1, 1); break;
                        }
                        break;
                    case EV_KEY when code is BTN_0 or BTN_1 or BTN_SOUTH or BTN_EAST:
                        if (value != 0) p.Mask &= ~0x10; else p.Mask |= 0x10;
                        break;
                    case EV_SYN:
                        ApplyAxes(p);
                        break;
                }
            }
            if (got < buf.Length) break; // drained (non-blocking)
        }
    }

    private static void ApplyAxes(Pad p)
    {
        p.Mask |= 0x0F; // recompute directions from state (fire bit rides on EV_KEY)
        // Left stick has priority over the right stick (same rule as WinmmJoystick).
        if (Pushed(p.Y, p.Ymin, p.Ymax, out bool up, out bool down)) { if (up) p.Mask &= ~1; if (down) p.Mask &= ~2; }
        else if (Pushed(p.Ry, p.Rymin, p.Rymax, out up, out down))  { if (up) p.Mask &= ~1; if (down) p.Mask &= ~2; }
        if (Pushed(p.X, p.Xmin, p.Xmax, out bool left, out bool right)) { if (left) p.Mask &= ~4; if (right) p.Mask &= ~8; }
        else if (Pushed(p.Rx, p.Rxmin, p.Rxmax, out left, out right))   { if (left) p.Mask &= ~4; if (right) p.Mask &= ~8; }
        // POV hat when no analog direction is active.
        if ((p.Mask & 0x0F) == 0x0F)
        {
            if (p.HatY < 0) p.Mask &= ~1; else if (p.HatY > 0) p.Mask &= ~2;
            if (p.HatX < 0) p.Mask &= ~4; else if (p.HatX > 0) p.Mask &= ~8;
        }
    }

    // 25 % dead zone from the device's own reported range (calibration).
    private static bool Pushed(int value, int min, int max, out bool low, out bool high)
    {
        low = high = false;
        if (max <= min) return false;
        int span = max - min;
        low = value < min + span / 4;
        high = value > max - span / 4;
        return low || high;
    }
}
