using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Atari800.NET.Native;

namespace Atari800.NET;

public partial class MainWindow : Window
{
    private WriteableBitmap? _bitmap;
    private int _width, _height, _stride;
    private CancellationTokenSource? _cts;
    private Task? _frameTask;
    private bool _initialized;
    private IntPtr _fbPtr;

    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint period);

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Closing += OnClosing;
        AtariMenu.SubmenuOpened += (_, _) => UpdateAtariMenuChecks();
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
            StatusText.Text = $"Ready — {_width}x{_height} @ {romDir}";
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
        int rc = A800Native.a800_start(coldstart: true);
        if (rc != 0)
        {
            StatusText.Text = $"a800_start failed (code {rc})";
            return;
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

    private void OnResetClick(object? sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        StopFrameLoop();
        A800Native.a800_start(coldstart: true);
        StartFrameLoop();
        StatusText.Text = "Running (reset)";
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

    private void OnRomImagesClick(object? sender, RoutedEventArgs e)
        => new RomImagesDialog(this).Show();

    // ---- live screen controls driven by DisplayDialog ---------------------

    /// <summary>Applies a screen stretch mode chosen in the Display dialog.</summary>
    public void SetScreenStretch(Stretch stretch) => ScreenImage.Stretch = stretch;

    /// <summary>Applies a bitmap scaling mode chosen in the Display dialog.</summary>
    public void SetScreenScaling(BitmapInterpolationMode mode)
        => RenderOptions.SetBitmapInterpolationMode(ScreenImage, mode);

    // ---- file dialogs (#21): open/save/load via StorageProvider ----------

    private static readonly string[] RomPatterns =
        { "*.rom", "*.bin", "*.osa", "*.osb", "*.xel", "*.xex", "*.atr", "*.xfd", "*.car", "*.a52", "*.atx", "*.pro" };

    private async Task MountFileAsync(string title, string[] patterns, bool reboot, int diskno)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType(title) { Patterns = patterns } }
        });
        if (files.Count == 0) return;
        var path = files[0].Path.LocalPath;
        int result = A800Native.a800_open_file(path, reboot, diskno, false);
        StatusText.Text = result > 0
            ? $"Mounted {Path.GetFileName(path)} (type {result})"
            : $"Failed to mount {Path.GetFileName(path)}";
    }

    private void OnOpenRomClick(object? sender, RoutedEventArgs e)
        => _ = MountFileAsync("Open ROM", RomPatterns, reboot: true, diskno: 0);

    private void OnOpenCartClick(object? sender, RoutedEventArgs e)
        => _ = MountFileAsync("Open Cartridge", new[] { "*.bin", "*.rom", "*.a52", "*.car", "*.atx" }, reboot: false, diskno: 0);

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
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Disk",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Open Disk") { Patterns = new[] { "*.atr", "*.xfd", "*.dcm", "*.atr.gz", "*.xfd.gz" } } }
        });
        if (files.Count == 0) return;
        var path = files[0].Path.LocalPath;

        StopFrameLoop();
        if (A800Native.a800_start(coldstart: false) != 0)
        {
            StartFrameLoop();
            StatusText.Text = "a800_start failed";
            return;
        }
        int result = A800Native.a800_open_file(path, reboot: true, diskno: 1, false);
        StartFrameLoop();

        StartButton.IsEnabled = false;
        StopButton.IsEnabled = true;
        StatusText.Text = result > 0
            ? $"Mounted {Path.GetFileName(path)} on D1: — cold started"
            : $"Failed to mount {Path.GetFileName(path)}";
    }

    private async void OnSaveStateClick(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save State",
            SuggestedFileName = "state.state",
            FileTypeChoices = new[] { new FilePickerFileType("State") { Patterns = new[] { "*.state" } } }
        });
        if (file == null) return;
        int result = A800Native.a800_save_state(file.Path.LocalPath);
        StatusText.Text = result > 0 ? "State saved" : "Save failed";
    }

    private async void OnLoadStateClick(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Load State",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("State") { Patterns = new[] { "*.state" } } }
        });
        if (files.Count == 0) return;
        int result = A800Native.a800_load_state(files[0].Path.LocalPath);
        StatusText.Text = result > 0 ? "State loaded" : "Load failed";
    }

    private void StartFrameLoop()
    {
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
                while (!token.IsCancellationRequested)
                {
                    A800Native.a800_step();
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
                    });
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

    private void SendKey(Key key, KeyModifiers mods, bool down)
    {
        if (!_initialized) return;
        int scancode = AtariKeyMap.ToAtariScancode(key, mods);
        if (scancode >= 0)
            A800Native.a800_key(scancode, down);
    }

    private void OnClosing(object? sender, EventArgs e)
    {
        StopFrameLoop();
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