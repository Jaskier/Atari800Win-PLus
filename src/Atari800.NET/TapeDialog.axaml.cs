using System;
using System.IO;
using System.Threading.Tasks;
using Atari800.NET.Emulator;
using Atari800.NET.Emulator.Native;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Atari800.NET;

/// <summary>Cassette panel: attach/new/eject a CAS tape and watch the
/// motor, transfer mode and block position. The motor is driven by the emulated
/// computer (LOAD/SAVE"",8:), not by this window — like the Win32 TapeDlg.</summary>
public partial class TapeDialog : Window
{
    private DispatcherTimer? _timer;
    // starts true: Avalonia fires ValueChanged while InitializeComponent is still
    // running, before the x:Name fields are assigned (same trap as DiskDrivesDialog).
    private bool _updating = true;

    public TapeDialog()
    {
        InitializeComponent();
        Refresh();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        Closed += (_, _) => _timer?.Stop();
    }

    // internal: MainWindow.AttachTapeAsync re-greys Load tape while this dialog is open.
    internal void Refresh()
    {
        _updating = true;
        bool present = A800Native.a800_tape_present() != 0;
        int block = A800Native.a800_tape_block();
        int max = A800Native.a800_tape_max_block();
        ImageText.Text = present ? Path.GetFileName(A800Native.GetTapeName()) : "(no tape)";
        DescText.Text = present ? A800Native.GetTapeDesc() : "-";
        MotorText.Text = A800Native.a800_tape_motor() != 0 ? "RUNNING" : "stopped";
        ModeText.Text = !present ? "-"
            : A800Native.a800_tape_save_mode() != 0 ? "record (SAVE)" : "play (LOAD)";
        EjectButton.IsEnabled = present;
        RewindButton.IsEnabled = present;
        LoadTapeButton.IsEnabled = present && A800Native.a800_is_started();
        PositionSlider.IsEnabled = present && max > 0;
        if (present && max > 0)
        {
            PositionSlider.Maximum = max + 1;
            PositionSlider.Value = Math.Clamp(block, 1, max + 1);
            BlockText.Text = $"block {block} of {max}";
        }
        else BlockText.Text = "block 0 of 0";
        _updating = false;
    }

    private void OnPositionChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_updating) return;
        A800Native.a800_tape_set_block((int)PositionSlider.Value);
    }

    private async void OnAttachClick(object? sender, RoutedEventArgs e)
    {
        // One picker flow, owned by MainWindow (the Alt+T menu item uses it too).
        if (Owner is MainWindow w) await w.AttachTapeAsync();
        Refresh();
    }

    private async void OnNewImageClick(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var start = Owner as MainWindow;
        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "New tape image",
            SuggestedFileName = "tape.cas",
            FileTypeChoices = new[] { new FilePickerFileType("CAS tapes") { Patterns = new[] { "*.cas" } } },
            SuggestedStartLocation = await (start?.StartFolderAsync(SettingsService.Current.LastTapeDir)
                                           ?? Task.FromResult<IStorageFolder?>(null))!,
        });
        if (file == null) return;
        string path = file.Path.LocalPath;
        start?.RememberPath(path, d => SettingsService.Current.LastTapeDir = d);
        Status = A800Native.a800_tape_create(path, "") != 0
            ? $"New tape created: {Path.GetFileName(path)}"
            : $"Failed to create tape: {Path.GetFileName(path)}";
        Refresh();
    }

    private void OnEjectClick(object? sender, RoutedEventArgs e)
    {
        A800Native.a800_tape_remove();
        Status = "Tape detached";
        Refresh();
    }

    private void OnRewindClick(object? sender, RoutedEventArgs e)
    {
        A800Native.a800_tape_rewind();
        Refresh();
    }

    // XL/XE OS reads the cassette boot block only when Start is held during
    // reset (the core's -boottape does the same), so this is rewind + Start-boot.
    private void OnLoadTapeClick(object? sender, RoutedEventArgs e)
    {
        if (A800Native.a800_tape_present() == 0 || !A800Native.a800_is_started()) return;
        A800Native.a800_tape_rewind();
        A800Native.a800_tape_boot();
        (Owner as MainWindow)?.SetStatusText("Booting tape (Start held) - motor should start shortly");
        Refresh();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    // Honest failure reporting without a status bar of our own.
    private string Status
    {
        set
        {
            if (Owner is MainWindow w) w.SetStatusText(value);
        }
    }
}
