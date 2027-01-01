using Atari800.NET.Emulator;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Atari800.NET;

/// <summary>Equivalent of the Win32 CartridgeTypeDlg: pick the cartridge
/// hardware for a raw image whose size alone does not identify the type
/// (mirrors Sources/GUI/CartridgeTypeDlg.cpp).</summary>
public partial class CartridgeTypeDialog : Window
{
    /// <summary>Chosen CARTRIDGE_ id, or -1 when cancelled.</summary>
    public int Result { get; private set; } = -1;

    public CartridgeTypeDialog(int sizeKb, int suggestedId)
    {
        InitializeComponent();
        HintText.Text = $"The image is {sizeKb} KB. Select the cartridge hardware type:";
        int pre = 0;
        for (int i = 0; i < CartTypes.All.Length; i++)
        {
            var t = CartTypes.All[i];
            // Same-size types, plus whatever the core already guessed.
            if (t.Kb != sizeKb && t.Id != suggestedId) continue;
            TypeList.Items.Add(new ListBoxItem { Content = $"[{t.Kb} KB] {t.Name}", Tag = t.Id });
            if (t.Id == suggestedId) pre = TypeList.Items.Count - 1;
        }
        if (TypeList.Items.Count == 0) // no size match at all: offer everything
            foreach (var t in CartTypes.All)
                TypeList.Items.Add(new ListBoxItem { Content = $"[{t.Kb} KB] {t.Name}", Tag = t.Id });
        TypeList.SelectedIndex = pre;
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        if (TypeList.SelectedItem is ListBoxItem { Tag: int id }) Result = id;
        Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close();
}
