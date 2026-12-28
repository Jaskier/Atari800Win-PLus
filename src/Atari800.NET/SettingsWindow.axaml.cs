using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Atari800.NET.Native;

namespace Atari800.NET;

/// <summary>
/// Settings dialog (#20): colour adjustments (saturation/contrast/brightness/
/// gamma), palette preset, mouse port/mode, per-port autofire and MultiJoy4.
/// Every control pushes straight through to the native core via A800Native, so
/// changes apply live while the emulator runs.
/// </summary>
public partial class SettingsWindow : Window
{
    private bool _loading; // suppress change handlers while populating controls

    public SettingsWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;

        SatSlider.ValueChanged += (_, _) => ApplyColours();
        ConSlider.ValueChanged += (_, _) => ApplyColours();
        BriSlider.ValueChanged += (_, _) => ApplyColours();
        GamSlider.ValueChanged += (_, _) => ApplyColours();

        PresetCombo.SelectionChanged += (_, _) => ApplyPreset();
        MousePortCombo.SelectionChanged += (_, _) => ApplyMouse();
        MouseModeCombo.SelectionChanged += (_, _) => ApplyMouse();

        Af0.SelectionChanged += (_, _) => ApplyAutofire(0);
        Af1.SelectionChanged += (_, _) => ApplyAutofire(1);
        Af2.SelectionChanged += (_, _) => ApplyAutofire(2);
        Af3.SelectionChanged += (_, _) => ApplyAutofire(3);

        MultijoyCheck.IsCheckedChanged += (_, _) => ApplyMultijoy();
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        _loading = true;

        // Colour sliders default to 0 (the core's neutral adjustments). There is
        // no a800_get_colours yet, so we cannot echo the live values back.
        SatSlider.Value = 0; ConSlider.Value = 0; BriSlider.Value = 0; GamSlider.Value = 0;
        SatValue.Text = "0.0"; ConValue.Text = "0.0"; BriValue.Text = "0.0"; GamValue.Text = "0.0";

        // Echo the current input/palette config from the core.
        MousePortCombo.SelectedIndex = Clamp(A800Native.a800_get_mouse_port(), 0, 3);
        MouseModeCombo.SelectedIndex = Clamp(A800Native.a800_get_mouse_mode(), 0, 2);
        PresetCombo.SelectedIndex = Clamp(A800Native.a800_get_palette_preset(), 0, 2);
        Af0.SelectedIndex = Clamp(A800Native.a800_get_joy_autofire(0), 0, 2);
        Af1.SelectedIndex = Clamp(A800Native.a800_get_joy_autofire(1), 0, 2);
        Af2.SelectedIndex = Clamp(A800Native.a800_get_joy_autofire(2), 0, 2);
        Af3.SelectedIndex = Clamp(A800Native.a800_get_joy_autofire(3), 0, 2);
        MultijoyCheck.IsChecked = A800Native.a800_get_joy_multijoy();

        _loading = false;
    }

    private static int Clamp(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);

    private void ApplyColours()
    {
        if (_loading) return;
        SatValue.Text = SatSlider.Value.ToString("0.0");
        ConValue.Text = ConSlider.Value.ToString("0.0");
        BriValue.Text = BriSlider.Value.ToString("0.0");
        GamValue.Text = GamSlider.Value.ToString("0.0");
        A800Native.a800_set_colours(SatSlider.Value, ConSlider.Value, BriSlider.Value, GamSlider.Value);
    }

    private void ApplyPreset()
    {
        if (_loading) return;
        A800Native.a800_set_palette_preset(PresetCombo.SelectedIndex);
    }

    private void ApplyMouse()
    {
        if (_loading) return;
        A800Native.a800_set_mouse(MousePortCombo.SelectedIndex, MouseModeCombo.SelectedIndex);
    }

    private void ApplyAutofire(int port)
    {
        if (_loading) return;
        var combo = port switch { 0 => Af0, 1 => Af1, 2 => Af2, _ => Af3 };
        A800Native.a800_set_joy_autofire(port, combo.SelectedIndex);
    }

    private void ApplyMultijoy()
    {
        if (_loading) return;
        A800Native.a800_set_joy_multijoy(MultijoyCheck.IsChecked == true);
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