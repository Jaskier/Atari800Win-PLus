using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Atari800.NET.Emulator.Native;

/// <summary>
/// P/Invoke bindings to the native a800net shim (src/native/include/a800_net.h).
/// The shim wraps the unmodified Atari800 C core and exposes a headless
/// framebuffer + frame-loop API. DllImport("a800net") resolves to
/// a800net.dll on Windows and liba800net.so on Linux — copy the native build
/// next to the app (see the CopyNativeLib target in the .csproj).
/// </summary>
internal static partial class A800Native
{
    private const string Lib = "a800net";

    /// <summary>Initialise the core. Returns 0 on success, negative on failure.</summary>
    [DllImport(Lib)]
    internal static extern int a800_init(
        [MarshalAs(UnmanagedType.LPStr)] string? romDir,
        [MarshalAs(UnmanagedType.LPStr)] string? stateDir);

    /// <summary>Boot the machine (coldstart=true resets). Returns 0 on success.</summary>
    [DllImport(Lib)]
    internal static extern int a800_start([MarshalAs(UnmanagedType.I1)] bool coldstart);

    [DllImport(Lib)]
    internal static extern void a800_shutdown();

    /// <summary>Advance the emulation by one frame (ANTIC renders into the framebuffer).</summary>
    [DllImport(Lib)]
    internal static extern void a800_step();
    /// <summary>Frames per second the core runs at (PAL 49.86 / NTSC 59.92); pace a800_step with this.</summary>
    [DllImport(Lib)]
    internal static extern double a800_frames_per_second();

    /// <summary>Pointer to the BGRA framebuffer (width*height*4 bytes, stride = width*4).</summary>
    [DllImport(Lib)]
    internal static extern IntPtr a800_get_framebuffer();

    [DllImport(Lib)]
    internal static extern int a800_framebuffer_width();

    [DllImport(Lib)]
    internal static extern int a800_framebuffer_height();

    [DllImport(Lib)]
    internal static extern int a800_framebuffer_stride();

    /// <summary>Inject a key event. <paramref name="key"/> is an Atari keyboard scancode.</summary>
    [DllImport(Lib)]
    internal static extern void a800_key(int key, [MarshalAs(UnmanagedType.I1)] bool down);
    
    [DllImport(Lib)] internal static extern int a800_get_sio_patch();
    [DllImport(Lib)] internal static extern void a800_set_sio_patch(int on);
    [DllImport(Lib)] internal static extern int a800_get_h_patch();
    [DllImport(Lib)] internal static extern void a800_set_h_patch(int on);
    [DllImport(Lib)] internal static extern int a800_get_p_patch();
    [DllImport(Lib)] internal static extern void a800_set_p_patch(int on);
    [DllImport(Lib)] internal static extern int a800_get_r_patch();
    [DllImport(Lib)] internal static extern void a800_set_r_patch(int on);
    [DllImport(Lib)] internal static extern int a800_get_disable_basic();
    [DllImport(Lib)] internal static extern void a800_set_disable_basic(int on);
    [DllImport(Lib)] internal static extern int a800_get_collisions_enabled();
    [DllImport(Lib)] internal static extern void a800_set_collisions_enabled(int on);

    [DllImport(Lib)]
    internal static extern void a800_set_rom_path(int kind, [MarshalAs(UnmanagedType.LPStr)] string path);

    /// <summary>Current path of one ROM / BASIC slot ("" if unset).</summary>
    /// <remarks>Raw-pointer DllImport + manual marshal ON PURPOSE: on this machine's
    /// .NET 11.0.0 runtime an LPStr string-returning P/Invoke kills the process
    /// silently (exit 127, no exception, no WER event) — verified with a minimal
    /// repro app. Do not "simplify" back to `extern string a800_get_rom_path(...)`.</remarks>
    [DllImport(Lib, EntryPoint = "a800_get_rom_path")]
    internal static extern IntPtr a800_get_rom_path_ptr(int kind);

