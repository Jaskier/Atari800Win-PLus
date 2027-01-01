using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Input;
using Atari800.NET.Emulator;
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
using HK = Atari800.NET.Emulator.KeyBindings;
using Deco = Avalonia.Controls.WindowDecorations;

namespace Atari800.NET;

/// <summary>
/// GUI shell only. Everything that talks to the emulator core goes through the
/// Emulator/ classes: EmulatorNetCore (the sole A800Native mediator), FrameLoop,
/// FramebufferDisplay, KeyboardInput, MouseCapture.
/// </summary>
public partial class MainWindow : Window, ICommand
{
    private FramebufferDisplay? _display;

    public MainWindow()
    {
        SettingsService.Load();
        var st = SettingsService.Current;
        PerformanceDialog.ApplyStartupPriority();
        Width = st.WindowWidth;
        Height = st.WindowHeight;
        if (st.WindowX != int.MinValue) Position = new PixelPoint(st.WindowX, st.WindowY);
        if (st.WindowMaximized) WindowState = WindowState.Maximized;

        InitializeComponent();
        FileAssocItem.IsVisible = FileAssociations.Supported; // reg.exe HKCU is Windows-only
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
        SyncArtifactingChecks();
        SyncSoundToggleChecks();
        SyncCrashChecks();
        StatusIndicators.IsVisible = st.ShowStatusIndicators;

        FrameLoop.FullSpeed = st.FullSpeed;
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
            ReleaseMouseCapture(); // Alt-Tab releases the captured mouse (F12 re-captures)
            if (SettingsService.Current.PauseOnDeactivated && !FrameLoop.Paused && FrameLoop.IsRunning)
                SetPaused(true);
            if (SettingsService.Current.StopWhenInactive && FrameLoop.IsRunning)
            {
                _stoppedByInactive = true;
                StopFrameLoop();
            }
        };
        Activated += (_, _) =>
        {
            if (!_stoppedByInactive) return; // resume only what losing focus stopped
            _stoppedByInactive = false;
            StartFrameLoop();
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

        int rc = EmulatorNetCore.Init(romDir);
        if (rc != 0)
        {
            StatusText.Text = $"a800_init failed (code {rc})";
            StartButton.IsEnabled = false;
            return;
        }

        // A first run seeds the settings from the core's own defaults
        // (so the dialogs echo real state); later runs restore what was saved.
        if (SettingsService.IsFresh) { EmulatorNetCore.SyncToSettings(); SettingsService.Save(); }
        EmulatorNetCore.ApplySettings();
        ApplyDisplaySettings();

        // Re-mount the disks and hard-disk dirs saved at the end of the last
        // session (Disk drives.. / Hard disks.. windows).
        int restored = EmulatorNetCore.RestoreLastSession();

        // Pre-render one frame so the window isn't black before Start.
        EmulatorNetCore.Step();
        _display = new FramebufferDisplay();
        _display.CopyFromCore();
        ScreenImage.Source = _display.Bitmap;
        ScreenImage.InvalidateVisual();

        // Optional: dump the framebuffer the GUI holds to a PPM (set
        // A800_DUMP_FIRST_FRAME=1) — used to verify the end-to-end video path
        // matches the native a800_test frame.ppm.
        if (Environment.GetEnvironmentVariable("A800_DUMP_FIRST_FRAME") == "1")
            DumpVerificationFrame();

        if (EmulatorNetCore.OsRomPresent())
        {
            StartButton.IsEnabled = true;
            ResetButton.IsEnabled = true;
            StatusText.Text = $"Ready — {EmulatorNetCore.FramebufferWidth}x{EmulatorNetCore.FramebufferHeight} @ {romDir}" +
                (restored > 0 ? $" · {restored} disk(s) restored" : "");

            // A media path passed on the command line (file association, item 38):
            // mount it and start the machine with it.
            foreach (string arg in Environment.GetCommandLineArgs().Skip(1))
                if (File.Exists(arg) && OpenMediaPath(arg))
                {
                    _cliMediaOpened = true;
                    OnStartClick(null, new RoutedEventArgs());
                    if (_cliBootCart) EmulatorNetCore.Boot(1);
                    break;
                }
        }
        else
        {
            StartButton.IsEnabled = false;
            ResetButton.IsEnabled = false;
            StatusText.Text = "ROM files missing — configure paths via Atari → ROM images...";
            if (!SettingsService.IsFresh) new RomMissingDialog(this).Show(); // first run gets the wizard instead
        }

        // First run (no settings.json existed): ROM folder + associations wizard.
        if (SettingsService.IsFresh && !_cliMediaOpened)
            new FirstRunWizard(this).ShowDialog(this);
    }

    /// <summary>Verification mode: cold-start + run 120 frames so the dump captures
    /// the boot screen (comparable to native a800_test's frame.ppm, which runs the
    /// same a800_start + 120 steps).</summary>
    private static void DumpVerificationFrame()
    {
        EmulatorNetCore.Start(coldstart: true);
        for (int i = 0; i < 120; i++) EmulatorNetCore.Step();
        int w = EmulatorNetCore.FramebufferWidth, h = EmulatorNetCore.FramebufferHeight;
        var bgra = EmulatorNetCore.CopyFramebuffer();
        if (bgra == null) return;
        using var fs = File.Create("frame_gui.ppm");
        fs.Write(System.Text.Encoding.ASCII.GetBytes($"P6\n{w} {h}\n255\n"));
        var rgb = new byte[w * h * 3];
        for (int i = 0; i < w * h; i++)
        { rgb[i * 3] = bgra[i * 4 + 2]; rgb[i * 3 + 1] = bgra[i * 4 + 1]; rgb[i * 3 + 2] = bgra[i * 4]; }
        fs.Write(rgb);
    }

