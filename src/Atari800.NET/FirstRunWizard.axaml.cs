using System.Collections.Generic;
using System.IO;
using System.Linq;
using Atari800.NET.Emulator;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;

namespace Atari800.NET;

/// <summary>Three-step first-run wizard: ROM folder, file associations, done.
/// Shown once, when no settings.json existed at startup.</summary>
public partial class FirstRunWizard : Window
{
    // a800_set_rom_path slot -> canonical file name (see RomImagesDialog rows)
    private static readonly (string File, int Kind)[] RomNames =
    {
        ("atariosa.rom", 0), ("atariosb.rom", 1), ("atarixl.rom", 2), ("atari5200.rom", 3), ("ataribas.rom", 4),
    };

    private readonly MainWindow _owner;
    private readonly List<(string Ext, CheckBox Box)> _assocRows = new();
    private int _step;

    public FirstRunWizard(MainWindow owner)
    {
        _owner = owner;
        InitializeComponent(); // binds x:Name fields (raw AvaloniaXamlLoader.Load does not, Avalonia 12)
        RomDirBox.Text = SettingsService.Current.LastRomDir;
        foreach (var (ext, desc) in FileAssociations.DefaultExtensions)
        {
            var box = new CheckBox { Content = $"{ext}  -  {desc}", IsChecked = FileAssociations.IsRegistered(ext) };
            AssocList.Children.Add(box);
            _assocRows.Add((ext, box));
        }
        ShowStep();
    }

    private void ShowStep()
    {
        PanelRom.IsVisible = _step == 0;
        PanelAssoc.IsVisible = _step == 1 && FileAssociations.Supported;
        PanelDone.IsVisible = _step == 2;
        int total = FileAssociations.Supported ? 3 : 2; // no associations step off Windows
        int no = FileAssociations.Supported || _step == 0 ? _step + 1 : 2;
        StepTitle.Text = $"Step {no} of {total}: " + (_step switch { 0 => "ROM files", 1 => "File associations", _ => "Ready" });
        BackButton.IsVisible = _step > 0;
        SkipButton.IsVisible = _step < 2;
        NextButton.Content = _step == 2 ? "Finish" : "Next";
        if (_step == 0) UpdateRomScan();
    }

    private void UpdateRomScan()
    {
        var dir = (RomDirBox.Text ?? "").Trim();
        if (dir.Length == 0 || !Directory.Exists(dir)) { RomScanText.Text = ""; return; }
        var found = RomNames.Where(n => File.Exists(Path.Combine(dir, n.File))).Select(n => n.File).ToList();
        RomScanText.Text = found.Count == 0
            ? "No known ROM files in this folder."
            : "Found: " + string.Join(", ", found);
    }

    private async void OnBrowseRomDir(object? sender, RoutedEventArgs e)
    {
        var topLevel = GetTopLevel(this);
        if (topLevel == null) return;
        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "ROM folder",
            AllowMultiple = false,
        });
        if (folders.Count > 0)
        {
            RomDirBox.Text = folders[0].Path.LocalPath;
            UpdateRomScan();
        }
    }

    /// <summary>Applies a chosen ROM folder to the core + settings; returns files found.</summary>
    private List<string> ApplyRomDir()
    {
        var applied = new List<string>();
        var dir = (RomDirBox.Text ?? "").Trim();
        if (dir.Length == 0 || !Directory.Exists(dir)) return applied;
        foreach (var (file, kind) in RomNames)
        {
            var full = Path.Combine(dir, file);
            if (!File.Exists(full)) continue;
            EmulatorNetCore.SetRomPath(kind, full);
            SettingsService.Current.RomPaths[kind] = full;
            applied.Add(file);
        }
        if (applied.Count > 0)
        {
            SettingsService.Current.LastRomDir = dir;
            SettingsService.Save();
            _owner.RefreshRomAvailability();
        }
        return applied;
    }

    private void OnNextClick(object? sender, RoutedEventArgs e)
    {
        if (_step == 0)
        {
            ApplyRomDir();
        }
        else if (_step == 1)
        {
            var toRegister = _assocRows.Where(r => r.Box.IsChecked == true).Select(r => r.Ext).ToList();
            if (toRegister.Count > 0) FileAssociations.Register(toRegister);
        }
        else
        {
            Close();
            return;
        }
        _step++;
        if (!FileAssociations.Supported && _step == 1) _step++; // skip associations off Windows
        ShowStep();
    }

    private void OnBackClick(object? sender, RoutedEventArgs e)
    {
        if (_step > 0) _step--;
        if (!FileAssociations.Supported && _step == 1) _step--;
        ShowStep();
    }

    private void OnSkipClick(object? sender, RoutedEventArgs e)
    {
        _step = 2;
        ShowStep();
    }
}