    internal static string a800_get_rom_path(int kind)
    {
        var p = a800_get_rom_path_ptr(kind);
        return p == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(p) ?? "";
    }

    [DllImport(Lib)]
    internal static extern void a800_set_machine_type(int machineType);

    [DllImport(Lib)]
    internal static extern void a800_set_tv_mode(int tvMode);

    [DllImport(Lib)]
    internal static extern int a800_get_machine_type();

    [DllImport(Lib)]
    internal static extern int a800_get_tv_mode();

    [DllImport(Lib)]
    internal static extern void a800_set_memory_size(int size);

    [DllImport(Lib)]
    internal static extern int a800_get_memory_size();

    [DllImport(Lib)]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool a800_is_running();

    /// <summary>True once a800_start succeeded and until a800_shutdown. The GUI
    /// uses it to tell a fresh boot from resuming after a loop-only Stop.</summary>
    [DllImport(Lib)]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool a800_is_started();

    // ---- #16: file images, save/load state, colours, input config ----

    /// <summary>Mount a file image (cartridge/disk/tape/binary). Auto-detects the type.
    /// Returns the AFILE_* type (&gt;=1) on success, 0 on failure.</summary>
    [DllImport(Lib)]
    internal static extern int a800_open_file(
        [MarshalAs(UnmanagedType.LPStr)] string path,
        [MarshalAs(UnmanagedType.I1)] bool reboot,
        int diskno,
        [MarshalAs(UnmanagedType.I1)] bool readOnly);

    /// <summary>Save the machine state to <paramref name="path"/>. Returns 1 on success.
    /// verbose=1 also stores ROMs/BASIC in the file (for patched-ROM setups).</summary>
    [DllImport(Lib)]
    internal static extern int a800_save_state([MarshalAs(UnmanagedType.LPStr)] string path, int verbose);

    /// <summary>Boot without re-init: cold!=0 → Coldstart, else Warmstart (BootTypeDlg equivalent).</summary>
    [DllImport(Lib)]
    internal static extern void a800_boot(int cold);

    /// <summary>Cold reset with Start held → XL/XE OS boots the inserted cassette (-boottape).</summary>
    [DllImport(Lib)]
    internal static extern void a800_tape_boot();

    /// <summary>Console keys on the CONSOL register: mask 4=OPTION, 2=SELECT, 1=START.</summary>
    [DllImport(Lib)]
    internal static extern void a800_consol(int mask, [MarshalAs(UnmanagedType.I1)] bool down);

    // ---- cassette / tape ----
    [DllImport(Lib)]
    internal static extern int a800_tape_insert([MarshalAs(UnmanagedType.LPStr)] string path);

    [DllImport(Lib)]
    internal static extern void a800_tape_remove();

    [DllImport(Lib)]
    internal static extern int a800_tape_create(
        [MarshalAs(UnmanagedType.LPStr)] string path,
        [MarshalAs(UnmanagedType.LPStr)] string description);

    [DllImport(Lib)] internal static extern int a800_tape_present();
    [DllImport(Lib)] internal static extern int a800_tape_motor();
    [DllImport(Lib)] internal static extern int a800_tape_save_mode();
    [DllImport(Lib)] internal static extern int a800_tape_block();
    [DllImport(Lib)] internal static extern int a800_tape_max_block();
    [DllImport(Lib)] internal static extern void a800_tape_rewind();
    [DllImport(Lib)] internal static extern void a800_tape_set_block(int block);

    [DllImport(Lib)]
    internal static extern int a800_tape_get_name(System.Text.StringBuilder buf, int buflen);

    [DllImport(Lib)]
    internal static extern int a800_tape_get_desc(System.Text.StringBuilder buf, int buflen);

    /// <summary>Inserted tape's file name, or "" when no tape.</summary>
    internal static string GetTapeName()
    {
        var sb = new System.Text.StringBuilder(1024);
        return a800_tape_get_name(sb, sb.Capacity) != 0 ? sb.ToString() : "";
    }

