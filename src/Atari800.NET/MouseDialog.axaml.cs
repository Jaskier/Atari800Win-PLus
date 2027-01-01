using System;
using Atari800.NET.Emulator;
using Atari800.NET.Emulator.Native;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Atari800.NET;

/// <summary>
/// Mouse dialog — what device the PC mouse emulates and on which Atari port
/// (INPUT_mouse_* in the core). Mirrors the Win+ "Mouse" dialog. Motion and
/// buttons reach the core from MainWindow's capture logic (F12).
/// </summary>
public partial class MouseDialog : Window
{
    private bool _loading;

    public MouseDialog()
    {
        InitializeComponent();
        Loaded += OnLoaded;

        DeviceCombo.SelectionChanged += (_, _) => Apply();
        PortCombo.SelectionChanged += (_, _) => Apply();
        SpeedBox.ValueChanged += (_, _) => Apply();

        Closed += (_, _) =>
        {
            var s = SettingsService.Current;
            s.MouseMode = A800Native.a800_get_mouse_mode();
            s.MousePort = A800Native.a800_get_mouse_port();
            s.MouseSpeed = A800Native.a800_get_mouse_speed();
            SettingsService.Save();
        };
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        _loading = true;
        DeviceCombo.SelectedIndex = Math.Clamp(A800Native.a800_get_mouse_mode(), 0, 9);
        PortCombo.SelectedIndex = Math.Clamp(A800Native.a800_get_mouse_port(), 0, 3);
        SpeedBox.Value = Math.Clamp(A800Native.a800_get_mouse_speed(), 1, 10);
        _loading = false;
    }

    private void Apply()
    {
        if (_loading) return;
        A800Native.a800_set_mouse(PortCombo.SelectedIndex, DeviceCombo.SelectedIndex);
        A800Native.a800_set_mouse_speed((int)(SpeedBox.Value ?? 3));
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
