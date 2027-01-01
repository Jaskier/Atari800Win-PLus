using System.Collections.Generic;
using System.Linq;
using Atari800.NET.Emulator;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace Atari800.NET;

public partial class AssocDialog : Window
{
    private readonly List<(string Ext, CheckBox Box)> _rows = new();

    public AssocDialog()
    {
        InitializeComponent(); // binds x:Name fields (raw AvaloniaXamlLoader.Load does not, Avalonia 12)
        foreach (var (ext, desc) in FileAssociations.DefaultExtensions)
        {
            var box = new CheckBox
            {
                Content = $"{ext}  -  {desc}",
                IsChecked = FileAssociations.IsRegistered(ext),
            };
            List.Children.Add(box);
            _rows.Add((ext, box));
        }
    }

    private void OnRegisterClick(object? sender, RoutedEventArgs e)
    {
        FileAssociations.Register(_rows.Where(r => r.Box.IsChecked == true).Select(r => r.Ext));
        StatusText.Text = "Registered for the selected extensions.";
        StatusText.IsVisible = true;
    }

    private void OnRemoveClick(object? sender, RoutedEventArgs e)
    {
        FileAssociations.Unregister(_rows.Where(r => r.Box.IsChecked == true).Select(r => r.Ext),
            removeProgId: _rows.All(r => r.Box.IsChecked != true));
        foreach (var row in _rows) row.Box.IsChecked = false;
        StatusText.Text = "Associations removed.";
        StatusText.IsVisible = true;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