    /// <summary>Inserted tape's description ("" when none/empty).</summary>
    internal static string GetTapeDesc()
    {
        var sb = new System.Text.StringBuilder(256);
        return a800_tape_get_desc(sb, sb.Capacity) != 0 ? sb.ToString() : "";
    }

    // ---- cartridge with type selection ----
    /// <summary>CARTRIDGE_Insert code: &gt;0 size in KB, 0 = .car header ok
    /// (type already set), negative = error (CANT_OPEN/BAD_FORMAT/BAD_CHECKSUM).</summary>
    [DllImport(Lib)]
    internal static extern int a800_cart_insert([MarshalAs(UnmanagedType.LPStr)] string path);

    [DllImport(Lib)] internal static extern int a800_cart_type();
    [DllImport(Lib)] internal static extern void a800_cart_set_type(int type);
    [DllImport(Lib)] internal static extern void a800_cart_remove();

    /// <summary>Load a machine state from <paramref name="path"/>. Returns 1 on success.</summary>
    [DllImport(Lib)]
    internal static extern int a800_load_state([MarshalAs(UnmanagedType.LPStr)] string path);

    /// <summary>Set the palette preset (0=Standard, 1=DeepBlack, 2=Vibrant).</summary>
    [DllImport(Lib)]
    internal static extern void a800_set_palette_preset(int preset);

    [DllImport(Lib)]
    internal static extern int a800_get_palette_preset();

    /// <summary>Set colour adjustments (each clamped to the core's allowed range).</summary>
    [DllImport(Lib)]
    internal static extern void a800_set_colours(double saturation, double contrast,
        double brightness, double gamma);

    /// <summary>Restore the default palette + colour adjustments.</summary>
    [DllImport(Lib)]
    internal static extern void a800_reset_colours();

    /// <summary>ANTIC artifacting mode 0..4 (0 = off), live-switchable.</summary>
    [DllImport(Lib)]
    internal static extern int a800_get_artif_mode();

    [DllImport(Lib)]
    internal static extern void a800_set_artif_mode(int mode);

    /// <summary>Palette black/white levels (0..255; BT.601 advises 16/235).</summary>
    [DllImport(Lib)]
    internal static extern void a800_get_palette_levels(out int black, out int white);

    [DllImport(Lib)]
    internal static extern void a800_set_palette_levels(int black, int white);

    /// <summary>Load an external .act palette (768-byte RGB). 1 = OK.</summary>
    [DllImport(Lib)]
    internal static extern int a800_load_palette([MarshalAs(UnmanagedType.LPStr)] string path);

    /// <summary>Unload the external palette, back to the built-in one.</summary>
    [DllImport(Lib)]
    internal static extern void a800_unload_palette();

    /// <summary>Attach the emulated mouse/device to an Atari port.
    /// <paramref name="mode"/>: 0=none, 9=joystick, etc. (INPUT_MOUSE_*).</summary>
    [DllImport(Lib)]
    internal static extern void a800_set_mouse(int port, int mode);

    [DllImport(Lib)]
    internal static extern int a800_get_mouse_port();

    [DllImport(Lib)]
    internal static extern int a800_get_mouse_mode();

    /// <summary>Relative mouse motion since last frame (accumulates in the
    /// core until INPUT_Frame consumes it). Buttons: 0 = button 1, 1 = button 2.
    /// The core ignores mouse state unless a800_set_mouse_capture(1).</summary>
    [DllImport(Lib)]
    internal static extern void a800_set_mouse_capture(int on);

    [DllImport(Lib)]
    internal static extern void a800_mouse_move(int dx, int dy);

    [DllImport(Lib)]
    internal static extern void a800_mouse_button(int button, int down);

    /// <summary>Mouse->Atari scaling, 1..10 (core default 3).</summary>
    [DllImport(Lib)]
    internal static extern void a800_set_mouse_speed(int speed);

    [DllImport(Lib)]
    internal static extern int a800_get_mouse_speed();