    private void OnStartClick(object? sender, RoutedEventArgs e)
    {
        if (!EmulatorNetCore.IsInitialized) return;
        // Resume after Stop: Stop only halts the frame loop — the core stays
        // alive, so booting again here would reboot the machine and lose state
        // (and used to crash: double Atari800_Initialise). Just restart the loop.
        if (!EmulatorNetCore.IsStarted)
        {
            int rc = EmulatorNetCore.Start(coldstart: true);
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
        StartButton.IsEnabled = EmulatorNetCore.IsInitialized;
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
            case "option": EmulatorNetCore.ConsoleKey(4, btn.IsChecked == true); break;
            case "select": EmulatorNetCore.ConsoleKey(2, btn.IsChecked == true); break;
            case "start":  EmulatorNetCore.ConsoleKey(1, btn.IsChecked == true); break;
            case "help":
                // shortcut: AKEY_HELP (0x11) shares the shim's single g_key_code slot
                // with physical typing, so a keystroke while latched drops Help and
                // releasing the latch drops a still-held physical key. Upgrade: per-key
                // state (bitmask) in a800_shim.c when held-key combos are needed.
                EmulatorNetCore.Key(0x11, btn.IsChecked == true); // AKEY_HELP
                break;
        }
    }

    // Atari keyboard RESET key: warm reset, RAM kept — unlike the Emulator-group
    // Reset (full reboot). a800_boot works live: the core re-enters at the reset
    // vector while the frame loop runs, like the real hardware key.
    private void OnAtariResetClick(object? sender, RoutedEventArgs e)
    {
        if (!EmulatorNetCore.IsStarted) { StatusText.Text = "Not started"; return; }
        EmulatorNetCore.Boot(0);
        StatusText.Text = "Atari RESET (warm)";
    }

    private void OnPauseClick(object? sender, RoutedEventArgs e) => TogglePause();
    private void OnFullSpeedClick(object? sender, RoutedEventArgs e) => SetFullSpeed(!FrameLoop.FullSpeed);
    private void OnRestartClick(object? sender, RoutedEventArgs e) => Reboot(cold: true);

    private void OnPauseDeactClick(object? sender, RoutedEventArgs e)
        => SettingsService.Current.PauseOnDeactivated = PauseDeactItem.IsChecked;

    private void TogglePause()
    {
        if (!FrameLoop.IsRunning) { StatusText.Text = "Nothing running to pause"; return; }
        SetPaused(!FrameLoop.Paused);
    }

