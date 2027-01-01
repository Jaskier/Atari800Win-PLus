using System;
using System.IO;
using System.Text;
using System.Threading;
using Atari800.NET.Emulator.Native;

namespace Atari800.NET.Emulator;

/// <summary>The single mediator between the GUI and the native core (A800Native P/Invoke).
/// Windows talk to this class; only this class talks to A800Native. Everything here is
/// core-state logic with no UI: lifecycle, framebuffer access, machine/patch settings,
/// media mount/eject, save states, screenshots, session restore/persist and the
/// settings↔core bridge.</summary>
public static class EmulatorNetCore
{
    // ---- lifecycle ---------------------------------------------------------

    public static bool IsInitialized { get; private set; }
    public static bool IsStarted => A800Native.a800_is_started();

    /// <summary>Initialise the core with ROMs from romDir; caches the framebuffer
    /// geometry. Returns the core's code (0 = OK).</summary>
    public static int Init(string romDir)
    {
        int rc = A800Native.a800_init(romDir, null);
        if (rc != 0) return rc;
        FramebufferWidth = A800Native.a800_framebuffer_width();
        FramebufferHeight = A800Native.a800_framebuffer_height();
        FramebufferStride = A800Native.a800_framebuffer_stride();
        _fbPtr = A800Native.a800_get_framebuffer();
        IsInitialized = true;
        return 0;
    }

    public static void Shutdown()
    {
        if (!IsInitialized) return;
        A800Native.a800_shutdown();
        IsInitialized = false;
    }

    public static int Start(bool coldstart) => A800Native.a800_start(coldstart);
    public static void Step() => A800Native.a800_step();

    /// <summary>Re-enter the machine at the reset vector while running:
    /// 0 = warm reset (RAM kept), 1 = cold reset.</summary>
    public static void Boot(int mode) => A800Native.a800_boot(mode);

    /// <summary>TV frame rate the core paces at (49.86 Hz PAL / 59.92 Hz NTSC).</summary>
    public static double FramesPerSecond => A800Native.a800_frames_per_second();

    // ---- framebuffer ---------------------------------------------------------

    public static int FramebufferWidth { get; private set; }
    public static int FramebufferHeight { get; private set; }
    public static int FramebufferStride { get; private set; }

    private static IntPtr _fbPtr;

    /// <summary>Snapshot of the native BGRA framebuffer (loop thread is fine);
    /// null before the core provides one.</summary>
    public static byte[]? CopyFramebuffer()
    {
        if (_fbPtr == IntPtr.Zero) return null;
        var buf = new byte[FramebufferStride * FramebufferHeight];
        System.Runtime.InteropServices.Marshal.Copy(_fbPtr, buf, 0, buf.Length);
        return buf;
    }

    // ---- live input into the emulated machine --------------------------------

    /// <summary>Pull a CONSOL ($D01F) line: masks 4=OPTION, 2=SELECT, 1=START.</summary>
    public static void ConsoleKey(int mask, bool down) => A800Native.a800_consol(mask, down);

    public static void Key(int atariCode, bool down) => A800Native.a800_key(atariCode, down);

    /// <summary>Release whatever key the shim holds — a key held when a pause hits
    /// would otherwise stay stuck down.</summary>
    public static void ReleaseHeldKeys() => A800Native.a800_key(0, false);

    public static void SetJoystick(int port, byte mask) => A800Native.a800_set_joystick(port, mask);

    public static int MouseMode => A800Native.a800_get_mouse_mode();
    public static int MousePort => A800Native.a800_get_mouse_port();
    public static int MouseSpeed => A800Native.a800_get_mouse_speed();
    public static void SetMouse(int port, int mode) => A800Native.a800_set_mouse(port, mode);
    public static void SetMouseSpeed(int speed) => A800Native.a800_set_mouse_speed(speed);

    /// <summary>Core-side capture gate: input.c drops all mouse state without it.</summary>
    public static void SetMouseCapture(bool on) => A800Native.a800_set_mouse_capture(on ? 1 : 0);

    public static void MouseButton(int button, bool down) => A800Native.a800_mouse_button(button, down ? 1 : 0);
    public static void MouseMove(int dx, int dy) => A800Native.a800_mouse_move(dx, dy);

    // ---- machine configuration -------------------------------------------------

