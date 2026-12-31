using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Atari800.NET.Native;
using HK = Atari800.NET.KeyBindings;

namespace Atari800.NET;

public partial class MainWindow : Window, ICommand
{
    private WriteableBitmap? _bitmap;
    private int _width, _height, _stride;
    private CancellationTokenSource? _cts;
    private Task? _frameTask;
    private bool _initialized;
    private IntPtr _fbPtr;
    private volatile bool _paused;
    private volatile bool _fullSpeed;

    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint period);

    public MainWindow()
    {
        SettingsService.Load();
        var st = SettingsService.Current;
        PerformanceDialog.ApplyStartupPriority();
        Width = st.WindowWidth;
        Height = st.WindowHeight;
        if (st.WindowX != int.MinValue) Position = new PixelPoint(st.WindowX, st.WindowY);
        if (st.WindowMaximized) WindowState = Avalonia.Controls.WindowState.Maximized;

        InitializeComponent();
        BuildShaderFileMenu();
        Loaded += OnLoaded;
        Closing += OnClosing;
        AtariMenu.SubmenuOpened += (_, _) => UpdateAtariMenuChecks();
        CoreOptionsMenu.SubmenuOpened += (_, _) => UpdateCoreOptionChecks();

        // Central hotkey table each gesture runs RunCommand with its id.
        foreach (var b in HK.All)
            KeyBindings.Add(new KeyBinding { Gesture = KeyGesture.Parse(b.Gesture), Command = this, CommandParameter = b.Command });

        IndicatorsItem.IsChecked = st.ShowStatusIndicators;
        AskBootItem.IsChecked = st.AskBootType;
        StatusIndicators.IsVisible = st.ShowStatusIndicators;

        _fullSpeed = st.FullSpeed;
        EmulationMenu.SubmenuOpened += (_, _) => UpdateRunMenuChecks();
        // Menu/focus must never steal keys from the emulated machine: capture
        // KeyDown in the tunnel before Menu can use arrows for focus navigation.
        AddHandler(KeyDownEvent, OnKeyDownTunnel, RoutingStrategies.Tunnel, handledEventsToo: true);
        // Layout-produced characters (AltGr, IME, non-US keyboards) arrive as TextInput;
        // physical-key injection above stays for US positions.
        AddHandler(TextInputEvent, OnTextInputTunnel, RoutingStrategies.Tunnel, handledEventsToo: true);
        // Delta-mode mouse capture (no OS warp): pointer is captured to the Window, so
        // moves past the Image still arrive — accumulate them at the window level.
        AddHandler(PointerMovedEvent, OnPointerMovedDeltaTunnel, RoutingStrategies.Tunnel, handledEventsToo: true);
        BuildAttachMenu();
        // Old Win+ behaviour: losing focus pauses the running machine; it never
        // resumes itself (the user un-pauses with F9 / the menu).
        Deactivated += (_, _) =>
        {
            SetMouseCaptured(false); // Alt-Tab releases the captured mouse (F12 re-captures)
            if (SettingsService.Current.PauseOnDeactivated && !_paused && _cts != null)
                SetPaused(true);
        };
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        // Locate the ROM folder: a "Rom" dir next to the app, or the repo's
        // Distribution/Rom when running from source.
        var romDir = FindRomDir();
        if (romDir == null)
        {
            StatusText.Text = "ROM folder not found (looked for ./Rom and Distribution/Rom)";
            StartButton.IsEnabled = false;
            return;
        }

        int rc = A800Native.a800_init(romDir, null);
        if (rc != 0)
        {
            StatusText.Text = $"a800_init failed (code {rc})";
            StartButton.IsEnabled = false;
            return;
        }

        _width = A800Native.a800_framebuffer_width();
        _height = A800Native.a800_framebuffer_height();
        _stride = A800Native.a800_framebuffer_stride();
        _fbPtr = A800Native.a800_get_framebuffer();
        _initialized = true;

        // A first run seeds the settings from the core's own defaults
        // (so the dialogs echo real state); later runs restore what was saved.
        if (SettingsService.IsFresh) { SyncToSettings(); SettingsService.Save(); }
        ApplySettingsToCore();
        ApplyDisplaySettings();

        // Re-mount the disks and hard-disk dirs saved at the end of the last
        // session (Disk drives.. / Hard disks.. windows).
        var st = SettingsService.Current;
        int restored = 0;
        if (st.DiskPaths != null)
            for (int d = 0; d < 8 && d < st.DiskPaths.Length; d++)
            {
                var p = st.DiskPaths[d];
                if (string.IsNullOrEmpty(p) || !File.Exists(p)) continue;
                bool ro = st.DiskReadOnly != null && d < st.DiskReadOnly.Length && st.DiskReadOnly[d];
                if (A800Native.a800_open_file(p, false, d + 1, ro) > 0) restored++;
            }
        if (st.HddDirs != null)
            for (int i = 0; i < 4 && i < st.HddDirs.Length; i++)
            {
                var dir = st.HddDirs[i];
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) A800Native.a800_set_h_dir(i, dir);
            }
        A800Native.a800_set_h_read_only(st.HddReadOnly ? 1 : 0);
        A800Native.a800_set_h_patch(st.HddPatch);

        // Re-attach last session's tape and cartridge
        if (!string.IsNullOrEmpty(st.TapeFile) && File.Exists(st.TapeFile))
            A800Native.a800_tape_insert(st.TapeFile);
        if (!string.IsNullOrEmpty(st.CartFile) && File.Exists(st.CartFile))
        {
            int cartSize = A800Native.a800_cart_insert(st.CartFile);
            if (cartSize > 0 && st.CartType != 0) A800Native.a800_cart_set_type(st.CartType);
        }

        // Pre-render one frame so the window isn't black before Start.
        A800Native.a800_step();
        _bitmap = new WriteableBitmap(new PixelSize(_width, _height), new Vector(96, 96), PixelFormat.Bgra8888);
        CopyFrameToBitmap();
        ScreenImage.Source = _bitmap;
        ScreenImage.InvalidateVisual();

        // Optional: dump the framebuffer the GUI holds to a PPM (set
        // A800_DUMP_FIRST_FRAME=1) — used to verify the end-to-end video path
        // matches the native a800_test frame.ppm.
        if (Environment.GetEnvironmentVariable("A800_DUMP_FIRST_FRAME") == "1")
        {
            // Verification mode: cold-start + run 120 frames so the dump
            // captures the boot screen (comparable to native a800_test's
            // frame.ppm, which runs the same a800_start + 120 steps).
            A800Native.a800_start(coldstart: true);
            for (int i = 0; i < 120; i++) A800Native.a800_step();
            int len = _stride * _height;
            var bgra = new byte[len];
            Marshal.Copy(_fbPtr, bgra, 0, len);
            using var fs = File.Create("frame_gui.ppm");
            fs.Write(System.Text.Encoding.ASCII.GetBytes($"P6\n{_width} {_height}\n255\n"));
            var rgb = new byte[_width * _height * 3];
            for (int i = 0; i < _width * _height; i++)
            { rgb[i * 3] = bgra[i * 4 + 2]; rgb[i * 3 + 1] = bgra[i * 4 + 1]; rgb[i * 3 + 2] = bgra[i * 4]; }
            fs.Write(rgb);
        }

        if (RomsAvailable())
        {
            StartButton.IsEnabled = true;
            ResetButton.IsEnabled = true;
            StatusText.Text = $"Ready — {_width}x{_height} @ {romDir}" +
                (restored > 0 ? $" · {restored} disk(s) restored" : "");
        }
        else
        {
            StartButton.IsEnabled = false;
            ResetButton.IsEnabled = false;
            StatusText.Text = "ROM files missing — configure paths via Atari → ROM images...";
            new RomMissingDialog(this).Show();
        }
    }

    private void OnStartClick(object? sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        // Resume after Stop: Stop only halts the frame loop — the core stays
        // alive, so booting again here would reboot the machine and lose state
        // (and used to crash: double Atari800_Initialise). Just restart the loop.
        if (!A800Native.a800_is_started())
        {
            int rc = A800Native.a800_start(coldstart: true);
            if (rc != 0)
            {
                StatusText.Text = $"a800_start failed (code {rc})";
                return;
            }
        }
        StartFrameLoop();
        StartButton.IsEnabled = false;
        StopButton.IsEnabled = true;
        StatusText.Text = "Running";
    }

    private void OnStopClick(object? sender, RoutedEventArgs e)
    {
        StopFrameLoop();
        StartButton.IsEnabled = _initialized;
        StopButton.IsEnabled = false;
        StatusText.Text = "Stopped";
    }

    private void OnResetClick(object? sender, RoutedEventArgs e) => Reboot(cold: true);

    // ---- Toolbar "Atari keys" group ------------------------------------
    // ToggleButton handlers: checked = key held down, unchecked = released.
    private void OnAtariKeyToggle(object? sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton btn) return;
        switch (btn.Tag as string)
        {
            // Console keys pull the CONSOL ($D01F) lines: masks match INPUT_CONSOL_*.
            case "option": A800Native.a800_consol(4, btn.IsChecked == true); break;
            case "select": A800Native.a800_consol(2, btn.IsChecked == true); break;
            case "start":  A800Native.a800_consol(1, btn.IsChecked == true); break;
            case "help":
                // shortcut: AKEY_HELP (0x11) shares the shim's single g_key_code slot
                // with physical typing, so a keystroke while latched drops Help and
                // releasing the latch drops a still-held physical key. Upgrade: per-key
                // state (bitmask) in a800_shim.c when held-key combos are needed.
                A800Native.a800_key(0x11, btn.IsChecked == true); // AKEY_HELP
                break;
        }
    }

    // Atari keyboard RESET key: warm reset, RAM kept — unlike the Emulator-group
    // Reset (full reboot). a800_boot works live: the core re-enters at the reset
    // vector while the frame loop runs, like the real hardware key.
    private void OnAtariResetClick(object? sender, RoutedEventArgs e)
    {
        if (!A800Native.a800_is_started()) { StatusText.Text = "Not started"; return; }
        A800Native.a800_boot(0);
        StatusText.Text = "Atari RESET (warm)";
    }

    private void OnPauseClick(object? sender, RoutedEventArgs e) => TogglePause();
    private void OnFullSpeedClick(object? sender, RoutedEventArgs e) => SetFullSpeed(!_fullSpeed);
    private void OnRestartClick(object? sender, RoutedEventArgs e) => Reboot(cold: true);

    private void OnPauseDeactClick(object? sender, RoutedEventArgs e)
        => SettingsService.Current.PauseOnDeactivated = PauseDeactItem.IsChecked;

    private void TogglePause()
    {
        if (_cts == null) { StatusText.Text = "Nothing running to pause"; return; }
        SetPaused(!_paused);
    }

    private void SetPaused(bool paused)
    {
        if (_paused == paused) return;
        _paused = paused;
        if (paused)
        {
            // A key held when the pause hit would otherwise stay stuck down.
            A800Native.a800_key(0, false);
            RunLed.Fill = new SolidColorBrush(Color.FromRgb(0xE8, 0xC0, 0x20));
            RunStateText.Text = "PAUSE";
            FpsText.Text = "";
            StatusText.Text = "Paused";
        }
        else
        {
            RunLed.Fill = new SolidColorBrush(Color.FromRgb(0x3D, 0xD6, 0x4C));
            RunStateText.Text = "RUN";
            StatusText.Text = "Running";
        }
        PauseItem.IsChecked = paused;
    }

    internal void SetFullSpeed(bool on)
    {
        _fullSpeed = on;
        SettingsService.Current.FullSpeed = on;
        FullSpeedItem.IsChecked = on;
        StatusText.Text = on ? "Full speed (uncapped)" : "Normal speed";
    }

    private void UpdateRunMenuChecks()
    {
        PauseItem.IsChecked = _paused && _cts != null;
        FullSpeedItem.IsChecked = _fullSpeed;
        PauseDeactItem.IsChecked = SettingsService.Current.PauseOnDeactivated;
    }

    // ---- menu handlers (#19) -------------------------------------------

    private void OnExitClick(object? sender, RoutedEventArgs e) => Close();

    private void OnMachineClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || !_initialized) return;
        if (!int.TryParse(tag, out int machine)) return;
        A800Native.a800_set_machine_type(machine);
        StatusText.Text = $"Machine set to {machine} — press Reset to apply";
    }

    private void OnTvModeClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item || !_initialized) return;
        if (item.Tag is not string tag || !int.TryParse(tag, out int tv)) return;
        A800Native.a800_set_tv_mode(tv);
        StatusText.Text = $"TV mode set to {item.Header}";
    }

    private void OnMemorySizeClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item || !_initialized) return;
        if (item.Tag is not string tag || !int.TryParse(tag, out int size)) return;
        A800Native.a800_set_memory_size(size);
        StatusText.Text = $"Memory size set to {item.Header} — press Reset to apply";
    }

    /// <summary>Refreshes the check marks in the Atari menu from the core's
    /// current machine/TV/memory state (the core can change them outside the menu).</summary>
    private void UpdateAtariMenuChecks()
    {
        if (!_initialized) return;
        int machine = A800Native.a800_get_machine_type();
        int tv = A800Native.a800_get_tv_mode();
        int memory = A800Native.a800_get_memory_size();
        foreach (var item in MachineMenu.Items.OfType<MenuItem>())
            item.IsChecked = (item.Tag as string) == machine.ToString();
        foreach (var item in TvMenu.Items.OfType<MenuItem>())
            item.IsChecked = (item.Tag as string) == tv.ToString();
        foreach (var item in MemoryMenu.Items.OfType<MenuItem>())
            item.IsChecked = (item.Tag as string) == memory.ToString();
    }

    /// <summary>True when the OS ROM file for the current machine exists on disk.
    /// BASIC is optional in the core (MEMORY_have_basic flag, "none" allowed),
    /// so only the machine's OS ROM is required to run.</summary>
    private bool RomsAvailable()
    {
        int machine = A800Native.a800_get_machine_type();
        int osKind = machine switch { 0 => 0, 1 => 1, 3 => 3, _ => 2 };
        string os = A800Native.a800_get_rom_path(osKind) ?? "";
        return os.Length > 0 && File.Exists(os);
    }

    /// <summary>Re-checks ROM availability after the user edits paths in the
    /// ROM images dialog and enables/disables Start + Reset accordingly.</summary>
    internal void RefreshRomAvailability()
    {
        if (!_initialized) return;
        bool ok = RomsAvailable();
        StartButton.IsEnabled = ok;
        ResetButton.IsEnabled = ok;
        StatusText.Text = ok
            ? "ROM paths OK — press Reset to apply"
            : "ROM file still missing — check the paths in Atari → ROM images...";
    }

    private void OnResetColoursClick(object? sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        A800Native.a800_reset_colours();
        StatusText.Text = "Colours reset";
    }

    // ---- Atari→Options toggles: SIO/H:/P:/R:/BASIC/collisions --

    private void OnCoreOptionClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || !_initialized) return;
        switch (tag)
        {
            case "sio": ToggleSioPatch(); break;
            case "h": SetOption(A800Native.a800_get_h_patch(), A800Native.a800_set_h_patch, "H: hard-disk patch"); break;
            case "p": SetOption(A800Native.a800_get_p_patch(), A800Native.a800_set_p_patch, "P: printer patch"); break;
            case "r": SetOption(A800Native.a800_get_r_patch(), A800Native.a800_set_r_patch, "R: TCP/IP patch"); break;
            case "basic": ToggleDisableBasic(); break;
            case "collisions": ToggleCollisions(); break;
        }
        UpdateCoreOptionChecks();
    }

    private void SetOption(int current, Action<int> setter, string name)
    {
        int on = current == 0 ? 1 : 0;
        setter(on);
        StatusText.Text = $"{name} {(on != 0 ? "enabled" : "disabled")}";
    }

    private void ToggleSioPatch()
    {
        int on = A800Native.a800_get_sio_patch() == 0 ? 1 : 0;
        A800Native.a800_set_sio_patch(on);
        StatusText.Text = $"SIO patch {(on != 0 ? "enabled" : "disabled")}";
    }

    private void ToggleCollisions()
    {
        int en = A800Native.a800_get_collisions_enabled() == 0 ? 1 : 0;
        A800Native.a800_set_collisions_enabled(en);
        StatusText.Text = en != 0 ? "Collisions enabled" : "Collisions disabled";
    }

    /// <summary>The old app rebooted on this toggle (MS_REBOOT_WHEN_BASIC):
    /// BASIC mapping is baked in while the OS initialises.</summary>
    private void ToggleDisableBasic()
    {
        int on = A800Native.a800_get_disable_basic() == 0 ? 1 : 0;
        A800Native.a800_set_disable_basic(on);
        Reboot(cold: true);
        StatusText.Text = on != 0 ? "BASIC disabled — rebooted" : "BASIC enabled — rebooted";
    }

    private void UpdateCoreOptionChecks()
    {
        if (!_initialized) return;
        SioPatchItem.IsChecked = A800Native.a800_get_sio_patch() != 0;
        HPatchItem.IsChecked = A800Native.a800_get_h_patch() != 0;
        PPatchItem.IsChecked = A800Native.a800_get_p_patch() != 0;
        RPatchItem.IsChecked = A800Native.a800_get_r_patch() != 0;
        DisableBasicItem.IsChecked = A800Native.a800_get_disable_basic() != 0;
        CollisionsItem.IsChecked = A800Native.a800_get_collisions_enabled() == 0;
    }

    private void OnAboutClick(object? sender, RoutedEventArgs e)
        => StatusText.Text = "Atari800 .NET — Avalonia front-end for the Atari800 C core";

    private void OnDisplayDialogClick(object? sender, RoutedEventArgs e)
        => new DisplayDialog(this).Show();

    private void OnSoundDialogClick(object? sender, RoutedEventArgs e)
        => new SoundDialog().Show();

    private void OnJoystickDialogClick(object? sender, RoutedEventArgs e)
        => new JoystickDialog().Show();

    private void OnKeyboardDialogClick(object? sender, RoutedEventArgs e)
        => new KeyboardDialog().Show();

    private void OnMouseDialogClick(object? sender, RoutedEventArgs e)
    {
        // MouseDialog persists itself on close; here we only drop a live capture
        // whose device was just switched to None.
        var d = new MouseDialog();
        d.Closed += (_, _) => { if (A800Native.a800_get_mouse_mode() == 0) SetMouseCaptured(false); };
        d.Show();
    }

    private void OnPerformanceClick(object? sender, RoutedEventArgs e)
        => new PerformanceDialog(this).Show();

    private void OnRomImagesClick(object? sender, RoutedEventArgs e)
        => new RomImagesDialog(this).Show();

    // ---- live screen controls driven by DisplayDialog ---------------------

    /// <summary>Applies a screen stretch mode chosen in the Display dialog and records it in the settings</summary>
    public void SetScreenStretch(Stretch stretch)
    {
        ScreenImage.Stretch = stretch;
        SettingsService.Current.StretchMode = stretch switch
        { Stretch.Fill => 1, Stretch.UniformToFill => 2, _ => 0 };
    }

    /// <summary>Applies a bitmap scaling mode chosen in the Display dialog.</summary>
    public void SetScreenScaling(BitmapInterpolationMode mode)
        => ApplyScalingMode(mode == BitmapInterpolationMode.HighQuality ? 1 : 0);

    // ---- disk drives ------------------------------------------------

    private DiskDrivesDialog? _diskDrives;
    private TapeDialog? _tapeDialog;
    private HardDisksDialog? _hardDisks;

    private void BuildAttachMenu()
    {
        for (int n = 1; n <= 8; n++)
        {
            int drive = n;
            var mi = new MenuItem
            {
                Header = $"Drive {n}",
                InputGesture = new KeyGesture(Key.D1 + (n - 1), KeyModifiers.Alt),
            };
            mi.Click += (_, _) => _ = MountFileAsync($"Attach disk to drive {drive}",
                DiskDrivesDialog.DiskPatterns, reboot: false, diskno: drive);
            AttachDriveMenu.Items.Add(mi);
        }
    }

    /// <summary>File-picker + mount for drive 0-7, remembering the last disk folder.</summary>
    internal Task AttachDiskToDrive(int drive0)
        => MountFileAsync($"Attach disk to drive {drive0 + 1}", DiskDrivesDialog.DiskPatterns, reboot: false, diskno: drive0 + 1);

    private void OnDiskDrivesClick(object? sender, RoutedEventArgs e)
    {
        if (_diskDrives != null) { _diskDrives.Activate(); return; }
        _diskDrives = new DiskDrivesDialog();
        _diskDrives.Closed += (_, _) => _diskDrives = null;
        _diskDrives.Show(this);
    }

    private void OnHardDisksClick(object? sender, RoutedEventArgs e)
    {
        if (_hardDisks != null) { _hardDisks.Activate(); return; }
        _hardDisks = new HardDisksDialog();
        _hardDisks.Closed += (_, _) => _hardDisks = null;
        _hardDisks.Show(this);
    }

    private void OnEjectAllClick(object? sender, RoutedEventArgs e) => EjectAllDisks();

    private void EjectAllDisks()
    {
        for (int d = 0; d < 8; d++) A800Native.a800_disk_dismount(d);
        StatusText.Text = "All disks ejected";
    }

    /// <summary>Used by the Boot button in DiskDrivesDialog.</summary>
    public void RequestReboot(bool cold) => Reboot(cold);

    private void UpdateDriveIndicators(int ledMask, ulong sectorsRead, ulong sectorsWritten)
    {
        string leds = "";
        for (int d = 0; d < 8; d++)
            if ((ledMask & (1 << d)) != 0) leds += $"D{d + 1} ";
        DriveActivityText.Text = leds.TrimEnd();
        SectorCountText.Text = $"S {sectorsRead}/{sectorsWritten}";
    }

    // ---- file dialogs (#21): open/save/load via StorageProvider ----------

    private static readonly string[] RomPatterns =
        { "*.rom", "*.bin", "*.osa", "*.osb", "*.xel", "*.xex", "*.atr", "*.xfd", "*.car", "*.a52", "*.atx", "*.pro" };

    private async Task MountFileAsync(string title, string[] patterns, bool reboot, int diskno)    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var options = new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType(title) { Patterns = patterns } },
            SuggestedStartLocation = await StartFolderAsync(SettingsService.Current.LastDiskDir)
        };
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(options);
        if (files.Count == 0) return;
        var path = files[0].Path.LocalPath;
        RememberDirectory(path, d => SettingsService.Current.LastDiskDir = d);
        int result = A800Native.a800_open_file(path, reboot, diskno, false);
        StatusText.Text = result > 0
            ? $"Mounted {Path.GetFileName(path)} (type {result})"
            : $"Failed to mount {Path.GetFileName(path)}";
    }

    private async void OnOpenRomClick(object? sender, RoutedEventArgs e)
    {
        // Boot choice only matters while the machine runs; a stopped machine boots on Start.
        int boot = A800Native.a800_is_started() ? await AskBootAsync("the ROM", 2) : 2;
        if (boot < 0) { StatusText.Text = "Open ROM cancelled"; return; }
        await MountFileAsync("Open ROM", RomPatterns, reboot: boot == 2, diskno: 0);
        if (boot == 1 && A800Native.a800_is_started()) A800Native.a800_boot(0);
    }

    private async void OnOpenCartClick(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Cartridge",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Cartridges") { Patterns = new[] { "*.car", "*.bin", "*.rom", "*.a52", "*.atx" } } },
            SuggestedStartLocation = await StartFolderAsync(SettingsService.Current.LastCartDir)
        });
        if (files.Count == 0) return;
        string path = files[0].Path.LocalPath;
        RememberDirectory(path, d => SettingsService.Current.LastCartDir = d);

        int size = A800Native.a800_cart_insert(path);
        if (size < 0)
        {
            StatusText.Text = size switch
            {
                -1 => $"Cannot open cartridge {Path.GetFileName(path)}",
                -2 => "Not a valid cartridge image",
                -3 => "Cartridge image has a bad checksum",
                _ => $"Cartridge attach failed (code {size})",
            };
            return;
        }
        int type = A800Native.a800_cart_type();
        if (size > 0)
        {
            // Raw image whose size alone does not identify the hardware: ask,
            // like the Win32 AttachCartridge -> CartridgeTypeDlg path.
            var dlg = new CartridgeTypeDialog(size, type);
            await dlg.ShowDialog(this);
            if (dlg.Result < 0)
            {
                A800Native.a800_cart_remove();
                StatusText.Text = "Cartridge attach cancelled";
                return;
            }
            type = dlg.Result;
            A800Native.a800_cart_set_type(type);
        }
        if (A800Native.a800_is_started())
        {
            int boot = await AskBootAsync(Path.GetFileName(path), 2);
            if (boot < 0)
            {
                A800Native.a800_cart_remove();
                SettingsService.Current.CartFile = "";
                SettingsService.Current.CartType = 0;
                StatusText.Text = "Cartridge attach cancelled";
                return;
            }
            if (boot == 2) A800Native.a800_boot(1);
            else if (boot == 1) A800Native.a800_boot(0);
        }
        SettingsService.Current.CartFile = path;
        SettingsService.Current.CartType = type;
        StatusText.Text = $"Cartridge attached: {CartTypeName(type)}";
    }

    private void OnDetachCartClick(object? sender, RoutedEventArgs e)
    {
        A800Native.a800_cart_remove();
        SettingsService.Current.CartFile = "";
        SettingsService.Current.CartType = 0;
        StatusText.Text = "Cartridge detached - reset to apply";
    }

    internal async Task AttachTapeAsync()
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Attach tape",
            AllowMultiple = false,
            // Core accepts .cas (FUJI), raw and .wav; label filter is cosmetic,
            // so offer everything - a wrong file fails honestly in status.
            FileTypeFilter = new[] { new FilePickerFileType("Atari tape images") { Patterns = new[] { "*.cas", "*.a8c", "*.cm", "*.wav", "*.txt" } } },
            SuggestedStartLocation = await StartFolderAsync(SettingsService.Current.LastTapeDir)
        });
        if (files.Count == 0) return;
        string path = files[0].Path.LocalPath;
        RememberDirectory(path, d => SettingsService.Current.LastTapeDir = d);
        bool ok = A800Native.a800_tape_insert(path) > 0 && A800Native.a800_tape_present() != 0;
        StatusText.Text = ok
            ? $"Tape attached: {Path.GetFileName(path)}"
            : $"Failed to attach tape: {Path.GetFileName(path)}";
        // If the control dialog is open, it must grey/un-grey Load tape now too.
        if (_tapeDialog != null) _tapeDialog.Refresh();
    }

    private void OnTapeControlClick(object? sender, RoutedEventArgs e)
    {
        if (_tapeDialog != null) { _tapeDialog.Activate(); return; }
        _tapeDialog = new TapeDialog();
        _tapeDialog.Closed += (_, _) => _tapeDialog = null;
        _tapeDialog.Show(this);
    }

    private void OnAskBootClick(object? sender, RoutedEventArgs e)
        => SettingsService.Current.AskBootType = AskBootItem.IsChecked == true;

    /// <summary>0 none / 1 warm / 2 cold; -1 = user cancelled. With "Ask boot
    /// type" off (Emulation menu) the default for the caller is used silently.</summary>
    private async Task<int> AskBootAsync(string mediaName, int defaultMode)
    {
        if (!SettingsService.Current.AskBootType) return defaultMode;
        var dlg = new BootTypeDialog(mediaName, defaultMode);
        await dlg.ShowDialog(this);
        if (dlg.DontAskAgain && dlg.Result >= 0) SettingsService.Current.AskBootType = false;
        return dlg.Result;
    }

    internal void SetStatusText(string text) => StatusText.Text = text;
    internal void RememberPath(string pickedPath, Action<string> setter) => RememberDirectory(pickedPath, setter);

    private static string CartTypeName(int id)
    {
        foreach (var t in CartTypes.All)
            if (t.Id == id) return t.Name;
        return id == 0 ? "unknown type" : $"type {id}";
    }


    private void OnOpenDiskClick(object? sender, RoutedEventArgs e)
        => _ = MountDiskAsync();

    // The mount must come after the core's last Atari800_Initialise: every a800_start
    // re-runs it, and SIO_Initialise sets all drives to SIO_OFF (which SIO_Handler
    // ignores), so a disk mounted earlier would be invisible. Hence: fresh init →
    // mount on D1: → cold start, and the disk image boots right away.
    // shortcut: no hot-swap while running; add a mount-only path if ever needed.
    private async Task MountDiskAsync()
    {
        if (!_initialized)
        {
            StatusText.Text = "Initialise the machine first";
            return;
        }
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var options = new FilePickerOpenOptions
        {
            Title = "Open Disk",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Open Disk") { Patterns = new[] { "*.atr", "*.xfd", "*.dcm", "*.atr.gz", "*.xfd.gz" } } },
            SuggestedStartLocation = await StartFolderAsync(SettingsService.Current.LastDiskDir)
        };
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(options);
        if (files.Count == 0) return;
        var path = files[0].Path.LocalPath;
        RememberDirectory(path, d => SettingsService.Current.LastDiskDir = d);

        int boot = await AskBootAsync(Path.GetFileName(path), 2);
        StopFrameLoop();
        if (A800Native.a800_start(coldstart: false) != 0)
        {
            StartFrameLoop();
            StatusText.Text = "a800_start failed";
            return;
        }
        if (boot < 0)
        {
            StartFrameLoop();
            StatusText.Text = "Open Disk cancelled - nothing mounted";
            return;
        }
        int result = A800Native.a800_open_file(path, reboot: boot == 2, diskno: 1, false);
        if (boot == 1) A800Native.a800_boot(0);
        StartFrameLoop();

        StartButton.IsEnabled = false;
        StopButton.IsEnabled = true;
        StatusText.Text = result > 0
            ? $"Mounted {Path.GetFileName(path)} on D1:" + (boot == 2 ? " — cold started" : boot == 1 ? " — warm started" : " (not booted)")
            : $"Failed to mount {Path.GetFileName(path)}";
    }

    private void OnSaveStateClick(object? sender, RoutedEventArgs e) => _ = SaveStateFlow(verbose: false);
    private void OnSaveStateVerboseClick(object? sender, RoutedEventArgs e) => _ = SaveStateFlow(verbose: true);
    private void OnLoadStateClick(object? sender, RoutedEventArgs e) => _ = LoadStateFlow();

    private async Task SaveStateFlow(bool verbose)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var options = new FilePickerSaveOptions
        {
            Title = verbose ? "Save State (verbose)" : "Save State",
            SuggestedFileName = "state.state",
            FileTypeChoices = new[] { new FilePickerFileType("State") { Patterns = new[] { "*.state" } } },
            SuggestedStartLocation = await StartFolderAsync(SettingsService.Current.LastStateDir)
        };
        var file = await topLevel.StorageProvider.SaveFilePickerAsync(options);
        if (file == null) return;
        int result = A800Native.a800_save_state(file.Path.LocalPath, verbose ? 1 : 0);
        if (result > 0) RememberDirectory(file.Path.LocalPath, d => SettingsService.Current.LastStateDir = d);
        StatusText.Text = result > 0 ? "State saved" : "Save failed";
    }

    private async Task LoadStateFlow()
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var options = new FilePickerOpenOptions
        {
            Title = "Load State",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("State") { Patterns = new[] { "*.state" } } },
            SuggestedStartLocation = await StartFolderAsync(SettingsService.Current.LastStateDir)
        };
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(options);
        if (files.Count == 0) return;
        int result = A800Native.a800_load_state(files[0].Path.LocalPath);
        if (result > 0) RememberDirectory(files[0].Path.LocalPath, d => SettingsService.Current.LastStateDir = d);
        StatusText.Text = result > 0 ? "State loaded" : "Load failed";
    }

    private void StartFrameLoop()
    {
        _paused = false;
        RunLed.Fill = new SolidColorBrush(Color.FromRgb(0x3D, 0xD6, 0x4C));
        RunStateText.Text = "RUN";
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _frameTask = Task.Run(async () =>
        {
            // Pace at the core's TV rate (49.86 Hz PAL / 59.92 Hz NTSC): the POKEY
            // audio renderer is calibrated to it, so a slower loop starves the audio
            // ring (crackle) and a faster one drifts. Task.Delay can't hold a 16.7 ms
            // period on the default Windows timer (15.6 ms), so raise the timer
            // resolution, sleep most of the period, then spin to the deadline.
            timeBeginPeriod(1);
            try
            {
                long period = (long)(Stopwatch.Frequency / A800Native.a800_frames_per_second());
                var sw = Stopwatch.StartNew();
                long next = 0;
                int fpsFrames = 0; long fpsMark = 0;
                while (!token.IsCancellationRequested)
                {
                    if (_paused)
                    {
                        try { await Task.Delay(25, token); }
                        catch (OperationCanceledException) { break; }
                        continue;
                    }
                    A800Native.a800_step();
                    // Physical gamepads -> Atari ports: stick N ->
                    // port N; the core applies block-opposite/autofire/multijoy.
                    if (OperatingSystem.IsWindows())
                    {
                        // Physical gamepads -> Atari ports (mapping set in Joystick dialog).
                        int gs0 = SettingsService.Current.JoyPort0Stick;
                        int gs1 = SettingsService.Current.JoyPort1Stick;
                        A800Native.a800_set_joystick(0, gs0 < 0 ? (byte)0xFF : Gamepad.ReadMask(gs0));
                        A800Native.a800_set_joystick(1, gs1 < 0 ? (byte)0xFF : Gamepad.ReadMask(gs1));
                    }
                    // Mouse capture: the OS cursor's offset from the screen centre
                    // is this frame's movement (re-centred below).
                    if (_mouseCaptured) PollMouseCapture();
                    // fps counter for the status bar indicators
                    fpsFrames++;
                    if (sw.ElapsedTicks - fpsMark >= Stopwatch.Frequency)
                    {
                        fpsMark = sw.ElapsedTicks;
                        int fps = fpsFrames;
                        fpsFrames = 0;
                        Dispatcher.UIThread.Post(() => FpsText.Text = $"{fps} fps");
                    }
                    // drive activity + sector counters for the status bar
                    if (fpsFrames % 8 == 0)
                    {
                        int leds = 0;
                        for (int d = 0; d < 8; d++)
                            if (A800Native.a800_drive_active(d) != 0) leds |= 1 << d;
                        ulong secR = A800Native.a800_sectors_read();
                        ulong secW = A800Native.a800_sectors_written();
                        Dispatcher.UIThread.Post(() => UpdateDriveIndicators(leds, secR, secW));
                    }
                    // Marshal the native BGRA framebuffer into a managed buffer, then
                    // push the pixels + a repaint onto the UI thread.
                    int len = _stride * _height;
                    var buf = new byte[len];
                    if (_fbPtr != IntPtr.Zero)
                        Marshal.Copy(_fbPtr, buf, 0, len);
                    Dispatcher.UIThread.Post(() =>
                    {
                        BlitFrame(buf);
                        ScreenImage.InvalidateVisual();
                        ScreenShader.PushFrame(buf, _width, _height, _stride); // no-op while the shader is off
                    });
                    if (_fullSpeed) { next = sw.ElapsedTicks; continue; }
                    next += period;
                    long remain = next - sw.ElapsedTicks;
                    if (remain <= 0) { next = sw.ElapsedTicks + period; continue; } // resync after a stall
                    int ms = (int)(remain * 1000 / Stopwatch.Frequency) - 2;
                    if (ms > 0)
                    {
                        try { await Task.Delay(ms, token); }
                        catch (OperationCanceledException) { break; }
                    }
                    while (sw.ElapsedTicks < next && !token.IsCancellationRequested)
                        Thread.SpinWait(128);
                }
            }
            finally { timeEndPeriod(1); }
        }, token);
    }

    private void StopFrameLoop()
    {
        RunLed.Fill = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55));
        RunStateText.Text = "STOP";
        FpsText.Text = "";
        _cts?.Cancel();
        try { _frameTask?.Wait(500); } catch { /* task cancelled */ }
        _cts = null;
        _frameTask = null;
    }

    private void CopyFrameToBitmap()
    {
        if (_bitmap == null || _fbPtr == IntPtr.Zero) return;
        int len = _stride * _height;
        var buf = new byte[len];
        Marshal.Copy(_fbPtr, buf, 0, len);
        BlitFrame(buf);
    }

    /// <summary>Locks the WriteableBitmap framebuffer and copies a BGRA buffer
    /// into it. Avalonia 12 removed <c>WritePixels</c>; <c>Lock()</c> +
    /// <see cref="Marshal.Copy(byte[],int,IntPtr,int)"/> is the write path.
    /// Handles a stride mismatch (Avalonia may pad rows) by copying row-by-row.</summary>
    private void BlitFrame(byte[] buf)
    {
        if (_bitmap == null) return;
        using var fb = _bitmap.Lock();
        if (_stride == fb.RowBytes)
            Marshal.Copy(buf, 0, fb.Address, fb.RowBytes * _height);
        else
            for (int y = 0; y < _height; y++)
                Marshal.Copy(buf, y * _stride, fb.Address + y * fb.RowBytes, _width * 4);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e) => SendKey(e.Key, e.KeyModifiers, true);
    private void OnKeyUp(object? sender, KeyEventArgs e) => SendKey(e.Key, e.KeyModifiers, false);

    private void OnKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        if (!_initialized) return;
        // When a menu (header or open submenu) holds focus its keys belong to the host menu.
        if (this.FocusManager.GetFocusedElement() is MenuItem) return;
        var (key, mods) = (e.Key, e.KeyModifiers);
        if (mods.HasFlag(KeyModifiers.Alt)) return; // menu accelerators (Alt+F, Alt+F10)
        if (HK.IsHotkey(key, mods)) return;
        // Console keys steal F1-F3 from the ATASCII table (matches Win+ behaviour);
        // release rides on the non-tunnelled KeyUp -> SendKey(down: false).
        int consol = key switch { Key.F1 => 4, Key.F2 => 2, Key.F3 => 1, _ => 0 };
        if (consol != 0)
        {
            A800Native.a800_consol(consol, true);
            e.Handled = true;
            return;
        }
        int code = AtariKeyMap.ToAtariScancode(key, mods, out bool viaTemplate);
        if (code < 0) return;
        _lastPhysicalCode = code; // lets OnTextInputTunnel skip the duplicate character
        _templateHandledStroke = viaTemplate; // template key: TextInput must not re-type it
        A800Native.a800_key(code, true);
        e.Handled = true; // do not let Menu treat arrows as focus navigation
    }

    private int _lastPhysicalCode = -1;
    private bool _templateHandledStroke;

    private void OnTextInputTunnel(object? sender, Avalonia.Input.TextInputEventArgs e)
    {
        if (!_initialized || e.Text == null) return;
        if (_templateHandledStroke) { e.Handled = true; return; }
        if (this.FocusManager.GetFocusedElement() is MenuItem) return;
        foreach (var ch in e.Text)
        {
            int code = AtariKeyMap.FromChar(ch);
            if (code < 0 || code == _lastPhysicalCode) continue; // already injected via KeyDown
            A800Native.a800_key(code, true);
            A800Native.a800_key(code, false);
            e.Handled = true;
        }
    }

    private void SendKey(Key key, KeyModifiers mods, bool down)
    {
        if (!down) { _lastPhysicalCode = -1; _templateHandledStroke = false; } // TextInput for this keystroke is done
        if (!_initialized) return;
        if (HK.IsHotkey(key, mods)) return; // host hotkey — keep it out of the emulated Atari keyboard
        // Atari console keys (OPTION/SELECT/START) are not ATASCII — they drive the CONSOL register.
        int consol = key switch
        {
            Key.F1 => 4, // INPUT_CONSOL_OPTION
            Key.F2 => 2, // INPUT_CONSOL_SELECT
            Key.F3 => 1, // INPUT_CONSOL_START
            _ => 0,
        };
        if (consol != 0)
        {
            A800Native.a800_consol(consol, down);
            return;
        }
        int scancode = AtariKeyMap.ToAtariScancode(key, mods);
        if (scancode >= 0)
            A800Native.a800_key(scancode, down);
    }

    // ---- Mouse capture  -------------------------------

    private bool _mouseCaptured;
    private PixelPoint _cursorRestorePos;
    private PixelPoint _mouseCenter; // screen-image centre, physical pixels
    // Fallback when the OS gives no pointer warp (Wayland): relative Avalonia deltas.
    // shortcut: no re-centring, motion clamps at the window edge; upgrade to raw-input
    // portals when Avalonia exposes pointer warp everywhere.
    private bool _deltaMode;
    private Point _relLast;
    private bool _relHasLast;
    private int _relDx, _relDy;

    private void ToggleMouseCapture()
    {
        if (!_initialized) return;
        if (_cts == null)
        {
            StatusText.Text = "Start the machine before capturing the mouse";
            return;
        }
        if (A800Native.a800_get_mouse_mode() == 0)
        {
            StatusText.Text = "Mouse device is off - choose one in Options > Mouse...";
            return;
        }
        SetMouseCaptured(!_mouseCaptured);
    }

    private void SetMouseCaptured(bool on)
    {
        if (_mouseCaptured == on) return;
        if (on && (!_initialized || _cts == null)) return;
        _mouseCaptured = on;
        // Core-side gate: input.c drops all mouse state without IS_CAPTURE_MOUSE.
        A800Native.a800_set_mouse_capture(on ? 1 : 0);
        ScreenImage.Cursor = on ? new Avalonia.Input.Cursor(StandardCursorType.None) : Cursor.Default;
        _deltaMode = false; _relHasLast = false; _relDx = _relDy = 0;
        if (on)
        {
            TrackMouseCenter();
            if (PointerWarp.Available)
            {
                PointerWarp.TryGetPos(out int rx, out int ry);
                _cursorRestorePos = new PixelPoint(rx, ry);
                PointerWarp.Warp(_mouseCenter.X, _mouseCenter.Y);
            }
            else _deltaMode = true; // Wayland etc. — Avalonia relative motion instead
        }
        else
        {
            A800Native.a800_mouse_button(0, 0);
            A800Native.a800_mouse_button(1, 0);
            // no pointer capture in Avalonia 12 — delta mode tracks while the pointer is
            // over the window; motion clamps at the edge (see _deltaMode shortcut note)
            if (PointerWarp.Available)
                PointerWarp.Warp(_cursorRestorePos.X, _cursorRestorePos.Y);
        }
        StatusText.Text = on
            ? _deltaMode ? "Mouse captured (relative mode) - F12 releases" : "Mouse captured - F12 releases"
            : "Mouse released";
    }

    /// <summary>Screen-image centre in physical screen pixels (UI thread only).</summary>
    private void TrackMouseCenter()
        => _mouseCenter = ScreenImage.PointToScreen(new Point(ScreenImage.Bounds.Width / 2, ScreenImage.Bounds.Height / 2));

    /// <summary>Frame-loop half of the capture trick: whatever offset the OS
    /// cursor has from the centre is the movement of this frame; re-centre after.</summary>
    private void PollMouseCapture()
    {
        if (_deltaMode)
        {
            int ddx = _relDx, ddy = _relDy;
            _relDx = _relDy = 0;
            if (ddx != 0 || ddy != 0) A800Native.a800_mouse_move(ddx, ddy);
            return;
        }
        if (!PointerWarp.TryGetPos(out var px, out var py)) return;
        int dx = px - _mouseCenter.X;
        int dy = py - _mouseCenter.Y;
        if (dx != 0 || dy != 0)
        {
            A800Native.a800_mouse_move(dx, dy);
            PointerWarp.Warp(_mouseCenter.X, _mouseCenter.Y);
        }
    }

    private void OnScreenPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // Keep receiving moves past the window edge while grabbing without warp.
        // Delta mode has no OS capture API in Avalonia 12 — window-level PointerMoved
        // tunnel accumulates while the pointer is inside the window.
        ScreenMouseButton(e);
    }
    private void OnScreenPointerReleased(object? sender, PointerReleasedEventArgs e) => ScreenMouseButton(e);

    /// <summary>Sync both mouse-button bits to the current pressed state while
    /// captured (state-sync, not edge — press and release both land here).</summary>
    private void ScreenMouseButton(PointerEventArgs e)
    {
        if (!_mouseCaptured) return;
        var p = e.GetCurrentPoint(ScreenImage).Properties;
        A800Native.a800_mouse_button(0, p.IsLeftButtonPressed ? 1 : 0);
        A800Native.a800_mouse_button(1, p.IsRightButtonPressed ? 1 : 0);
        e.Handled = true;
    }

    private void OnPointerMovedDeltaTunnel(object? sender, PointerEventArgs e)
    {
        if (!_mouseCaptured || !_deltaMode) return;
        var pos = e.GetPosition(ScreenImage);
        if (_relHasLast) { _relDx += (int)(pos.X - _relLast.X); _relDy += (int)(pos.Y - _relLast.Y); }
        _relLast = pos; _relHasLast = true;
    }

    private void OnScreenPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_mouseCaptured) return;
        if (!_deltaMode)
        {
            // Window may have moved/resized between frames — keep the centre fresh.
            TrackMouseCenter();
        }
    }

    // ---- Settings persistence, hotkeys, indicators, screenshot ------

    /// <summary>Best-effort "start in last used folder" for file pickers.
    /// Returns null when unset, unknown to the platform, or the picker backend
    /// does not support folder-by-path (then the OS picks the default).</summary>
    /// <summary>Persisted "last folder" resolution for storage pickers.</summary>
    internal async Task<IStorageFolder?> StartFolderAsync(string? dir)
    {
        if (string.IsNullOrEmpty(dir)) return null;
        var sp = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (sp == null) return null;
        try { return await sp.TryGetFolderFromPathAsync(new Uri(dir)); }
        catch { return null; }
    }

    /// <summary>Store the folder of a picked file as the new "last directory".</summary>
    private static void RememberDirectory(string pickedFilePath, Action<string> setter)
    {
        setter(Path.GetDirectoryName(pickedFilePath) ?? "");
        SettingsService.Save();
    }

    /// <summary>Push persisted settings into the freshly-initialised core. On a
    /// fresh install they were just seeded from the core's defaults, so this is a no-op there.</summary>
    private void ApplySettingsToCore()
    {
        var s = SettingsService.Current;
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

    /// <summary>Copy the core-owned state (machine/sound/joystick/ROM/preset/
    /// arrow mode) into the settings model — used to seed defaults on a fresh
    /// install and to persist menu changes made outside the dialogs.</summary>
    internal void SyncToSettings()
    {
        if (!_initialized) return;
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
        s.ArrowMode = (int)AtariKeyMap.ArrowMode;
    }

    /// <summary>Restore the display options that live outside the core
    /// (stretch/interpolation) plus the colour controls (no core getters).
    /// Safe only after a800_init (the colour calls reach the core).</summary>
    private void ApplyDisplaySettings()
    {
        var s = SettingsService.Current;
        A800Native.a800_set_palette_preset(Math.Clamp(s.PalettePreset, 0, 2));
        A800Native.a800_set_colours(s.ColourSaturation, s.ColourContrast, s.ColourBrightness, s.ColourGamma);
        SetScreenStretch(s.StretchMode switch
        { 1 => Stretch.Fill, 2 => Stretch.UniformToFill, _ => Stretch.Uniform });
        ApplyScreenEffect(s.ScreenEffect
            ?? ((s.ScalingMode >= 0 ? s.ScalingMode : (s.Interpolation == 1 ? 1 : 0))
                switch { 1 => "smooth", 2 => "scanlines", _ => "sharp" }));
    }

    /// <summary>Warm (F5) / cold (Shift+F5) restart — replicates
    /// ID_ATARI_WARMSTART / ID_ATARI_COLDSTART from the old accelerator table.</summary>
    private void Reboot(bool cold)
    {
        if (!_initialized) return;
        StopFrameLoop();
        int rc = A800Native.a800_start(coldstart: cold);
        if (rc != 0)
        {
            StartButton.IsEnabled = true;
            StopButton.IsEnabled = false;
            StatusText.Text = $"a800_start failed (code {rc})";
            return;
        }
        StartFrameLoop();
        StartButton.IsEnabled = false;
        StopButton.IsEnabled = true;
        StatusText.Text = cold ? "Cold start" : "Warm start";
    }

    /// <summary>F10 screenshot via a800_debug_save_screenshot (core PNG writer).</summary>
    private void DoScreenshot()
    {
        if (!_initialized) return;
        var s = SettingsService.Current;
        var dir = string.IsNullOrEmpty(s.LastScreenshotDir)
            ? Path.Combine(AppContext.BaseDirectory, "Screenshots") : s.LastScreenshotDir;
        string path;
        try
        {
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, $"atari800_{DateTime.Now:yyyyMMdd_HHmmss}.png");
        }
        catch { StatusText.Text = "Screenshot: cannot prepare the folder"; return; }
        int rc = A800Native.a800_debug_save_screenshot(path);
        if (rc != 0)
        {
            s.LastScreenshotDir = dir;
            SettingsService.Save();
            StatusText.Text = $"Screenshot saved: {path}";
        }
        else StatusText.Text = "Screenshot failed";
    }

    private void ApplyIndicators()
    {
        bool on = IndicatorsItem.IsChecked == true;
        SettingsService.Current.ShowStatusIndicators = on;
        StatusIndicators.IsVisible = on;
    }

    private void OnScreenshotClick(object? sender, RoutedEventArgs e) => DoScreenshot();

    private void OnToggleIndicatorsClick(object? sender, RoutedEventArgs e)
    {
        ApplyIndicators();
        SettingsService.Save();
    }

    private void OnScalingClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag }) ApplyScalingMode(int.Parse(tag));
        SettingsService.Save();
    }

    // Screen effects found in <exe>\Shaders\*.sksl — name -> source; the folder is
    // user-editable, dropping a file there adds a menu entry on the next start.
    private readonly Dictionary<string, string> _shaderFiles = new();

    /// <summary>Scans the Shaders folder next to the exe and appends a radio entry
    /// per .sksl file to View → Scaling. Files that fail SkSL compilation are shown
    /// disabled with the error as a tooltip (the Skia native lib is loaded already).</summary>
    private void BuildShaderFileMenu()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Shaders");
        if (!Directory.Exists(dir)) return;
        foreach (var file in Directory.GetFiles(dir, "*.sksl").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            string code;
            try { code = File.ReadAllText(file); } catch { continue; }
            var item = new MenuItem
            {
                Header = char.ToUpperInvariant(name[0]) + name[1..],
                ToggleType = MenuItemToggleType.Radio,
                Tag = name,
            };
            item.Click += (_, _) => { ApplyScreenEffect(name); SettingsService.Save(); };
            string? compileError = null;
            try
            {
                using var eff = SkiaSharp.SKRuntimeEffect.CreateShader(code, out var err);
                if (eff is null) compileError = err;
            }
            catch (Exception ex) { compileError = ex.Message; }
            if (compileError is not null)
            {
                item.IsEnabled = false; // stays visible with the reason, but unusable
                ToolTip.SetTip(item, "SkSL error: " + compileError.Split('\n')[0]);
            }
            else _shaderFiles[name] = code;
            ScalingMenu.Items.Add(item);
        }
        ShaderFilesSeparator.IsVisible = _shaderFiles.Count > 0;
    }

    /// <summary>Screen scaling: 0 sharp / 1 smooth (compositor interpolation)
    /// / 2 scanlines through the GPU shader (ScreenShader).</summary>
    private void ApplyScalingMode(int mode) =>
        ApplyScreenEffect(mode switch { 1 => "smooth", 2 => "scanlines", _ => "sharp" });

    /// <summary>The one screen effect in effect: builtin "sharp"/"smooth"/"scanlines"
    /// or a name from the Shaders folder; a deleted file falls back to sharp.</summary>
    private void ApplyScreenEffect(string name)
    {
        if (name != "sharp" && name != "smooth" && name != "scanlines" && !_shaderFiles.ContainsKey(name))
            name = "sharp";
        SettingsService.Current.ScreenEffect = name;
        SettingsService.Current.Interpolation = name == "smooth" ? 1 : 0; // legacy Display-dialog field stays in sync
        string tag = name switch { "sharp" => "0", "smooth" => "1", "scanlines" => "2", _ => name };
        foreach (var item in ScalingMenu.Items.OfType<MenuItem>())
            if (item.Tag is string t) item.IsChecked = t == tag;
        bool shader = tag != "0" && tag != "1";
        if (shader)
            ScreenShader.SetEffect(name == "scanlines" ? ScreenShader.ScanlinesSkSl : _shaderFiles[name]);
        ScreenShader.SetActive(shader);
        ScreenImage.Opacity = shader ? 0 : 1; // Opacity (not IsVisible) keeps the Image hit-testable
        RenderOptions.SetBitmapInterpolationMode(ScreenImage,
            name == "smooth" ? BitmapInterpolationMode.HighQuality : BitmapInterpolationMode.None);
    }

    // MainWindow doubles as the command sink for the hotkey table —
    // every KeyBinding carries its command id as CommandParameter.
    bool ICommand.CanExecute(object? parameter) => true;
    void ICommand.Execute(object? parameter) => RunCommand(parameter as string);
    event EventHandler? ICommand.CanExecuteChanged { add { } remove { } }

    /// <summary>Single entry point for all hotkeys (and their future menu
    /// entries). Commands landing in later phases report their phase.</summary>
    public void RunCommand(string? command)
    {
        switch (command)
        {
            case null: return;
            case "siopatch": if (_initialized) ToggleSioPatch(); return;
            case "collisions": if (_initialized) ToggleCollisions(); return;
            case "pause": TogglePause(); return;
            case "fullspeed": SetFullSpeed(!_fullSpeed); return;
            case "warmstart": Reboot(cold: false); return;
            case "coldstart": Reboot(cold: true); return;
            case "screenshot": DoScreenshot(); return;
            case "capturemouse": ToggleMouseCapture(); return;
            case "savestate": _ = SaveStateFlow(verbose: false); return;
            case "loadstate": _ = LoadStateFlow(); return;
            case "detachdisks": EjectAllDisks(); return;
            case "disk1": case "disk2": case "disk3": case "disk4":
            case "disk5": case "disk6": case "disk7": case "disk8":
                int dn = command[^1] - '0';
                _ = MountFileAsync($"Attach disk to drive {dn}", DiskDrivesDialog.DiskPatterns,
                    reboot: false, diskno: dn);
                return;
            case "turndisk":
                StatusText.Text = "Turn disk: flipping disk sides is not supported by this core";
                return;
            case "indicators":
                IndicatorsItem.IsChecked = !IndicatorsItem.IsChecked;
                ApplyIndicators();
                SettingsService.Save();
                StatusText.Text = $"Status indicators {(IndicatorsItem.IsChecked == true ? "on" : "off")}";
                return;
            default:
                string phase = HK.PlannedFor(command);
                StatusText.Text = phase.Length > 0
                    ? $"{HK.Label(command)} — planned for {phase}"
                    : $"Unknown command: {command}";
                return;
        }
    }

    private void OnClosing(object? sender, EventArgs e)
    {
        StopFrameLoop();
        // Persist core-owned settings + the window geometry.
        SyncToSettings();
        var s = SettingsService.Current;
        if (WindowState == Avalonia.Controls.WindowState.Normal)
        {
            s.WindowX = Position.X;
            s.WindowY = Position.Y;
            s.WindowWidth = Width;
            s.WindowHeight = Height;
            s.WindowMaximized = false;
        }
        else s.WindowMaximized = true; // keep the last normal bounds untouched

        // Remember the Disk drives.. / Hard disks.. configuration for the next run.
        if (_initialized)
        {
            var paths = new string[8];
            var ros = new bool[8];
            for (int d = 0; d < 8; d++)
            {
                int drvSt = A800Native.a800_get_drive_status(d); // 2 RO / 3 RW = mounted
                paths[d] = drvSt is 2 or 3 ? A800Native.GetDriveFilename(d) : "";
                ros[d] = drvSt == 2;
            }
            s.DiskPaths = paths;
            s.DiskReadOnly = ros;
            var hdirs = new string[4];
            for (int i = 0; i < 4; i++) hdirs[i] = A800Native.GetHDir(i); // "Off"/"" = empty slot
            s.HddDirs = hdirs;
            s.HddReadOnly = A800Native.a800_get_h_read_only() != 0;
            s.HddPatch = A800Native.a800_get_h_patch();
            s.TapeFile = A800Native.a800_tape_present() != 0 ? A800Native.GetTapeName() : "";
            s.CartType = A800Native.a800_cart_type();
            if (s.CartType == 0) s.CartFile = ""; // detach won otherwise
        }
        SettingsService.Save();
        if (_initialized)
        {
            A800Native.a800_shutdown();
            _initialized = false;
        }
    }

    private static string? FindRomDir()
    {
        // Next to the executable…
        var nextToApp = Path.Combine(AppContext.BaseDirectory, "Rom");
        if (Directory.Exists(nextToApp)) return nextToApp;
        // …or the repo's Distribution/Rom when running from source.
        var repoRom = Path.Combine(Directory.GetCurrentDirectory(), "Distribution", "Rom");
        if (Directory.Exists(repoRom)) return repoRom;
        // Walk up from the app dir looking for Distribution/Rom (dev layout).
        var dir = AppContext.BaseDirectory;
        for (int i = 0; i < 6 && dir != null; i++)
        {
            var candidate = Path.Combine(dir, "Distribution", "Rom");
            if (Directory.Exists(candidate)) return candidate;
            dir = Path.GetDirectoryName(dir);
        }
        return null;
    }
}