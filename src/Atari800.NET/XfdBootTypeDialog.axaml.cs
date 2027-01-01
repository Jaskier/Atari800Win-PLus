using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Atari800.NET;

/// <summary>Boot-sector flavour for double-density XFD images, asked when the
/// converter returns XFD2ATR_QUERY_BOOT (XFD2ATR_BOOT_* in xfd2atr.h).</summary>
public partial class XfdBootTypeDialog : Window
{
    /// <summary>Chosen boot type (0 logical, 1 physical, 2 SIO2PC), -1 cancelled.</summary>
    public int Result { get; private set; } = -1;

    public XfdBootTypeDialog() => InitializeComponent();

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        Result = PhysicalButton.IsChecked == true ? 1
               : Sio2PcButton.IsChecked == true  ? 2 : 0;
        Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close();
}
