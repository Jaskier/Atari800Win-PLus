using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Atari800.NET.Emulator;

/// <summary>
/// Persisted application settings — the .NET replacement for the old app's
/// Windows-registry persistence (WriteRegDWORD/WriteRegString
/// Stored as JSON in %APPDATA%/Atari800.NET/settings.json.
/// Loaded once at startup; saved when a dialog closes or the main window shuts down.
/// </summary>
public class AppSettings
{
    /// <summary>Active cheat pokes (Options > Cheats...), reapplied while running.</summary>
    public List<CheatItem> Cheats { get; set; } = new();

    // ---- window ----
    public double WindowWidth { get; set; } = 720;
    public double WindowHeight { get; set; } = 560;
    public int WindowX { get; set; } = int.MinValue; // int.MinValue = never saved, use default placement
    public int WindowY { get; set; } = int.MinValue;
    public bool WindowMaximized { get; set; }

    // ---- last used directories ("" = unset → platform default) ----
    public string LastRomDir { get; set; } = "";
    public string LastDiskDir { get; set; } = "";
    public string LastStateDir { get; set; } = "";
    public string LastScreenshotDir { get; set; } = "";
    public string LastTapeDir { get; set; } = "";
    public string LastCartDir { get; set; } = "";

    // Tape / cartridge attached at the end of the last run.
    public string TapeFile { get; set; } = "";
    public string CartFile { get; set; } = "";
    public int CartType { get; set; }

    // BootTypeDlg equivalent: ask cold/warm/none when opening bootable media.
    public bool AskBootType { get; set; } = true;

    // Disk / hard-disk configuration from the Disk drives.. and Hard disks..
    // windows: saved on exit, re-mounted on the next launch.
    public string[] DiskPaths { get; set; } = new string[8];
    public bool[] DiskReadOnly { get; set; } = new bool[8];
    public string[] HddDirs { get; set; } = new string[4];
    public bool HddReadOnly { get; set; } = true;
    public int HddPatch { get; set; }

    // ---- display (values the core has no getters for are stored here) ----
    public int StretchMode { get; set; }        // 0 Uniform, 1 Fill, 2 UniformToFill
    public int Interpolation { get; set; }      // 0 None, 1 HighQuality (legacy; see ScalingMode)
    public int ScalingMode { get; set; } = -1;  // legacy; ScreenEffect wins when set. -1 = derive from Interpolation
    public string? ScreenEffect { get; set; }   // "sharp" | "smooth" | "scanlines" | file name in Shaders/

    public int PalettePreset { get; set; }
    public double ColourSaturation { get; set; }
    public double ColourContrast { get; set; }
    public double ColourBrightness { get; set; }
    public double ColourGamma { get; set; }
    public int PaletteBlackLevel { get; set; }          // 0..255
    public int PaletteWhiteLevel { get; set; } = 255;   // 0..255
    public string PaletteFile { get; set; } = "";       // external .act, "" = built-in
    public int Artifacting { get; set; }                // ANTIC mode 0..4

    // ---- machine ----
    public int MachineType { get; set; } = 2;   // 0 OSA, 1 OSB, 2 XL/XE, 3 5200
    public int TvMode { get; set; } = 312;      // 312 PAL, 262 NTSC
    public int MemorySize { get; set; } = 64;

    // ---- ROM paths (slot order = a800_set_rom_path kind: OSA/OSB/XLXE/5200/BASIC) ----
    public string[] RomPaths { get; set; } = new string[5];

    // ---- keyboard / UI ----
    public int ArrowMode { get; set; }
    /// <summary>Keyboard template: file name in &lt;exe&gt;\Keyboard\ (or empty / the built-in name).</summary>
    public string KeyboardTemplateFile { get; set; } = "";
    public bool UseKeyboardTemplate { get; set; }
    public bool ShowStatusIndicators { get; set; } = true;
    public bool FullSpeed { get; set; }
    public bool PauseOnDeactivated { get; set; } = true;
    public bool StopWhenInactive { get; set; }
    public bool ConfirmOnExit { get; set; } = true;

    /// <summary>When the 6502 takes an exception ("Atari crashed", item 37):
    /// 0 = Ask, 1 = open the monitor, 2 = stop the emulator.</summary>
    public int CrashAction { get; set; }
    public int ProcessPriority { get; set; } = 2; // 0 Idle … 5 RealTime