    public static int MachineType { get => A800Native.a800_get_machine_type(); set => A800Native.a800_set_machine_type(value); }
    public static int TvMode { get => A800Native.a800_get_tv_mode(); set => A800Native.a800_set_tv_mode(value); }
    public static int MemorySize { get => A800Native.a800_get_memory_size(); set => A800Native.a800_set_memory_size(value); }

    public static bool SioPatch { get => A800Native.a800_get_sio_patch() != 0; set => A800Native.a800_set_sio_patch(value ? 1 : 0); }
    public static bool HPatch { get => A800Native.a800_get_h_patch() != 0; set => A800Native.a800_set_h_patch(value ? 1 : 0); }
    public static bool PPatch { get => A800Native.a800_get_p_patch() != 0; set => A800Native.a800_set_p_patch(value ? 1 : 0); }
    public static bool RPatch { get => A800Native.a800_get_r_patch() != 0; set => A800Native.a800_set_r_patch(value ? 1 : 0); }
    public static bool DisableBasic { get => A800Native.a800_get_disable_basic() != 0; set => A800Native.a800_set_disable_basic(value ? 1 : 0); }
    public static bool CollisionsEnabled { get => A800Native.a800_get_collisions_enabled() != 0; set => A800Native.a800_set_collisions_enabled(value ? 1 : 0); }

    public static void ResetColours() => A800Native.a800_reset_colours();

    public static int PalettePreset { get => A800Native.a800_get_palette_preset(); set => A800Native.a800_set_palette_preset(value); }
    public static void SetColours(double saturation, double contrast, double brightness, double gamma)
        => A800Native.a800_set_colours(saturation, contrast, brightness, gamma);

    /// <summary>ANTIC artifacting mode 0..4 (0 = off), live-switchable.</summary>
    public static int ArtifMode
    {
        get => A800Native.a800_get_artif_mode();
        set => A800Native.a800_set_artif_mode(Math.Clamp(value, 0, 4));
    }

    /// <summary>Palette black/white levels 0..255 + external .act palette.</summary>
    public static void SetPaletteLevels(int black, int white) => A800Native.a800_set_palette_levels(black, white);
    public static void GetPaletteLevels(out int black, out int white) => A800Native.a800_get_palette_levels(out black, out white);
    public static bool LoadPalette(string path) => A800Native.a800_load_palette(path) != 0;
    public static void UnloadPalette() => A800Native.a800_unload_palette();

    public static string? GetRomPath(int kind) => A800Native.a800_get_rom_path(kind);
    public static void SetRomPath(int kind, string path) => A800Native.a800_set_rom_path(kind, path);

    /// <summary>True when the OS ROM file for the current machine exists on disk.
    /// BASIC is optional in the core (MEMORY_have_basic flag, "none" allowed),
    /// so only the machine's OS ROM is required to run.</summary>
    public static bool OsRomPresent()
    {
        int machine = MachineType;
        int osKind = machine switch { 0 => 0, 1 => 1, 3 => 3, _ => 2 };
        string os = GetRomPath(osKind) ?? "";
        return os.Length > 0 && File.Exists(os);
    }

    // ---- media: disks, hard directories, tape, cartridge, states ---------------

    /// <summary>Mount any Atari file; returns the core's type code (>0 = mounted).</summary>
    public static int OpenFile(string path, bool reboot, int diskno, bool readOnly)
        => A800Native.a800_open_file(path, reboot, diskno, readOnly);

    public static void EjectAllDisks()
    {
        for (int d = 0; d < 8; d++) A800Native.a800_disk_dismount(d);
    }

    /// <summary>Core drive status: 2 = mounted read-only, 3 = mounted read-write.</summary>
    public static int DriveStatus(int drive) => A800Native.a800_get_drive_status(drive);
    public static string DriveFilename(int drive) => A800Native.GetDriveFilename(drive);
    public static void SetHDir(int slot, string dir) => A800Native.a800_set_h_dir(slot, dir);
    public static string GetHDir(int slot) => A800Native.GetHDir(slot); // "Off"/"" = empty slot

    public static int TapeInsert(string path) => A800Native.a800_tape_insert(path);
    public static bool TapePresent => A800Native.a800_tape_present() != 0;
    public static string TapeName => A800Native.GetTapeName();