    private void SetPaused(bool paused)
    {
        if (FrameLoop.Paused == paused) return;
        FrameLoop.Paused = paused;
        if (paused)
        {
            // A key held when the pause hit would otherwise stay stuck down.
            EmulatorNetCore.ReleaseHeldKeys();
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
        FrameLoop.FullSpeed = on;
        SettingsService.Current.FullSpeed = on;
        FullSpeedItem.IsChecked = on;
        StatusText.Text = on ? "Full speed (uncapped)" : "Normal speed";
    }

    private void UpdateRunMenuChecks()
    {
        PauseItem.IsChecked = FrameLoop.Paused && FrameLoop.IsRunning;
        FullSpeedItem.IsChecked = FrameLoop.FullSpeed;
        PauseDeactItem.IsChecked = SettingsService.Current.PauseOnDeactivated;
        StopInactItem.IsChecked = SettingsService.Current.StopWhenInactive;
        ConfirmExitItem.IsChecked = SettingsService.Current.ConfirmOnExit;
    }

    // ---- menu handlers -------------------------------------------

    private void OnExitClick(object? sender, RoutedEventArgs e) => Close();

    // ---- exit confirm / tray / clear settings -----------------

    private bool _exitConfirmed;
    private bool _stoppedByInactive;
    private bool _cliMediaOpened;

    /// <summary>Tray "Exit": leave without the confirm dialog.</summary>
    public void ForceExit()
    {
        _exitConfirmed = true;
        Close();
    }

    private void OnStopInactClick(object? sender, RoutedEventArgs e) =>
        SettingsService.Current.StopWhenInactive = StopInactItem.IsChecked == true;

    private void OnConfirmExitClick(object? sender, RoutedEventArgs e) =>
        SettingsService.Current.ConfirmOnExit = ConfirmExitItem.IsChecked == true;

    private async void OnClearSettingsClick(object? sender, RoutedEventArgs e)
    {
        if (!await AskConfirmAsync("Clear all settings", "Delete the saved settings and restore the defaults?\nRestart the app to apply them.", "Delete"))
            return;
        SettingsService.DeleteAll();
        UpdateRunMenuChecks();
        StatusText.Text = "Settings cleared — restart the app to apply defaults";
    }

    private async Task AskConfirmAndExitAsync()
    {
        if (await AskConfirmAsync("Exit", "Exit Atari800.NET?", "Exit"))
            ForceExit();
    }

    /// <summary>Two-choice modal (Avalonia ships no MessageBox).</summary>
    private Task<bool> AskConfirmAsync(string title, string message, string yesLabel)
    {
        var tcs = new TaskCompletionSource<bool>();
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center };
        var t = new Window
        {
            Title = title,
            SizeToContent = SizeToContent.Height,
            Width = 360,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var yes = new Button { Content = yesLabel, MinWidth = 90 };
        yes.Click += (_, _) => { tcs.TrySetResult(true); t.Close(); };
        var no = new Button { Content = "Cancel", MinWidth = 90 };
        no.Click += (_, _) => { tcs.TrySetResult(false); t.Close(); };
        row.Children.Add(yes);
        row.Children.Add(no);
        t.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(16),
            Spacing = 14,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                row,
            },
        };
        t.ShowDialog(this);
        return tcs.Task;
    }

    private void OnMachineClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || !EmulatorNetCore.IsInitialized) return;
        if (!int.TryParse(tag, out int machine)) return;
        EmulatorNetCore.MachineType = machine;
        StatusText.Text = $"Machine set to {machine} — press Reset to apply";
    }

    private void OnTvModeClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item || !EmulatorNetCore.IsInitialized) return;
        if (item.Tag is not string tag || !int.TryParse(tag, out int tv)) return;
        EmulatorNetCore.TvMode = tv;
        StatusText.Text = $"TV mode set to {item.Header}";
    }

    private void OnMemorySizeClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item || !EmulatorNetCore.IsInitialized) return;
        if (item.Tag is not string tag || !int.TryParse(tag, out int size)) return;
        EmulatorNetCore.MemorySize = size;
        StatusText.Text = $"Memory size set to {item.Header} — press Reset to apply";
    }

    /// <summary>Refreshes the check marks in the Atari menu from the core's
    /// current machine/TV/memory state (the core can change them outside the menu).</summary>
    private void UpdateAtariMenuChecks()
    {
        if (!EmulatorNetCore.IsInitialized) return;
        string machine = EmulatorNetCore.MachineType.ToString();
        string tv = EmulatorNetCore.TvMode.ToString();
        string memory = EmulatorNetCore.MemorySize.ToString();
        foreach (var item in MachineMenu.Items.OfType<MenuItem>())
            item.IsChecked = (item.Tag as string) == machine;
        foreach (var item in TvMenu.Items.OfType<MenuItem>())
            item.IsChecked = (item.Tag as string) == tv;
        foreach (var item in MemoryMenu.Items.OfType<MenuItem>())
            item.IsChecked = (item.Tag as string) == memory;
    }

    /// <summary>Re-checks ROM availability after the user edits paths in the
    /// ROM images dialog and enables/disables Start + Reset accordingly.</summary>
    internal void RefreshRomAvailability()
    {
        if (!EmulatorNetCore.IsInitialized) return;
        bool ok = EmulatorNetCore.OsRomPresent();
        StartButton.IsEnabled = ok;
        ResetButton.IsEnabled = ok;
        StatusText.Text = ok
            ? "ROM paths OK — press Reset to apply"
            : "ROM file still missing — check the paths in Atari → ROM images...";
    }

    private void OnResetColoursClick(object? sender, RoutedEventArgs e)
    {
        if (!EmulatorNetCore.IsInitialized) return;
        EmulatorNetCore.ResetColours();
        StatusText.Text = "Colours reset";
    }

    // ---- Atari→Options toggles: SIO/H:/P:/R:/BASIC/collisions --

    private void OnCoreOptionClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || !EmulatorNetCore.IsInitialized) return;
        switch (tag)
        {
            case "sio": TogglePatch(() => EmulatorNetCore.SioPatch, v => EmulatorNetCore.SioPatch = v, "SIO patch"); break;
            case "h": TogglePatch(() => EmulatorNetCore.HPatch, v => EmulatorNetCore.HPatch = v, "H: hard-disk patch"); break;
            case "p": TogglePatch(() => EmulatorNetCore.PPatch, v => EmulatorNetCore.PPatch = v, "P: printer patch"); break;
            case "r": TogglePatch(() => EmulatorNetCore.RPatch, v => EmulatorNetCore.RPatch = v, "R: TCP/IP patch"); break;
            case "basic": ToggleDisableBasic(); break;
            case "collisions": TogglePatch(() => EmulatorNetCore.CollisionsEnabled, v => EmulatorNetCore.CollisionsEnabled = v, "Collisions"); break;
        }
        UpdateCoreOptionChecks();
    }

    private void TogglePatch(Func<bool> get, Action<bool> set, string name)
    {
        bool on = !get();
        set(on);
        StatusText.Text = $"{name} {(on ? "enabled" : "disabled")}";
    }

    /// <summary>The old app rebooted on this toggle (MS_REBOOT_WHEN_BASIC):
    /// BASIC mapping is baked in while the OS initialises.</summary>
    private void ToggleDisableBasic()
    {
        bool on = !EmulatorNetCore.DisableBasic;
        EmulatorNetCore.DisableBasic = on;
        Reboot(cold: true);
        StatusText.Text = on ? "BASIC disabled — rebooted" : "BASIC enabled — rebooted";
    }

    private void UpdateCoreOptionChecks()
    {
        if (!EmulatorNetCore.IsInitialized) return;
        SioPatchItem.IsChecked = EmulatorNetCore.SioPatch;
        HPatchItem.IsChecked = EmulatorNetCore.HPatch;
        PPatchItem.IsChecked = EmulatorNetCore.PPatch;
        RPatchItem.IsChecked = EmulatorNetCore.RPatch;
        DisableBasicItem.IsChecked = EmulatorNetCore.DisableBasic;
        // The item means "Collisions disabled", hence the negation.
        CollisionsItem.IsChecked = !EmulatorNetCore.CollisionsEnabled;
    }

    private void OnAboutClick(object? sender, RoutedEventArgs e)
        => StatusText.Text = "Atari800 .NET — Avalonia front-end for the Atari800 C core";

    private void OnDisplayDialogClick(object? sender, RoutedEventArgs e)
        => new DisplayDialog(this).Show();

    private void OnSoundDialogClick(object? sender, RoutedEventArgs e)
    {
        var dlg = new SoundDialog();
        // The dialog writes the live values back on close — refresh the ticks.
        dlg.Closed += (_, _) => SyncSoundToggleChecks();
        dlg.Show();
    }

    private void OnJoystickDialogClick(object? sender, RoutedEventArgs e)
        => new JoystickDialog().Show();

    private void OnKeyboardDialogClick(object? sender, RoutedEventArgs e)
        => new KeyboardDialog().Show();

    private void OnMouseDialogClick(object? sender, RoutedEventArgs e)
    {
        // MouseDialog persists itself on close; here we only drop a live capture
        // whose device was just switched to None.
        var d = new MouseDialog();
        d.Closed += (_, _) => { if (EmulatorNetCore.MouseMode == 0) SetMouseCaptured(false); };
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
        EmulatorNetCore.EjectAllDisks();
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
        var topLevel = GetTopLevel(this);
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
        int result = EmulatorNetCore.OpenFile(path, reboot, diskno, false);
        StatusText.Text = result > 0
            ? $"Mounted {Path.GetFileName(path)} (type {result})"
            : $"Failed to mount {Path.GetFileName(path)}";
    }

    private async void OnOpenRomClick(object? sender, RoutedEventArgs e)
    {
        // Boot choice only matters while the machine runs; a stopped machine boots on Start.
        int boot = EmulatorNetCore.IsStarted ? await AskBootAsync("the ROM", 2) : 2;
        if (boot < 0) { StatusText.Text = "Open ROM cancelled"; return; }
        await MountFileAsync("Open ROM", RomPatterns, reboot: boot == 2, diskno: 0);
        if (boot == 1 && EmulatorNetCore.IsStarted) EmulatorNetCore.Boot(0);
    }

    private async void OnOpenCartClick(object? sender, RoutedEventArgs e)
    {
        var topLevel = GetTopLevel(this);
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

        int size = EmulatorNetCore.CartInsert(path);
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
        int type = EmulatorNetCore.CartType;
        if (size > 0)
        {
            // Raw image whose size alone does not identify the hardware: ask,
            // like the Win32 AttachCartridge -> CartridgeTypeDlg path.
            var dlg = new CartridgeTypeDialog(size, type);
            await dlg.ShowDialog(this);
            if (dlg.Result < 0)
            {
                EmulatorNetCore.CartRemove();
                StatusText.Text = "Cartridge attach cancelled";
                return;
            }
            type = dlg.Result;
            EmulatorNetCore.CartType = type;
        }
        if (EmulatorNetCore.IsStarted)
        {
            int boot = await AskBootAsync(Path.GetFileName(path), 2);
            if (boot < 0)
            {
                EmulatorNetCore.CartRemove();
                SettingsService.Current.CartFile = "";
                SettingsService.Current.CartType = 0;
                StatusText.Text = "Cartridge attach cancelled";
                return;
            }
            if (boot == 2) EmulatorNetCore.Boot(1);
            else if (boot == 1) EmulatorNetCore.Boot(0);
        }
        SettingsService.Current.CartFile = path;
        SettingsService.Current.CartType = type;
        StatusText.Text = $"Cartridge attached: {EmulatorNetCore.CartTypeName(type)}";
    }

    private void OnDetachCartClick(object? sender, RoutedEventArgs e)
    {
        EmulatorNetCore.CartRemove();
        SettingsService.Current.CartFile = "";
        SettingsService.Current.CartType = 0;
        StatusText.Text = "Cartridge detached - reset to apply";
    }

    internal async Task AttachTapeAsync()
    {
        var topLevel = GetTopLevel(this);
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
        bool ok = EmulatorNetCore.TapeInsert(path) > 0 && EmulatorNetCore.TapePresent;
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
        => SettingsService.Current.AskBootType = AskBootItem.IsChecked;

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

    private void OnOpenDiskClick(object? sender, RoutedEventArgs e)
        => _ = MountDiskAsync();

    // The mount must come after the core's last Atari800_Initialise: every a800_start
    // re-runs it, and SIO_Initialise sets all drives to SIO_OFF (which SIO_Handler
    // ignores), so a disk mounted earlier would be invisible. Hence: fresh init →
    // mount on D1: → cold start, and the disk image boots right away.
    // shortcut: no hot-swap while running; add a mount-only path if ever needed.
    private async Task MountDiskAsync()
    {
        if (!EmulatorNetCore.IsInitialized)
        {
            StatusText.Text = "Initialise the machine first";
            return;
        }
        var topLevel = GetTopLevel(this);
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
        if (EmulatorNetCore.Start(coldstart: false) != 0)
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
        int result = EmulatorNetCore.OpenFile(path, reboot: boot == 2, diskno: 1, false);
        if (boot == 1) EmulatorNetCore.Boot(0);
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
        var topLevel = GetTopLevel(this);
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
        bool ok = EmulatorNetCore.SaveState(file.Path.LocalPath, verbose);
        if (ok) RememberDirectory(file.Path.LocalPath, d => SettingsService.Current.LastStateDir = d);
        StatusText.Text = ok ? "State saved" : "Save failed";
    }

    private async Task LoadStateFlow()
    {
        var topLevel = GetTopLevel(this);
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
        bool ok = EmulatorNetCore.LoadState(files[0].Path.LocalPath);
        if (ok) RememberDirectory(files[0].Path.LocalPath, d => SettingsService.Current.LastStateDir = d);
        StatusText.Text = ok ? "State loaded" : "Load failed";
    }

    private void StartFrameLoop()
    {
        FrameLoop.Paused = false;
        RunLed.Fill = new SolidColorBrush(Color.FromRgb(0x3D, 0xD6, 0x4C));
        RunStateText.Text = "RUN";
        var display = _display!;
        int w = EmulatorNetCore.FramebufferWidth, h = EmulatorNetCore.FramebufferHeight, stride = EmulatorNetCore.FramebufferStride;
        // Callbacks fire on the loop thread; all UI updates hop back via the dispatcher.
        FrameLoop.Start(
            present: buf => Dispatcher.UIThread.Post(() =>
            {
                display.Blit(buf);
                ScreenImage.InvalidateVisual();
                ScreenShader.PushFrame(buf, w, h, stride); // no-op while the shader is off
            }),
            onFps: fps => Dispatcher.UIThread.Post(() =>
            {
                FpsText.Text = $"{fps} fps";
                if (PerfTestOverlay.IsVisible) PerfTestFps.Text = $"{fps} fps";
            }),
            onDriveActivity: (mask, secR, secW) => Dispatcher.UIThread.Post(() => UpdateDriveIndicators(mask, secR, secW)),
            afterStep: () => { if (MouseCapture.Captured) MouseCapture.Poll(); },
            onCrash: OnAtariCrash);
    }

    private void StopFrameLoop()
    {
        RunLed.Fill = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55));
        RunStateText.Text = "STOP";
        FpsText.Text = "";
        FrameLoop.Stop();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e) => KeyboardInput.SendKey(e.Key, e.KeyModifiers, true);
    private void OnKeyUp(object? sender, KeyEventArgs e) => KeyboardInput.SendKey(e.Key, e.KeyModifiers, false);

    private void OnKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F8 && EmulatorNetCore.IsStarted && !EmulatorNetCore.MonitorActive)
        {
            OpenMonitorWindow();
            e.Handled = true; // never reaches the Atari (original used F8 too)
            return;
        }
        if (KeyboardInput.HandleKeyDown(e.Key, e.KeyModifiers))
            e.Handled = true; // do not let Menu treat arrows as focus navigation
    }

    private void OnTextInputTunnel(object? sender, TextInputEventArgs e)
    {
        if (e.Text == null) return;
        bool menuHasFocus = FocusManager.GetFocusedElement() is MenuItem;
        if (KeyboardInput.HandleTextInput(e.Text, menuHasFocus)) e.Handled = true;
    }

    // ---- Mouse capture (state lives in Emulator/MouseCapture) -------

    private void ToggleMouseCapture()
    {
        if (!EmulatorNetCore.IsInitialized) return;
        if (!FrameLoop.IsRunning)
        {
            StatusText.Text = "Start the machine before capturing the mouse";
            return;
        }
        if (EmulatorNetCore.MouseMode == 0)
        {
            StatusText.Text = "Mouse device is off - choose one in Options > Mouse...";
            return;
        }
        SetMouseCaptured(!MouseCapture.Captured);
    }

    private void SetMouseCaptured(bool on)
    {
        if (on && (!EmulatorNetCore.IsInitialized || !FrameLoop.IsRunning)) return;
        string msg = MouseCapture.Set(on, ScreenCenter());
        if (msg.Length == 0) return; // nothing changed
        ScreenImage.Cursor = MouseCapture.Captured
            ? new Cursor(StandardCursorType.None) : Cursor.Default;
        StatusText.Text = msg;
    }

    /// <summary>Screen-image centre in physical screen pixels (UI thread only).</summary>
    private PixelPoint ScreenCenter()
        => ScreenImage.PointToScreen(new Point(ScreenImage.Bounds.Width / 2, ScreenImage.Bounds.Height / 2));

    /// <summary>Alt-Tab / focus loss: release a live capture without touching the cursor.
    /// (Deactivated fires even when nothing was captured; MouseCapture.Set is a no-op then.)</summary>
    private void ReleaseMouseCapture()
    {
        if (!MouseCapture.Captured) return;
        string msg = MouseCapture.Set(false);
        ScreenImage.Cursor = Cursor.Default;
        if (msg.Length > 0) StatusText.Text = msg;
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
        if (!MouseCapture.Captured) return;
        var p = e.GetCurrentPoint(ScreenImage).Properties;
        MouseCapture.SyncButtons(p.IsLeftButtonPressed, p.IsRightButtonPressed);
        e.Handled = true;
    }

    private void OnPointerMovedDeltaTunnel(object? sender, PointerEventArgs e)
    {
        if (!MouseCapture.Captured || !MouseCapture.DeltaMode) return;
        MouseCapture.AccumulateDelta(e.GetPosition(ScreenImage));
    }

    private void OnScreenPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!MouseCapture.Captured) return;
        if (!MouseCapture.DeltaMode)
            MouseCapture.UpdateCenter(ScreenCenter()); // window may have moved/resized — keep the centre fresh
    }

    // ---- Settings persistence, hotkeys, indicators, screenshot ------

    /// <summary>Best-effort "start in last used folder" for file pickers.
    /// Returns null when unset, unknown to the platform, or the picker backend
    /// does not support folder-by-path (then the OS picks the default).</summary>
    /// <summary>Persisted "last folder" resolution for storage pickers.</summary>
    internal async Task<IStorageFolder?> StartFolderAsync(string? dir)
    {
        if (string.IsNullOrEmpty(dir)) return null;
        var sp = GetTopLevel(this)?.StorageProvider;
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

    /// <summary>Restore the display options that live outside the core
    /// (stretch/interpolation) plus the colour controls (no core getters).
    /// Safe only after a800_init (the colour calls reach the core).</summary>
    private void ApplyDisplaySettings()
    {
        var s = SettingsService.Current;
        EmulatorNetCore.PalettePreset = Math.Clamp(s.PalettePreset, 0, 2);
        EmulatorNetCore.SetColours(s.ColourSaturation, s.ColourContrast, s.ColourBrightness, s.ColourGamma);
        SetScreenStretch(s.StretchMode switch
        { 1 => Stretch.Fill, 2 => Stretch.UniformToFill, _ => Stretch.Uniform });
        ApplyScreenEffect(s.ScreenEffect
            ?? ((s.ScalingMode >= 0 ? s.ScalingMode : (s.Interpolation == 1 ? 1 : 0))
                switch { 1 => "smooth", 2 => "scanlines", _ => "sharp" }));
        // Palette levels + external .act and artifacting.
        EmulatorNetCore.SetPaletteLevels(
            Math.Clamp(s.PaletteBlackLevel, 0, 255), Math.Clamp(s.PaletteWhiteLevel, 0, 255));
        if (!string.IsNullOrEmpty(s.PaletteFile)) EmulatorNetCore.LoadPalette(s.PaletteFile);
        EmulatorNetCore.ArtifMode = s.Artifacting;
    }

    // ---- full screen -------------------------------------------------
    private bool _fsWasMaximized;
    private Rect _fsRestoreRect;
    private bool _fsHasRect;

    private void OnToggleFullScreenClick(object? sender, RoutedEventArgs e) => SetFullScreen(FullScreenItem.IsChecked);

    private void ToggleFullScreen() => SetFullScreen(WindowState != WindowState.FullScreen);

    private void SetFullScreen(bool on)
    {
        if (on == (WindowState == WindowState.FullScreen)) { FullScreenItem.IsChecked = on; return; }
        if (on)
        {
            _fsWasMaximized = WindowState == WindowState.Maximized;
            _fsRestoreRect = Bounds; _fsHasRect = true; // for OnClosing while in FS
            WindowDecorations = Deco.None;
            Topmost = true;
            WindowState = WindowState.FullScreen;
        }
        else
        {
            WindowState = _fsWasMaximized ? WindowState.Maximized : WindowState.Normal;
            WindowDecorations = Deco.Full;            Topmost = false;
        }
        // Like the old app: menu and toolbar disappear in full screen.
        MainMenu.IsVisible = !on;
        ToolbarPanel.IsVisible = !on;
        FullScreenItem.IsChecked = on;
        SetStatusText(on ? "Full screen — Alt+Enter returns to window" : "Windowed");
    }

    // ---- artifacting --------------------------------------------------
    private static readonly string[] ArtifactingNames =
        { "off", "blue/brown", "blue/brown 2", "GTIA artifacts", "CTIA artifacts" };

    private void OnArtifactingClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag } && int.TryParse(tag, out int mode))
            SetArtifacting(mode);
    }

    private void SetArtifacting(int mode)
    {
        mode = ((mode % 5) + 5) % 5; // Alt+A cycles past the last mode
        EmulatorNetCore.ArtifMode = mode;
        SettingsService.Current.Artifacting = mode;
        SettingsService.Save();
        SyncArtifactingChecks();
        SetStatusText($"Artifacting: {ArtifactingNames[mode]}");
    }

    private void SyncArtifactingChecks()
    {
        foreach (var item in ArtifactingMenu.Items.OfType<MenuItem>())
            if (item.Tag is string t && int.TryParse(t, out int v))
                item.IsChecked = v == SettingsService.Current.Artifacting;
    }

    // ---- sound stereo / mute (original Alt+O / Alt+U menu items) ----------
    private void OnSoundStereoClick(object? sender, RoutedEventArgs e) => SetSoundStereo(SoundStereoItem.IsChecked == true);
    private void OnSoundMuteClick(object? sender, RoutedEventArgs e)   => SetSoundMuted(SoundMuteItem.IsChecked == true);

    private void SetSoundStereo(bool on)
    {
        EmulatorNetCore.SetSoundStereo(on);
        SettingsService.Current.SoundStereo = on;
        SettingsService.Save();
        SyncSoundToggleChecks();
        SetStatusText($"Stereo sound {(on ? "on" : "off")}");
    }

    private void SetSoundMuted(bool on)
    {
        EmulatorNetCore.SetSoundMuted(on);
        SettingsService.Current.SoundMuted = on;
        SettingsService.Save();
        SyncSoundToggleChecks();
        SetStatusText($"Sound {(on ? "muted" : "unmuted")}");
    }

    private void SyncSoundToggleChecks()
    {
        SoundStereoItem.IsChecked = SettingsService.Current.SoundStereo;
        SoundMuteItem.IsChecked = SettingsService.Current.SoundMuted;
    }

    // ---- Options ▸ Convert -------------------------------

    private async Task<string?> PickConvertOpenAsync(string title, params string[] patterns)
    {
        var topLevel = GetTopLevel(this);
        if (topLevel == null) return null;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType(title) { Patterns = patterns } },
            SuggestedStartLocation = await StartFolderAsync(SettingsService.Current.LastDiskDir)
        });
        return files.Count == 0 ? null : files[0].Path.LocalPath;
    }

    private async Task<string?> PickConvertSaveAsync(string title, string ext, string suggestedName)
    {
        var topLevel = GetTopLevel(this);
        if (topLevel == null) return null;
        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            FileTypeChoices = new[] { new FilePickerFileType(ext.ToUpperInvariant()) { Patterns = new[] { "*." + ext } } },
            SuggestedStartLocation = await StartFolderAsync(SettingsService.Current.LastDiskDir)
        });
        return file?.Path.LocalPath;
    }

    private async void OnConvertRomToCartClick(object? sender, RoutedEventArgs e)
    {
        var src = await PickConvertOpenAsync("Convert ROM to CART", "*.rom", "*.bin");
        if (src == null) return;

        // One matching cart type is auto-selected, otherwise ask (SelectCartType).
        int size = (int)new FileInfo(src).Length;
        var ids = Converters.CartTypeIdsForSize(size / 1024);
        int cartType;
        if (ids.Length == 1) cartType = ids[0];
        else
        {
            var dlg = new CartridgeTypeDialog(size / 1024, 0);
            await dlg.ShowDialog(this);
            if (dlg.Result < 0) { SetStatusText("Convert cancelled"); return; }
            cartType = dlg.Result;
        }

        var dst = await PickConvertSaveAsync("Save CART", "car", Path.ChangeExtension(Path.GetFileName(src), ".car"));
        if (dst == null) { SetStatusText("Convert cancelled"); return; }
        try
        {
            Converters.RomToCart(src, dst, cartType);
            SetStatusText($"Created {Path.GetFileName(dst)}");
        }
        catch (Exception ex) { SetStatusText($"ROM to CART failed: {ex.Message}"); }
    }

    private async void OnConvertXfdClick(object? sender, RoutedEventArgs e)
    {
        var src = await PickConvertOpenAsync("Convert XFD to ATR", "*.xfd");
        if (src == null) return;

        int rc = EmulatorNetCore.XfdOpen(src);
        if (rc == Converters.XfdErrXfdFile || rc == Converters.XfdErrCorrupt)
        {
            EmulatorNetCore.XfdClose();
            SetStatusText(rc == Converters.XfdErrCorrupt ? "The XFD image is corrupt" : "Cannot read the XFD file");
            return;
        }
        try
        {
            int boot = 0;
            if (rc == Converters.XfdQueryBoot) // double density: boot flavour unknown (original asked too)
            {
                var dlg = new XfdBootTypeDialog();
                await dlg.ShowDialog(this);
                if (dlg.Result < 0) { SetStatusText("Convert cancelled"); return; }
                boot = dlg.Result;
            }
            var dst = await PickConvertSaveAsync("Save ATR", "atr", Path.ChangeExtension(Path.GetFileName(src), ".atr"));
            if (dst == null) { SetStatusText("Convert cancelled"); return; }
            rc = EmulatorNetCore.XfdConvert(dst, boot);
            SetStatusText(rc switch
            {
                Converters.XfdOk => $"Created {Path.GetFileName(dst)}",
                Converters.XfdErrAtrFile => "Cannot write the ATR file",
                _ => "Cannot read the XFD file",
            });
        }
        finally { EmulatorNetCore.XfdClose(); }
    }

    private async void OnConvertDcmClick(object? sender, RoutedEventArgs e)
    {
        var src = await PickConvertOpenAsync("Convert DCM to ATR", "*.dcm");
        if (src == null) return;
        var dst = await PickConvertSaveAsync("Save ATR", "atr", Path.ChangeExtension(Path.GetFileName(src), ".atr"));
        if (dst == null) { SetStatusText("Convert cancelled"); return; }
        SetStatusText(EmulatorNetCore.DcmToAtr(src, dst)
            ? $"Created {Path.GetFileName(dst)}"
            : "DCM to ATR failed — not a valid DCM image?");
    }

    private async Task ConvertTextAsync(bool atasciiToAscii)
    {
        var src = await PickConvertOpenAsync(
            atasciiToAscii ? "ATASCII file to convert" : "ASCII file to convert", "*.txt", "*");
        if (src == null) return;
        var dlg = new ConvertCharsetDialog(atasciiToAscii);
        await dlg.ShowDialog(this);
        if (dlg.Result < 0) { SetStatusText("Convert cancelled"); return; }
        var dst = await PickConvertSaveAsync("Save converted text", "txt", Path.GetFileName(src));
        if (dst == null) { SetStatusText("Convert cancelled"); return; }
        try
        {
            await File.WriteAllBytesAsync(dst, Converters.ConvertText(await File.ReadAllBytesAsync(src), atasciiToAscii, dlg.Result));
            SetStatusText($"Created {Path.GetFileName(dst)}");
        }
        catch (Exception ex) { SetStatusText($"Text conversion failed: {ex.Message}"); }
    }

    private void OnConvertAtasciiClick(object? sender, RoutedEventArgs e) => _ = ConvertTextAsync(true);
    private void OnConvertAsciiClick(object? sender, RoutedEventArgs e) => _ = ConvertTextAsync(false);

    // ---- Help ▸ View Emulator Log (Phase 7 item 35) -------------------------

    private void OnViewLogClick(object? sender, RoutedEventArgs e) => new LogWindow().Show();

    // ---- Cheats (Phase 7 item 36) --------------------------------------------

    private DispatcherTimer? _cheatTimer;

    private void OnCheatsClick(object? sender, RoutedEventArgs e)
    {
        var dlg = new CheatDialog();
        dlg.Closed += (_, _) => EnsureCheatTimer();
        dlg.Show(this);
    }

    // ---- 6502 monitor + crash policy (item 37) ------------------------------

    private void OnMonitorClick(object? sender, RoutedEventArgs e)
    {
        if (!EmulatorNetCore.IsStarted) { StatusText.Text = "Start the emulator first"; return; }
        OpenMonitorWindow();
    }

    private void OpenMonitorWindow() => new MonitorWindow().Show(this);

    private void OnFileAssocClick(object? sender, RoutedEventArgs e) =>
        new AssocDialog().ShowDialog(this);

    private bool _cliBootCart;

    /// <summary>Mounts a disk or cartridge given on the command line; the caller
    /// starts the machine afterwards (cartridges also need Boot(1), see _cliBootCart).</summary>
    private bool OpenMediaPath(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".atr" or ".atx" or ".dcm" or ".pro" or ".wb" or ".fdi" or ".imf")
        {
            if (EmulatorNetCore.OpenFile(path, reboot: false, diskno: 1, readOnly: false) != 0) return false;
            _cliBootCart = false;
            StatusText.Text = $"Loading disk {Path.GetFileName(path)}";
            return true;
        }
        if (ext is ".car" or ".rom" or ".bin" or ".a52")
        {
            if (EmulatorNetCore.CartInsert(path) < 0) return false;
            SettingsService.Current.CartFile = path;
            SettingsService.Current.CartType = EmulatorNetCore.CartType;
            _cliBootCart = true;
            StatusText.Text = $"Loading cartridge {Path.GetFileName(path)}";
            return true;
        }
        return false;
    }

    private void OnCrashActionClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag } && int.TryParse(tag, out int v))
        {
            SettingsService.Current.CrashAction = v;
            SettingsService.Save();
        }
    }

    private void SyncCrashChecks()
    {
        int v = SettingsService.Current.CrashAction;
        CrashAskItem.IsChecked = v == 0;
        CrashMonitorItem.IsChecked = v == 1;
        CrashStopItem.IsChecked = v == 2;
    }

    /// <summary>Loop-thread callback: the 6502 took an exception (or Step threw).
    /// Policy lives in Options ▸ When Atari Crashes (Ask / Monitor / Stop).</summary>
    private void OnAtariCrash() => Dispatcher.UIThread.Post(async () =>
    {
        if (!EmulatorNetCore.IsStarted || EmulatorNetCore.MonitorActive) return;
        switch (SettingsService.Current.CrashAction)
        {
            case 1:
                StatusText.Text = "Atari crashed - opening monitor";
                OpenMonitorWindow();
                return;
            case 2:
                StopAfterCrash();
                return;
        }
        int answer = await AskCrashDialogAsync(); // 0 monitor, 1 stop, 2 ignore
        if (answer == 0) OpenMonitorWindow();
        else if (answer == 1) StopAfterCrash();
    });

    private void StopAfterCrash()
    {
        FrameLoop.Stop();
        StartButton.IsEnabled = EmulatorNetCore.IsInitialized;
        StopButton.IsEnabled = false;
        StatusText.Text = "Atari crashed - emulator stopped";
    }

    /// <summary>Minimal three-choice modal (Avalonia ships no MessageBox).</summary>
    private Task<int> AskCrashDialogAsync()
    {
        var tcs = new TaskCompletionSource<int>();
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center };
        var t = new Window
        {
            Title = "Atari crashed",
            SizeToContent = SizeToContent.Height,
            Width = 380,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        foreach (var (label, value) in new[] { ("Open _Monitor", 0), ("_Stop Emulator", 1), ("Ignore", 2) })
        {
            int v = value;
            var b = new Button { Content = label, MinWidth = 100 };
            b.Click += (_, _) => { tcs.TrySetResult(v); t.Close(); };
            row.Children.Add(b);
        }
        t.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(16),
            Spacing = 14,
            Children =
            {
                new TextBlock { Text = "The 6502 took an exception - the Atari has crashed.\nWhat should happen?", TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                row,
            },
        };
        t.ShowDialog(this);
        return tcs.Task;
    }

    /// <summary>Cheap continuous pokes, like the original's every-frame patch loop;
    /// started on first dialog close, harmless when no cheat is enabled.</summary>
    private void EnsureCheatTimer()
    {
        if (_cheatTimer != null) return;
        _cheatTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _cheatTimer.Tick += (_, _) => {
            if (!EmulatorNetCore.IsStarted) return;
            foreach (var c in SettingsService.Current.Cheats)
                if (c.Enabled) EmulatorNetCore.Poke(c.Addr, c.Value);
        };
        _cheatTimer.Start();
    }

    // ---- performance test ----------------------------------------------
    private void OnPerfTestClick(object? sender, RoutedEventArgs e) => TogglePerfTest(PerfTestItem.IsChecked);

    private void TogglePerfTest(bool on)
    {
        if (on && PerfTestImage.Source is null) PerfTestImage.Source = BuildTestPattern();
        PerfTestOverlay.IsVisible = on;
        PerfTestItem.IsChecked = on;
        SetStatusText(on ? "Video performance test — fps counted while drawing frames" : "Performance test off");
    }

    /// <summary>320x200 SMPTE bars + grayscale ramp, the classic video test card.</summary>
    private static WriteableBitmap BuildTestPattern()
    {
        const int w = 320, h = 200, bars = h * 3 / 5;
        uint[] palette = { 0xFFFFFFFF, 0xFFFFFF00, 0xFF00FFFF, 0xFF00FF00, 0xFFFF00FF, 0xFFFF0000, 0xFF0000FF, 0xFF000000 };
        var px = new uint[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (y < bars) px[y * w + x] = palette[x * palette.Length / w];
                else { uint g = (uint)(x * 255 / (w - 1)); px[y * w + x] = 0xFF000000u | (g << 16) | (g << 8) | g; }
        var bmp = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        var bytes = new byte[w * h * 4];
        Buffer.BlockCopy(px, 0, bytes, 0, bytes.Length);
        using (var fb = bmp.Lock()) // same write path as FramebufferDisplay.Blit
        {
            if (fb.RowBytes == w * 4)
                Marshal.Copy(bytes, 0, fb.Address, bytes.Length);
            else
                for (int y = 0; y < h; y++)
                    Marshal.Copy(bytes, y * w * 4, fb.Address + y * fb.RowBytes, w * 4);
        }
        return bmp;
    }

    // ---- print screen ---------------------------------------------------
    // Avalonia has no printer API: hand the PNG to the shell's default print handler.
    private void OnPrintScreenClick(object? sender, RoutedEventArgs e)
    {
        if (!EmulatorNetCore.IsInitialized) { SetStatusText("Print Screen: start the emulator first"); return; }
        var tmp = Path.Combine(Path.GetTempPath(), $"atari800_print_{DateTime.Now:yyyyMMdd_HHmmss}.png");
        if (!EmulatorNetCore.TrySaveScreenshotTo(tmp)) { SetStatusText("Print Screen: could not save the screen image"); return; }
        try
        {
            if (OperatingSystem.IsWindows())
                Process.Start(new ProcessStartInfo(tmp) { Verb = "print", UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo("xdg-open", $"\"{tmp}\"") { UseShellExecute = false });
            SetStatusText($"Print Screen: {Path.GetFileName(tmp)} sent to the default printer");
        }
        catch (Exception ex) { SetStatusText($"Print Screen: {ex.Message} (file kept: {tmp})"); }
    }

    /// <summary>Warm (F5) / cold (Shift+F5) restart — replicates
    /// ID_ATARI_WARMSTART / ID_ATARI_COLDSTART from the old accelerator table.</summary>
    private void Reboot(bool cold)
    {
        if (!EmulatorNetCore.IsInitialized) return;
        StopFrameLoop();
        int rc = EmulatorNetCore.Start(coldstart: cold);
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

    /// <summary>F10 screenshot via the core PNG writer (path choice lives in EmulatorNetCore).</summary>
    private void DoScreenshot()
    {
        if (!EmulatorNetCore.TrySaveScreenshot(out string path))
        {
            StatusText.Text = path; // failure message from the core layer
            return;
        }
        StatusText.Text = $"Screenshot saved: {path}";
    }

    private void ApplyIndicators()
    {
        bool on = IndicatorsItem.IsChecked;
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
            case "siopatch": if (EmulatorNetCore.IsInitialized) TogglePatch(() => EmulatorNetCore.SioPatch, v => EmulatorNetCore.SioPatch = v, "SIO patch"); return;
            case "collisions": if (EmulatorNetCore.IsInitialized) TogglePatch(() => EmulatorNetCore.CollisionsEnabled, v => EmulatorNetCore.CollisionsEnabled = v, "Collisions"); UpdateCoreOptionChecks(); return;
            case "pause": TogglePause(); return;
            case "fullspeed": SetFullSpeed(!FrameLoop.FullSpeed); return;
            case "warmstart": Reboot(cold: false); return;
            case "coldstart": Reboot(cold: true); return;
            case "screenshot": DoScreenshot(); return;
            case "fullscreen": ToggleFullScreen(); return;
            case "artifacting": SetArtifacting(SettingsService.Current.Artifacting + 1); return;
            case "stereo": SetSoundStereo(!(SettingsService.Current.SoundStereo)); return;
            case "mute": SetSoundMuted(!(SettingsService.Current.SoundMuted)); return;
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
                StatusText.Text = $"Status indicators {(IndicatorsItem.IsChecked ? "on" : "off")}";
                return;
            default:
                string phase = HK.PlannedFor(command);
                StatusText.Text = phase.Length > 0
                    ? $"{HK.Label(command)} — planned for {phase}"
                    : $"Unknown command: {command}";
                return;
        }
    }

    private void OnClosing(object? sender, Avalonia.Controls.WindowClosingEventArgs e)
    {
        if (SettingsService.Current.ConfirmOnExit && !_exitConfirmed)
        {
            e.Cancel = true;
            _ = AskConfirmAndExitAsync();
            return;
        }
        StopFrameLoop();
        // Persist core-owned settings + the window geometry.
        EmulatorNetCore.SyncToSettings();
        var s = SettingsService.Current;
        if (WindowState == WindowState.Normal)
        {
            s.WindowX = Position.X;
            s.WindowY = Position.Y;
            s.WindowWidth = Width;
            s.WindowHeight = Height;
            s.WindowMaximized = false;
        }
        else if (WindowState == WindowState.FullScreen && _fsHasRect)
        {
            // Close while full screen: persist the pre-fullscreen geometry.
            s.WindowX = (int)_fsRestoreRect.X; s.WindowY = (int)_fsRestoreRect.Y;
            s.WindowWidth = _fsRestoreRect.Width; s.WindowHeight = _fsRestoreRect.Height;
            s.WindowMaximized = _fsWasMaximized;
        }
        else s.WindowMaximized = true; // keep the last saved normal bounds untouched

        // Remember the Disk drives.. / Hard disks.. configuration for the next run.
        EmulatorNetCore.PersistSession();
        SettingsService.Save();
        EmulatorNetCore.Shutdown();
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