    // ---- sound / joystick (mirrored from the core — it owns the live values) ----
    public bool SoundEnabled { get; set; } = true;
    public bool SoundMuted { get; set; }
    public bool SoundStereo { get; set; }
    public bool SoundDigitized { get; set; } = true;
    public int SoundVolume { get; set; } = 100;
    public int SoundRate { get; set; } = 44100;
    // POKEY synth quality: 1 = classic Ron Fries (fast), 2..4 = mzpokeysnd filter 0..2.
    public int SoundQuality { get; set; } = 2;
    public int[] JoyAutofire { get; set; } = new int[4];
    public bool JoyBlockOpposite { get; set; }
    public bool JoyMultijoy { get; set; }
    // Windows stick id per Atari port (-1 = none); combo in JoystickDialog.
    public int JoyPort0Stick { get; set; } = 0;
    public int JoyPort1Stick { get; set; } = 1;
    public int Joy5200Min { get; set; } = 33;
    public int Joy5200Center { get; set; } = 126;
    public int Joy5200Max { get; set; } = 222;
    // Mouse -> Atari device (INPUT_MOUSE_* 0..9), port 0..3, speed 1..10.
    public int MouseMode { get; set; }
    public int MousePort { get; set; }
    public int MouseSpeed { get; set; } = 3;
}

public static class SettingsService
{
    public static AppSettings Current { get; private set; } = new();

    // Portable: settings live next to the executable (same on Windows and Ubuntu),
    // so the app folder can be copied or shipped as a whole.
    private static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "settings.json");

    // Pre-portable builds used %APPDATA%/Atari800.NET (Windows); carry it over once.
    private static string LegacyFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Atari800.NET", "settings.json");

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    /// <summary>True when no settings file existed at Load() — the caller seeds
    /// core-owned values (machine/sound/joystick) from the core's defaults.</summary>
    public static bool IsFresh { get; private set; }

    public static void Load()
    {
        IsFresh = false; // re-Load() must not report a stale "fresh install"
        try
        {
            if (File.Exists(FilePath))
                Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
            else
            {
                IsFresh = true;
                // One-time migration from the old per-user location (Windows only —
                // ApplicationData is empty on other platforms). Copy, never delete.
                var legacy = LegacyFilePath;
                if (!string.IsNullOrEmpty(legacy) && File.Exists(legacy))
                {
                    try
                    {
                        File.Copy(legacy, FilePath);
                        Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
                        IsFresh = false;
                    }
                    catch { /* keep defaults; a bad copy must not block boot */ }
                }
            }
        }
        catch
        {
            // Corrupt or unreadable file → start from defaults rather than blocking boot.
            Current = new AppSettings();
            IsFresh = true;
        }
        if (Current.RomPaths == null || Current.RomPaths.Length != 5)
            Current.RomPaths = new string[5];
        if (Current.JoyAutofire == null || Current.JoyAutofire.Length != 4)
            Current.JoyAutofire = new int[4];
        // Shipped layout: a relative "Rom" folder next to the exe is the default ROM dir.
        if (string.IsNullOrEmpty(Current.LastRomDir))
        {
            string rom = Path.Combine(AppContext.BaseDirectory, "Rom");
            if (Directory.Exists(rom)) Current.LastRomDir = rom;
        }
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, WriteOptions));
        }
        catch
        {
            // Settings are best-effort; never crash the emulator over a failed write.
        }
    }

    /// <summary>Wipes the saved file and resets to defaults; a restart makes the
    /// running core pick the defaults up ("Clear all settings" menu item).</summary>
    public static void DeleteAll()
    {
        try { File.Delete(FilePath); } catch { }
        Current = new AppSettings();
    }

    /// <summary>Restore factory defaults.</summary>
    public static void Clear()
    {
        Current = new AppSettings();
        Save();
    }
}

/// <summary>One cheat: poke <see cref="Value"/> into RAM <see cref="Addr"/>
/// every tick while enabled (original CheatDlg: address/value/enable).</summary>
public class CheatItem
{
    public int Addr { get; set; }
    public int Value { get; set; }
    public bool Enabled { get; set; } = true;
}
