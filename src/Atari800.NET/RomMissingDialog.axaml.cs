using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Atari800.NET;

/// <summary>Startup notice shown when the OS ROM file for the selected machine
/// is missing — points the user at Atari → ROM images... before Start/Reset
/// become available. Avalonia 12 has no built-in MessageBox, hence this window.</summary>
public partial class RomMissingDialog : Window
{
    public RomMissingDialog(MainWindow owner)
    {
        Owner = owner;
        InitializeComponent();
    }

    private void OnOkClick(object? sender, RoutedEventArgs e) => Close();
}