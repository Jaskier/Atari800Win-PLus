using System.IO;
using Atari800.NET.Emulator.Native;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace Atari800.NET;

/// <summary>Blank ATR creator ("New image..." in Disk drives).</summary>
public partial class NewDiskDialog : Window
{
    // preset: sector size, sector count, 128-byte boot sectors
    private static readonly (int size, int count, int boot)[] Presets =
    {
        (128, 720, 3),   // 90 KB  SS SD
        (128, 1040, 3),  // 130 KB SS SD
        (128, 1440, 3),  // 180 KB SS DD
        (256, 1440, 3),  // 360 KB DS DD
    };

    public NewDiskDialog()
    {
        InitializeComponent();
        PresetBox.SelectionChanged += OnPresetChanged;
        SectSize.PropertyChanged += (_, _) => UpdateHint();
        SectCount.PropertyChanged += (_, _) => UpdateHint();
        BootSects.PropertyChanged += (_, _) => UpdateHint();
        UpdateHint();
    }

    private void OnPresetChanged(object? sender, SelectionChangedEventArgs e)
    {
        int p = PresetBox.SelectedIndex;
        if (p < 0 || p >= Presets.Length) { UpdateHint(); return; }
        var (size, count, boot) = Presets[p];
        SectSize.Value = size;
        SectCount.Value = count;
        BootSects.Value = boot;
        UpdateHint();
    }

    private void UpdateHint()
    {
        var (total, _) = Geometry();
        SizeHint.Text = $"ATR size: {total + 16:N0} bytes ({(total + 16) / 1024} KB)";
    }

    private (long dataBytes, bool ok) Geometry()
    {
        int size = (int)(SectSize.Value ?? 128);
        int count = (int)(SectCount.Value ?? 0);
        int boot = (int)(BootSects.Value ?? 0);
        bool ok = size is 128 or 256 && count > boot && boot >= 0;
        if (!ok) return (0, false);
        // ATR layout: header(16) + boot*128 + (count-boot)*size  (holds for size==128 too)
        long data = (long)boot * 128 + (long)(count - boot) * size;
        return (data, true);
    }

    private async void OnCreateClick(object? sender, RoutedEventArgs e)
    {
        var (data, ok) = Geometry();
        if (!ok) { SizeHint.Text = "Bad geometry: sector size must be 128 or 256, count > boot."; return; }

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Create ATR image",
            SuggestedFileName = "blank.atr",
            FileTypeChoices = new[] { new FilePickerFileType("Atari disk image") { Patterns = new[] { "*.atr" } } },
        });
        if (file == null) return;

        int size = (int)SectSize.Value!, count = (int)SectCount.Value!;
        WriteAtr(file.Path.LocalPath, size, data);

        int drive = DriveBox.SelectedIndex + 1; // 1..8
        A800Native.a800_open_file(file.Path.LocalPath, reboot: false, drive, false);
        Close();
    }

    /// <summary>ATR header (magic 0x0296) + zero-filled data. Offsets per struct AFILE_ATR_Header
    /// in afile.h: @2 = image size in 16-byte paragraphs, @4 = sector size, @6/@7 = paragraph
    /// high bytes. The core always treats the first 3 x 128 B as boot sectors.</summary>
    internal static void WriteAtr(string path, int sectorSize, long dataBytes)
    {
        var header = new byte[16];
        long paras = dataBytes / 16;
        header[0] = 0x96; header[1] = 0x02;                     // magic
        header[2] = (byte)(paras & 0xFF);                       // size in 16-byte paragraphs
        header[3] = (byte)((paras >> 8) & 0xFF);
        header[4] = (byte)(sectorSize & 0xFF);                  // sector size LE
        header[5] = (byte)(sectorSize >> 8);
        header[6] = (byte)((paras >> 16) & 0xFF);
        header[7] = (byte)((paras >> 24) & 0xFF);
        using var fs = File.Create(path);
        fs.Write(header, 0, header.Length);
        fs.SetLength(16 + dataBytes); // zero-filled data area
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close();
}
