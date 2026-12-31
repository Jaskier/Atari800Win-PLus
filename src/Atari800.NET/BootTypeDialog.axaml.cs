using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Atari800.NET;

/// <summary>Chooses how the machine boots after an image is opened
/// (Faza 3). The Win32 version is per-media; here one dialog covers
/// ROM / cartridge / disk with a "don't ask again" escape hatch.</summary>
public partial class BootTypeDialog : Window
{
    /// <summary>0 = none, 1 = warm, 2 = cold, -1 = cancelled.</summary>
    public int Result { get; private set; } = -1;
    public bool DontAskAgain => DontAskAgainBox.IsChecked == true;

    public BootTypeDialog(string mediaName, int defaultMode)
    {
        InitializeComponent();
        HintText.Text = $"How should the Atari boot after opening {mediaName}?";
        (defaultMode switch { 0 => NoneButton, 1 => WarmButton, _ => ColdButton }).IsChecked = true;
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        Result = ColdButton.IsChecked == true ? 2 : WarmButton.IsChecked == true ? 1 : 0;
        Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close();
}