    /// <summary>Set the autofire rate for a joystick port (0..3).</summary>
    /// <summary>Set a port's raw stick mask (PORTB active-low: bit0 up, 1 down,
    /// 2 left, 3 right, 4 fire; 1 = released, idle 0xFF).</summary>
    [DllImport(Lib)]
    internal static extern void a800_set_joystick(int port, int mask);

    [DllImport(Lib)]
    internal static extern void a800_set_joy_autofire(int port, int rate);

    [DllImport(Lib)]
    internal static extern int a800_get_joy_autofire(int port);

    /// <summary>Enable/disable the MultiJoy4 interface.</summary>
    [DllImport(Lib)]
    internal static extern void a800_set_joy_multijoy([MarshalAs(UnmanagedType.I1)] bool on);

    [DllImport(Lib)]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool a800_get_joy_multijoy();

    /// <summary>Block opposite joystick directions (left+right cancel out).</summary>
    [DllImport(Lib)]
    internal static extern void a800_set_joy_block_opposite([MarshalAs(UnmanagedType.I1)] bool on);

    [DllImport(Lib)]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool a800_get_joy_block_opposite();

    /// <summary>5200 analog-stick calibration thresholds (0-255, min &lt; center &lt; max).</summary>
    [DllImport(Lib)]
    internal static extern void a800_set_joy_5200_calib(int min, int center, int max);

    [DllImport(Lib)]
    internal static extern int a800_get_joy_5200_min();

    [DllImport(Lib)]
    internal static extern int a800_get_joy_5200_center();

    [DllImport(Lib)]
    internal static extern int a800_get_joy_5200_max();

    // ---- sound config ----

    /// <summary>Sound output enable (false = shim outputs silence).</summary>
    [DllImport(Lib)]
    internal static extern void a800_set_sound_enabled([MarshalAs(UnmanagedType.I1)] bool on);

    [DllImport(Lib)]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool a800_get_sound_enabled();

    [DllImport(Lib)]
    internal static extern void a800_set_sound_muted([MarshalAs(UnmanagedType.I1)] bool on);

    [DllImport(Lib)]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool a800_get_sound_muted();

    /// <summary>Playback volume, 0-100 percent gain.</summary>
    [DllImport(Lib)]
    internal static extern void a800_set_sound_volume(int percent);

    [DllImport(Lib)]
    internal static extern int a800_get_sound_volume();

    /// <summary>Playback rate in Hz (8000/11025/21280/22050/31920/44100/48000).
    /// Re-creates the audio device; invalid rates are ignored.</summary>
    [DllImport(Lib)]
    internal static extern void a800_set_sound_rate(int hz);

    [DllImport(Lib)]
    internal static extern int a800_get_sound_rate();

    /// <summary>Emulate two Pokey chips (stereo). Needs the 5200 for real
    /// two-chip sound; re-creates the audio device.</summary>
    [DllImport(Lib)]
    internal static extern void a800_set_sound_stereo([MarshalAs(UnmanagedType.I1)] bool on);

    [DllImport(Lib)]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool a800_get_sound_stereo();

    /// <summary>POKEY synthesis quality 1..4: 1 = classic Ron Fries synth,
    /// 2..4 = mzpokeysnd with remez filter quality 0..2. Re-creates the synth.</summary>
    [DllImport(Lib)]
    internal static extern void a800_set_sound_quality(int q);

    [DllImport(Lib)]
    internal static extern int a800_get_sound_quality();

    // Convert menu - codes mirror Include/xfd2atr.h.
    [DllImport(Lib, CharSet = CharSet.Ansi)]
    internal static extern int a800_convert_dcm2atr(string src, string dst);

    [DllImport(Lib, CharSet = CharSet.Ansi)]
    internal static extern int a800_convert_xfd_open(string src);

    [DllImport(Lib, CharSet = CharSet.Ansi)]
    internal static extern int a800_convert_xfd_convert(string dst, int bootType);

