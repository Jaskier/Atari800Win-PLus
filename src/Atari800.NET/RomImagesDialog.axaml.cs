using Atari800.NET.Emulator;
using Atari800.NET.Emulator.Native;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace Atari800.NET;

/// <summary>
/// ROM images dialog — picks the OS ROM / BASIC files the core loads on
/// (re)start. One row per a800_set_rom_path slot: OSA, OSB, XL/XE, 5200, BASIC.
/// Closing pushes all five paths to the core; they take effect on the next reset.
/// </summary>
public partial class RomImagesDialog : Window
{
    private readonly MainWindow _owner;
    private TextBox[] _paths = null!;

    public RomImagesDialog(MainWindow owner)
    {
        _owner = owner;
        InitializeComponent();
        _paths = new[] { OsaPath, OsbPath, XlxePath, P5200Path, BasicPath };
        for (int kind = 0; kind < _paths.Length; kind++)
            _paths[kind].Text = A800Native.a800_get_rom_path(kind) ?? "";
    }

    private async void OnBrowseClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || !int.TryParse(tag, out int kind)
            || kind < 0 || kind >= _paths.Length) return;
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select ROM image",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("ROM images") { Patterns = new[] { "*.rom", "*.bin", "*.osa", "*.osb", "*.xel", "*.car", "*.atx" } } }
        });
        if (files.Count == 0) return;
        _paths[kind].Text = files[0].Path.LocalPath;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        for (int kind = 0; kind < _paths.Length; kind++)
        {
            var path = (_paths[kind].Text ?? "").Trim();
            A800Native.a800_set_rom_path(kind, path);
            SettingsService.Current.RomPaths[kind] = path;
        }
        SettingsService.Save();
        _owner.RefreshRomAvailability();
        Close();
    }
}