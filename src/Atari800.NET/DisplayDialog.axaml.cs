using System;
using System.IO;
using Atari800.NET.Emulator;
using Atari800.NET.Emulator.Native;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Atari800.NET;

/// <summary>
/// Display dialog — screen stretch and colour adjustments. Mirrors the original Win+ "Graphics options" dialog,
/// limited to what this port's framebuffer path actually supports. Every
/// control pushes straight through to the core (or the main window's screen
/// Image), so changes apply live while the emulator runs.
/// </summary>
public partial class DisplayDialog : Window
{
    private readonly MainWindow _owner;
    private bool _loading; // suppress change handlers while populating controls

    public DisplayDialog(MainWindow owner)
    {
        _owner = owner;
        InitializeComponent();
        Loaded += OnLoaded;
        //closing (X or the Close button) persists the dialog's values.
        Closed += (_, _) =>
        {
            var s = SettingsService.Current;
            s.PalettePreset = A800Native.a800_get_palette_preset();
            A800Native.a800_get_palette_levels(out int bl, out int wl);
            s.PaletteBlackLevel = bl;
            s.PaletteWhiteLevel = wl;
            SettingsService.Save();
        };

        StretchCombo.SelectionChanged += (_, _) => ApplyStretch();
        PresetCombo.SelectionChanged  += (_, _) => ApplyPreset();

        SatSlider.ValueChanged += (_, _) => ApplyColours();
        ConSlider.ValueChanged += (_, _) => ApplyColours();
        BriSlider.ValueChanged += (_, _) => ApplyColours();
        GamSlider.ValueChanged += (_, _) => ApplyColours();
        BlackSlider.ValueChanged += (_, _) => ApplyLevels();
        WhiteSlider.ValueChanged += (_, _) => ApplyLevels();
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        _loading = true;

        PresetCombo.SelectedIndex = Math.Clamp(A800Native.a800_get_palette_preset(), 0, 2);

        // Colour adjustments live in the settings (the core has no getters for them).
        var s = SettingsService.Current;
        SatSlider.Value = s.ColourSaturation; ConSlider.Value = s.ColourContrast;
        BriSlider.Value = s.ColourBrightness; GamSlider.Value = s.ColourGamma;
        SatValue.Text = s.ColourSaturation.ToString("0.0"); ConValue.Text = s.ColourContrast.ToString("0.0");
        BriValue.Text = s.ColourBrightness.ToString("0.0"); GamValue.Text = s.ColourGamma.ToString("0.0");

        // Black/white levels and the external palette live in the core
        A800Native.a800_get_palette_levels(out int black, out int white);
        BlackSlider.Value = black; WhiteSlider.Value = white;
        BlackValue.Text = black.ToString(); WhiteValue.Text = white.ToString();
        PaletteInfo.Text = string.IsNullOrEmpty(s.PaletteFile)
            ? "Palette: built-in"
            : $"Palette: {Path.GetFileName(s.PaletteFile)}";

        _loading = false;
    }

    private void ApplyStretch()
    {
        if (_loading) return;
        _owner.SetScreenStretch(StretchCombo.SelectedIndex switch
        {
            1 => Stretch.Fill,
            2 => Stretch.UniformToFill,
            _ => Stretch.Uniform,
        });
    }

    private void ApplyPreset()
    {
        if (_loading) return;
        A800Native.a800_set_palette_preset(PresetCombo.SelectedIndex);
    }

    private void ApplyColours()
    {
        if (_loading) return;
        SatValue.Text = SatSlider.Value.ToString("0.0");
        ConValue.Text = ConSlider.Value.ToString("0.0");
        BriValue.Text = BriSlider.Value.ToString("0.0");
        GamValue.Text = GamSlider.Value.ToString("0.0");
        A800Native.a800_set_colours(SatSlider.Value, ConSlider.Value, BriSlider.Value, GamSlider.Value);
        // Remember for the next run — the core cannot be queried back.
        var s = SettingsService.Current;
        s.ColourSaturation = SatSlider.Value; s.ColourContrast = ConSlider.Value;
        s.ColourBrightness = BriSlider.Value; s.ColourGamma = GamSlider.Value;
    }

    private void ApplyLevels()
    {
        if (_loading) return;
        // The shim enforces white > black; the raw slider values go to the core as-is.
        int b = (int)BlackSlider.Value, w = (int)WhiteSlider.Value;
        BlackValue.Text = b.ToString(); WhiteValue.Text = w.ToString();
        EmulatorNetCore.SetPaletteLevels(b, w);
    }

    private async void OnLoadPaletteClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Load palette (.act)",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Atari palette (.act)") { Patterns = new[] { "*.act" } } },
        });
        if (files.Count == 0) return;
        string path = files[0].Path.LocalPath;
        if (EmulatorNetCore.LoadPalette(path))
        {
            SettingsService.Current.PaletteFile = path;
            SettingsService.Save();
            PaletteInfo.Text = $"Palette: {Path.GetFileName(path)}";
        }
        else PaletteInfo.Text = $"Cannot load {Path.GetFileName(path)} — needs a 768-byte RGB .act file (start the emulator first).";
    }

    private void OnUnloadPaletteClick(object? sender, RoutedEventArgs e)
    {
        EmulatorNetCore.UnloadPalette();
        SettingsService.Current.PaletteFile = "";
        SettingsService.Save();
        PaletteInfo.Text = "Palette: built-in";
    }

    private void OnResetColoursClick(object? sender, RoutedEventArgs e)
    {
        A800Native.a800_reset_colours();
        _loading = true;
        SatSlider.Value = 0; ConSlider.Value = 0; BriSlider.Value = 0; GamSlider.Value = 0;
        SatValue.Text = "0.0"; ConValue.Text = "0.0"; BriValue.Text = "0.0"; GamValue.Text = "0.0";
        A800Native.a800_get_palette_levels(out int black, out int white);
        BlackSlider.Value = black; WhiteSlider.Value = white;
        BlackValue.Text = black.ToString(); WhiteValue.Text = white.ToString();
        _loading = false;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
