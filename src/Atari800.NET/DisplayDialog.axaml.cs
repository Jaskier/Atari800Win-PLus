using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Atari800.NET.Native;

namespace Atari800.NET;

/// <summary>
/// Display dialog — screen stretch/scaling and colour adjustments. Mirrors the original Win+ "Graphics options" dialog,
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

        StretchCombo.SelectionChanged += (_, _) => ApplyStretch();
        InterpCombo.SelectionChanged  += (_, _) => ApplyScaling();
        PresetCombo.SelectionChanged  += (_, _) => ApplyPreset();

        SatSlider.ValueChanged += (_, _) => ApplyColours();
        ConSlider.ValueChanged += (_, _) => ApplyColours();
        BriSlider.ValueChanged += (_, _) => ApplyColours();
        GamSlider.ValueChanged += (_, _) => ApplyColours();
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        _loading = true;

        PresetCombo.SelectedIndex = Math.Clamp(A800Native.a800_get_palette_preset(), 0, 2);

        // Colour sliders default to 0 (the core's neutral adjustments); there
        // is no a800_get_colours yet, so live values cannot be echoed back.
        SatSlider.Value = 0; ConSlider.Value = 0; BriSlider.Value = 0; GamSlider.Value = 0;
        SatValue.Text = "0.0"; ConValue.Text = "0.0"; BriValue.Text = "0.0"; GamValue.Text = "0.0";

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

    private void ApplyScaling()
    {
        if (_loading) return;
        _owner.SetScreenScaling(InterpCombo.SelectedIndex == 0
            ? BitmapInterpolationMode.None
            : BitmapInterpolationMode.HighQuality);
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
    }

    private void OnResetColoursClick(object? sender, RoutedEventArgs e)
    {
        A800Native.a800_reset_colours();
        _loading = true;
        SatSlider.Value = 0; ConSlider.Value = 0; BriSlider.Value = 0; GamSlider.Value = 0;
        SatValue.Text = "0.0"; ConValue.Text = "0.0"; BriValue.Text = "0.0"; GamValue.Text = "0.0";
        _loading = false;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
