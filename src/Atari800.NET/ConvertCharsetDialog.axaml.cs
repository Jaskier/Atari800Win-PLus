using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Atari800.NET;

/// <summary>Equivalent of the Win32 ConvertTypeDlg: which national-character
/// table to apply on top of the ATASCII↔ASCII newline conversion
/// (Sources/GUI/ConvertTypeDlg.cpp).</summary>
public partial class ConvertCharsetDialog : Window
{
    /// <summary>Index into Converters.BushSets (0 none, 1 Panther, 2 Capek); -1 cancelled.</summary>
    public int Result { get; private set; } = -1;

    public ConvertCharsetDialog(bool atasciiToAscii)
    {
        InitializeComponent();
        HintText.Text = atasciiToAscii
            ? "Converting an ATASCII file to ASCII (PC text)."
            : "Converting an ASCII (PC text) file to ATASCII.";
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        Result = PantherButton.IsChecked == true ? 1
               : CapekButton.IsChecked == true   ? 2 : 0;
        Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close();
}
