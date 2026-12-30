using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Atari800.NET.Native;

namespace Atari800.NET;

/// <summary>
/// Keyboard dialog — arrow-key assignment only, mirroring the original
/// Win+ "Keyboard options" dialog's cursor-keys group (registry values 0-2:
/// Control+arrows / arrows only / F1-F4). Typematic, Ctrl+Esc and key-mapping
/// templates are Windows-specific and not implemented in this port.
/// </summary>
public partial class KeyboardDialog : Window
{
    public KeyboardDialog()
    {
        InitializeComponent();

        // Default = current app behaviour (Control+arrows) unless the user
        // changed it earlier in this session.
        ArrowCombo.SelectedIndex = (int)AtariKeyMap.ArrowMode;

        ArrowCombo.SelectionChanged += (_, _) =>
            AtariKeyMap.ArrowMode = (AtariKeyMap.ArrowKeyMode)ArrowCombo.SelectedIndex;

        // Closing (X or Close) persists the arrow-key mode.
        Closed += (_, _) =>
        {
            SettingsService.Current.ArrowMode = (int)AtariKeyMap.ArrowMode;
            SettingsService.Save();
        };
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