    [DllImport(Lib)]
    internal static extern void a800_convert_xfd_close();

    /// <summary>Copy the core's buffered log (log.c) into a caller buffer.</summary>
    [DllImport(Lib, CharSet = CharSet.Ansi)]
    internal static extern int a800_log_copy(StringBuilder buffer, int maxlen);

    /// <summary>Digitized effects (g_Sound.nDigitized — read by the core).</summary>
    [DllImport(Lib)]
    internal static extern void a800_set_sound_digitized([MarshalAs(UnmanagedType.I1)] bool on);

    [DllImport(Lib)]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool a800_get_sound_digitized();

    /// <summary>Save the core's own screenshot (PNG, correct orientation) to
    /// <paramref name="path"/>. Non-zero on success.</summary>
    [DllImport(Lib)]
    internal static extern int a800_debug_save_screenshot([MarshalAs(UnmanagedType.LPStr)] string path);

    /// <summary>Full-bus read (hardware registers included), for the cheat dialog.</summary>
    [DllImport(Lib)]
    internal static extern int a800_debug_peek_raw(int addr);

    /// <summary>Bus write honouring MEMORY attribs; RAM only, like the original cheats.</summary>
    [DllImport(Lib)]
    internal static extern void a800_debug_poke(int addr, int value);

    /// <summary>6502 monitor bridge. run blocks until "q"; read
    /// returns bytes / 0 = EOF / -2 = bridge not up yet.</summary>
    [DllImport(Lib)]
    internal static extern int a800_monitor_run();

    [DllImport(Lib, CharSet = CharSet.Ansi)]
    internal static extern int a800_monitor_send(string line);

    [DllImport(Lib)]
    internal static extern int a800_monitor_read(byte[] buffer, int maxlen);

    [DllImport(Lib)]
    internal static extern void a800_monitor_close_bridge();

    [DllImport(Lib)]
    internal static extern void a800_monitor_close_reader();

    /// <summary>CPU exception flag ("Atari crashed"), test and clear.</summary>
    [DllImport(Lib)]
    internal static extern int a800_debug_cim_test_clear();

    // ---- Disk drives, drive 0-7 ----
    /// <summary>0 off, 1 no disk, 2 read-only, 3 read-write.</summary>
    [DllImport(Lib)]
    internal static extern int a800_get_drive_status(int drive);

    [DllImport(Lib)]
    internal static extern int a800_get_drive_filename(int drive, System.Text.StringBuilder buf, int buflen);

    [DllImport(Lib)]
    internal static extern int a800_disk_dismount(int drive);

    [DllImport(Lib)]
    internal static extern int a800_drive_active(int drive);

    [DllImport(Lib)]
    internal static extern ulong a800_sectors_read();

    [DllImport(Lib)]
    internal static extern ulong a800_sectors_written();

    [DllImport(Lib)]
    internal static extern void a800_reset_sector_counters();

    // ---- P: host-dir hard disks, slot 0-3 ----
    [DllImport(Lib)]
    internal static extern int a800_get_h_dir(int slot, System.Text.StringBuilder buf, int buflen);

    [DllImport(Lib)]
    internal static extern int a800_set_h_dir(int slot, [MarshalAs(UnmanagedType.LPStr)] string? dir);

    [DllImport(Lib)]
    internal static extern int a800_get_h_read_only();

    [DllImport(Lib)]
    internal static extern void a800_set_h_read_only(int on);

    /// <summary>Mounted image path of a drive, or "" when no disk is in.</summary>
    internal static string GetDriveFilename(int drive)
    {
        var sb = new System.Text.StringBuilder(1024);
        return a800_get_drive_filename(drive, sb, sb.Capacity) != 0 ? sb.ToString() : "";
    }

    internal static string GetHDir(int slot)
    {
        var sb = new System.Text.StringBuilder(1024);
        a800_get_h_dir(slot, sb, sb.Capacity);
        return sb.ToString();
    }
}