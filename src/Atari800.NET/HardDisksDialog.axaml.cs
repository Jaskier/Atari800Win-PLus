using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Atari800.NET.Native;

namespace Atari800.NET;

/// <summary>P:/H: host-directory drives (Faza 2) on top of devices.c.</summary>
public partial class HardDisksDialog : Window
{
    private readonly TextBox[] _dir = new TextBox[4];

    public HardDisksDialog()
    {
        InitializeComponent();
        ReadOnlyCheck.IsChecked = A800Native.a800_get_h_read_only() != 0;
        HPatchCheck.IsChecked = A800Native.a800_get_h_patch() != 0;
        ReadOnlyCheck.IsCheckedChanged += (_, _) =>
            A800Native.a800_set_h_read_only(ReadOnlyCheck.IsChecked == true ? 1 : 0);
        HPatchCheck.IsCheckedChanged += (_, _) =>
            A800Native.a800_set_h_patch(HPatchCheck.IsChecked == true ? 1 : 0);
        BuildRows();
    }

    private void BuildRows()
    {
        for (int i = 0; i < 4; i++)
        {
            int slot = i;
            DirRows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Add(new TextBlock { Text = $"H{i + 1}:", VerticalAlignment = VerticalAlignment.Center }, i, 0);

            _dir[i] = new TextBox { Text = A800Native.GetHDir(slot), Margin = new Thickness(0, 3, 6, 3) };
            _dir[i].LostFocus += (_, _) => ApplyDir(slot, _dir[slot].Text);
            Add(_dir[i], i, 1);

            var browse = new Button { Content = "Browse...", Margin = new Thickness(0, 2, 6, 2) };
            browse.Click += async (_, _) =>
            {
                string current = _dir[slot].Text ?? "";
                var folders = await StorageProvider.OpenFolderPickerAsync(
                    new FolderPickerOpenOptions
                    {
                        Title = $"H{slot + 1}: directory",
                        AllowMultiple = false,
                        SuggestedStartLocation = current.Length > 0 && Owner is MainWindow mw
                            ? await mw.StartFolderAsync(current) : null,
                    });
                if (folders.Count > 0)
                {
                    _dir[slot].Text = folders[0].Path.LocalPath;
                    ApplyDir(slot, _dir[slot].Text);
                }
            };
            Add(browse, i, 2);

            var remove = new Button { Content = "Remove", Margin = new Thickness(0, 2, 0, 2) };
            remove.Click += (_, _) => { _dir[slot].Text = ""; ApplyDir(slot, ""); };
            Add(remove, i, 3);
        }
    }

    private void Add(Control c, int row, int col)
    {
        Grid.SetRow(c, row);
        Grid.SetColumn(c, col);
        DirRows.Children.Add(c);
    }

    private void ApplyDir(int slot, string? dir)
        => A800Native.a800_set_h_dir(slot, string.IsNullOrWhiteSpace(dir) ? null : dir);

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