    /// <summary>Insert a cartridge; returns size (>0 = attached, type unknown from size),
    /// or a negative error: -1 cannot open, -2 not a cartridge, -3 bad checksum.</summary>
    public static int CartInsert(string path) => A800Native.a800_cart_insert(path);
    public static int CartType { get => A800Native.a800_cart_type(); set => A800Native.a800_cart_set_type(value); }
    public static void CartRemove() => A800Native.a800_cart_remove();

    public static string CartTypeName(int id)
    {
        foreach (var t in CartTypes.All)
            if (t.Id == id) return t.Name;
        return id == 0 ? "unknown type" : $"type {id}";
    }

    public static bool SaveState(string path, bool verbose) => A800Native.a800_save_state(path, verbose ? 1 : 0) > 0;
    public static bool LoadState(string path) => A800Native.a800_load_state(path) > 0;

    public static void SetSoundStereo(bool on) => A800Native.a800_set_sound_stereo(on);
    public static void SetSoundMuted(bool on)  => A800Native.a800_set_sound_muted(on);

    // ---- converters (Options ▸ Convert) ----------------------------------
    public static bool DcmToAtr(string src, string dst) => A800Native.a800_convert_dcm2atr(src, dst) != 0;
    public static int XfdOpen(string src) => A800Native.a800_convert_xfd_open(src);
    public static int XfdConvert(string dst, int bootType) => A800Native.a800_convert_xfd_convert(dst, bootType);
    public static void XfdClose() => A800Native.a800_convert_xfd_close();

    /// <summary>Current contents of the emulator's log buffer (log.c).</summary>
    public static string GetLog()
    {
        var sb = new StringBuilder(8192);
        A800Native.a800_log_copy(sb, sb.Capacity);
        return sb.ToString();
    }

    // ---- status indicators -------------------------------------------------------

    /// <summary>Bitmask of drives currently active (bit d = drive d).</summary>
    public static int DriveActivityMask()
    {
        int leds = 0;
        for (int d = 0; d < 8; d++)
            if (A800Native.a800_drive_active(d) != 0) leds |= 1 << d;
        return leds;
    }

    public static ulong SectorsRead => A800Native.a800_sectors_read();
    public static ulong SectorsWritten => A800Native.a800_sectors_written();

    // ---- screenshot ----------------------------------------------------------------

