using System;
using Atari800.NET.Emulator;
using Atari800.NET.Emulator.Native;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Atari800.NET;

/// <summary>
/// Joystick dialog — autofire per port, block-opposite-directions, MultiJoy4
/// and the 5200 analog-stick calibration. Mirrors the original Win+ "Joystick
/// control" dialog. Physical gamepads are polled from the frame loop via
/// winmm (WinmmJoystick) into a800_set_joystick; these controls configure
/// the core-side behaviour (INPUT_joy_*).
/// </summary>
public partial class JoystickDialog : Window
{
    private bool _loading; // suppress change handlers while populating controls

    public JoystickDialog()
    {
        InitializeComponent();
        Loaded += OnLoaded;

        Af0.SelectionChanged += (_, _) => ApplyAutofire(0, Af0);
        Af1.SelectionChanged += (_, _) => ApplyAutofire(1, Af1);
        Af2.SelectionChanged += (_, _) => ApplyAutofire(2, Af2);
        Af3.SelectionChanged += (_, _) => ApplyAutofire(3, Af3);
        BlockOppositeCheck.IsCheckedChanged += (_, _) => { if (!_loading) A800Native.a800_set_joy_block_opposite(BlockOppositeCheck.IsChecked == true); };
        MultijoyCheck.IsCheckedChanged      += (_, _) => { if (!_loading) A800Native.a800_set_joy_multijoy(MultijoyCheck.IsChecked == true); };

        CalibMin.ValueChanged    += (_, _) => ApplyCalibration();
        CalibCenter.ValueChanged += (_, _) => ApplyCalibration();
        CalibMax.ValueChanged    += (_, _) => ApplyCalibration();

        Gp0.SelectionChanged += (_, _) => ApplyGamepad(0, Gp0);
        Gp1.SelectionChanged += (_, _) => ApplyGamepad(1, Gp1);

        // Closing (X or Close) persists the live core values.
        Closed += (_, _) =>
        {
            var s = SettingsService.Current;
            for (int p = 0; p < 4; p++) s.JoyAutofire[p] = A800Native.a800_get_joy_autofire(p);
            s.JoyBlockOpposite = A800Native.a800_get_joy_block_opposite();
            s.JoyMultijoy = A800Native.a800_get_joy_multijoy();
            s.Joy5200Min = A800Native.a800_get_joy_5200_min();
            s.Joy5200Center = A800Native.a800_get_joy_5200_center();
            s.Joy5200Max = A800Native.a800_get_joy_5200_max();
            SettingsService.Save();
        };
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        _loading = true;

        Af0.SelectedIndex = Math.Clamp(A800Native.a800_get_joy_autofire(0), 0, 2);
        Af1.SelectedIndex = Math.Clamp(A800Native.a800_get_joy_autofire(1), 0, 2);
        Af2.SelectedIndex = Math.Clamp(A800Native.a800_get_joy_autofire(2), 0, 2);
        Af3.SelectedIndex = Math.Clamp(A800Native.a800_get_joy_autofire(3), 0, 2);
        BlockOppositeCheck.IsChecked = A800Native.a800_get_joy_block_opposite();
        MultijoyCheck.IsChecked      = A800Native.a800_get_joy_multijoy();
        CalibMin.Value    = Math.Clamp(A800Native.a800_get_joy_5200_min(), 0, 255);
        CalibCenter.Value = Math.Clamp(A800Native.a800_get_joy_5200_center(), 0, 255);
        CalibMax.Value    = Math.Clamp(A800Native.a800_get_joy_5200_max(), 0, 255);

        // combo index = stick id + 1 (0 = None)
        Gp0.SelectedIndex = Math.Clamp(SettingsService.Current.JoyPort0Stick + 1, 0, 4);
        Gp1.SelectedIndex = Math.Clamp(SettingsService.Current.JoyPort1Stick + 1, 0, 4);

        _loading = false;
    }

    private void ApplyAutofire(int port, ComboBox combo)
    {
        if (_loading) return;
        A800Native.a800_set_joy_autofire(port, combo.SelectedIndex);
    }

    private void ApplyCalibration()
    {
        if (_loading) return;
        A800Native.a800_set_joy_5200_calib((int)(CalibMin.Value ?? 0), (int)(CalibCenter.Value ?? 0), (int)(CalibMax.Value ?? 0));
    }

    private void ApplyGamepad(int port, ComboBox combo)
    {
        if (_loading) return;
        var s = SettingsService.Current;
        if (port == 0) s.JoyPort0Stick = combo.SelectedIndex - 1;
        else s.JoyPort1Stick = combo.SelectedIndex - 1;
        SettingsService.Save();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