    /// <summary>Core PNG writer into the last screenshot folder (or ./Screenshots).
    /// Persists the folder on success. Returns false when either step failed.</summary>
    public static bool TrySaveScreenshot(out string path)
    {
        path = "";
        if (!IsInitialized) return false;
        var s = SettingsService.Current;
        var dir = string.IsNullOrEmpty(s.LastScreenshotDir)
            ? Path.Combine(AppContext.BaseDirectory, "Screenshots") : s.LastScreenshotDir;
        try
        {
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, $"atari800_{DateTime.Now:yyyyMMdd_HHmmss}.png");
        }
        catch { return false; }
        if (!TrySaveScreenshotTo(path)) return false;
        s.LastScreenshotDir = dir;
        SettingsService.Save();
        return true;
    }

    /// <summary>Core PNG writer to an explicit path (Print Screen uses this).</summary>
    public static bool TrySaveScreenshotTo(string path)
        => IsInitialized && A800Native.a800_debug_save_screenshot(path) != 0;

    /// <summary>Cheat pokes: bus write (RAM) and full-bus read for display.</summary>
    public static void Poke(int addr, int value)
    {
        if (IsStarted) A800Native.a800_debug_poke(addr, value);
    }

    public static int PeekBus(int addr)
        => IsStarted ? A800Native.a800_debug_peek_raw(addr) : -1;

    // ---- 6502 monitor (F8) --------------------------------------------------

    /// <summary>True while MONITOR_Run owns the frozen machine state.</summary>
    public static volatile bool MonitorActive;

    /// <summary>Pause the frame loop and start MONITOR_Run on a worker thread.
    /// The monitor exits on its "quit" command; the frame loop then resumes.</summary>
    public static bool OpenMonitorSession()
    {
        if (!IsStarted || MonitorActive) return false;
        MonitorActive = true;
        bool wasPaused = FrameLoop.Paused;
        FrameLoop.Paused = true;
        new Thread(() =>
        {
            try { A800Native.a800_monitor_run(); }
            finally
            {
                A800Native.a800_monitor_close_bridge();
                if (!wasPaused) FrameLoop.Paused = false;
                MonitorActive = false;
            }
        }) { IsBackground = true }.Start();
        return true;
    }

    public static void MonitorSend(string line) => A800Native.a800_monitor_send(line);

    /// <summary>Blocking transcript read: &gt;0 bytes, 0 = EOF, -2 = not up yet.</summary>
    public static int MonitorRead(byte[] buffer) => A800Native.a800_monitor_read(buffer, buffer.Length);

    public static void MonitorCloseReader() => A800Native.a800_monitor_close_reader();

    /// <summary>CPU exception happened since the last call ("Atari crashed").</summary>
    public static bool CimEncountered() => IsStarted && A800Native.a800_debug_cim_test_clear() != 0;

    // ---- settings ↔ core bridge -----------------------------------------------------

    /// <summary>Push persisted settings into the freshly-initialised core. On a
    /// fresh install they were just seeded from the core's defaults, so this is a no-op there.</summary>
    public static void ApplySettings()
    {
        var s = SettingsService.Current;
        SeedMissingRomPaths();
        A800Native.a800_set_machine_type(s.MachineType);
        A800Native.a800_set_tv_mode(s.TvMode);
        A800Native.a800_set_memory_size(s.MemorySize);
        for (int k = 0; k < 5; k++)
            if (!string.IsNullOrEmpty(s.RomPaths[k])) A800Native.a800_set_rom_path(k, s.RomPaths[k]);

        A800Native.a800_set_sound_enabled(s.SoundEnabled);
        A800Native.a800_set_sound_muted(s.SoundMuted);
        A800Native.a800_set_sound_volume(s.SoundVolume);
        A800Native.a800_set_sound_rate(s.SoundRate);
        A800Native.a800_set_sound_stereo(s.SoundStereo);
        A800Native.a800_set_sound_quality(Math.Clamp(s.SoundQuality, 1, 4));
        A800Native.a800_set_sound_digitized(s.SoundDigitized);

        for (int p = 0; p < 4; p++) A800Native.a800_set_joy_autofire(p, s.JoyAutofire[p]);
        A800Native.a800_set_joy_block_opposite(s.JoyBlockOpposite);
        A800Native.a800_set_joy_multijoy(s.JoyMultijoy);
        A800Native.a800_set_joy_5200_calib(s.Joy5200Min, s.Joy5200Center, s.Joy5200Max);
        A800Native.a800_set_mouse(Math.Clamp(s.MousePort, 0, 3), Math.Clamp(s.MouseMode, 0, 9));
        A800Native.a800_set_mouse_speed(Math.Clamp(s.MouseSpeed, 1, 10));

        AtariKeyMap.ArrowMode = (AtariKeyMap.ArrowKeyMode)s.ArrowMode;
        KeyboardTemplateService.Apply(s.KeyboardTemplateFile, s.UseKeyboardTemplate);
    }

    /// <summary>Fills still-empty ROM path slots from the "Rom" folder shipped next
    /// to the exe (canonical names per slot, case-insensitive). User-picked paths
    /// always win; result is persisted so the RomImages dialog shows it.</summary>
    static void SeedMissingRomPaths()
    {
        var s = SettingsService.Current;
        string dir = Path.Combine(AppContext.BaseDirectory, "Rom");
        if (!Directory.Exists(dir)) return;
        // slot order matches a800_set_rom_path: OSA, OSB, XL/XE, 5200, BASIC
        string[] names = { "atariosa.rom", "atariosb.rom", "atarixl.rom", "atari5200.rom", "ataribas.rom" };
        bool changed = false;
        for (int k = 0; k < 5; k++)
        {
            if (!string.IsNullOrEmpty(s.RomPaths[k])) continue;
            foreach (string f in Directory.EnumerateFiles(dir))
                if (string.Equals(Path.GetFileName(f), names[k], StringComparison.OrdinalIgnoreCase))
                { s.RomPaths[k] = f; changed = true; break; }
        }
        if (changed) SettingsService.Save();
    }

    /// <summary>Copy the core-owned state (machine/sound/joystick/ROM/preset/
    /// arrow mode) into the settings model — used to seed defaults on a fresh
    /// install and to persist menu changes made outside the dialogs.</summary>
    public static void SyncToSettings()
    {
        if (!IsInitialized) return;
        var s = SettingsService.Current;
        s.MachineType = A800Native.a800_get_machine_type();
        s.TvMode = A800Native.a800_get_tv_mode();
        s.MemorySize = A800Native.a800_get_memory_size();
        for (int k = 0; k < 5; k++) s.RomPaths[k] = A800Native.a800_get_rom_path(k);
        s.SoundEnabled = A800Native.a800_get_sound_enabled();
        s.SoundMuted = A800Native.a800_get_sound_muted();
        s.SoundVolume = A800Native.a800_get_sound_volume();
        s.SoundRate = A800Native.a800_get_sound_rate();
        s.SoundStereo = A800Native.a800_get_sound_stereo();
        s.SoundQuality = A800Native.a800_get_sound_quality();
        s.SoundDigitized = A800Native.a800_get_sound_digitized();
        for (int p = 0; p < 4; p++) s.JoyAutofire[p] = A800Native.a800_get_joy_autofire(p);
        s.JoyBlockOpposite = A800Native.a800_get_joy_block_opposite();
        s.JoyMultijoy = A800Native.a800_get_joy_multijoy();
        s.Joy5200Min = A800Native.a800_get_joy_5200_min();
        s.Joy5200Center = A800Native.a800_get_joy_5200_center();
        s.Joy5200Max = A800Native.a800_get_joy_5200_max();
        s.MouseMode = A800Native.a800_get_mouse_mode();
        s.MousePort = A800Native.a800_get_mouse_port();
        s.MouseSpeed = A800Native.a800_get_mouse_speed();
        s.PalettePreset = A800Native.a800_get_palette_preset();
        A800Native.a800_get_palette_levels(out int bl, out int wl);
        s.PaletteBlackLevel = bl;
        s.PaletteWhiteLevel = wl;
        s.Artifacting = A800Native.a800_get_artif_mode();
        s.ArrowMode = (int)AtariKeyMap.ArrowMode;
    }

    // ---- last-session restore / persist (Disk drives.. / Hard disks.. windows) ----

    /// <summary>Re-mount the disks, hard-disk dirs, tape and cartridge saved at the
    /// end of the last session. Returns the number of disks restored.</summary>
    public static int RestoreLastSession()
    {
        var st = SettingsService.Current;
        int restored = 0;
        if (st.DiskPaths != null)
            for (int d = 0; d < 8 && d < st.DiskPaths.Length; d++)
            {
                var p = st.DiskPaths[d];
                if (string.IsNullOrEmpty(p) || !File.Exists(p)) continue;
                bool ro = st.DiskReadOnly != null && d < st.DiskReadOnly.Length && st.DiskReadOnly[d];
                if (OpenFile(p, false, d + 1, ro) > 0) restored++;
            }
        if (st.HddDirs != null)
            for (int i = 0; i < 4 && i < st.HddDirs.Length; i++)
            {
                var dir = st.HddDirs[i];
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) SetHDir(i, dir);
            }
        A800Native.a800_set_h_read_only(st.HddReadOnly ? 1 : 0);
        A800Native.a800_set_h_patch(st.HddPatch);

        if (!string.IsNullOrEmpty(st.TapeFile) && File.Exists(st.TapeFile)) TapeInsert(st.TapeFile);
        if (!string.IsNullOrEmpty(st.CartFile) && File.Exists(st.CartFile))
        {
            int cartSize = CartInsert(st.CartFile);
            if (cartSize > 0 && st.CartType != 0) CartType = st.CartType;
        }
        return restored;
    }

    /// <summary>Record mounted disks, H: dirs, tape and cartridge into the settings
    /// model for the next run (the caller saves settings afterwards).</summary>
    public static void PersistSession()
    {
        if (!IsInitialized) return;
        var s = SettingsService.Current;
        var paths = new string[8];
        var ros = new bool[8];
        for (int d = 0; d < 8; d++)
        {
            int drvSt = DriveStatus(d); // 2 RO / 3 RW = mounted
            paths[d] = drvSt is 2 or 3 ? DriveFilename(d) : "";
            ros[d] = drvSt == 2;
        }
        s.DiskPaths = paths;
        s.DiskReadOnly = ros;
        var hdirs = new string[4];
        for (int i = 0; i < 4; i++) hdirs[i] = GetHDir(i); // "Off"/"" = empty slot
        s.HddDirs = hdirs;
        s.HddReadOnly = A800Native.a800_get_h_read_only() != 0;
        s.HddPatch = A800Native.a800_get_h_patch();
        s.TapeFile = TapePresent ? TapeName : "";
        s.CartType = CartType;
        if (s.CartType == 0) s.CartFile = ""; // detach won otherwise
    }
}
