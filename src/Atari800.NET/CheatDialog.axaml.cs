using System.Collections.Generic;
using Atari800.NET.Emulator;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;

namespace Atari800.NET;

/// <summary>Cheat editor (original CCheatDlg): enable / hex address / decimal
/// value rows; the main window reapplies enabled rows every tick.</summary>
public partial class CheatDialog : Window
{
    private sealed class Row
    {
        public TextBox Addr { get; init; } = new();
        public TextBox Value { get; init; } = new();
        public CheckBox Enabled { get; init; } = new();
    }

    private readonly List<Row> _rows = new();

    public CheatDialog()
    {
        InitializeComponent();
        foreach (var cheat in SettingsService.Current.Cheats)
            AddRow(cheat.Addr, cheat.Value, cheat.Enabled);
        if (_rows.Count == 0) AddRow(0, 0, true);
    }

    private void AddRow(int addr, int value, bool enabled)
    {
        var row = new Row
        {
            Addr = new TextBox { Text = addr.ToString("X4"), Width = 80 },
            Value = new TextBox { Text = value.ToString(), Width = 60 },
            Enabled = new CheckBox { IsChecked = enabled, VerticalAlignment = VerticalAlignment.Center },
        };
        var remove = new Button { Content = "Remove", Padding = new Avalonia.Thickness(8, 2) };
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        panel.Children.Add(row.Enabled);
        panel.Children.Add(row.Addr);
        panel.Children.Add(row.Value);
        panel.Children.Add(remove);
        remove.Click += (_, _) => { _rows.Remove(row); Rows.Children.Remove(panel); };
        _rows.Add(row);
        Rows.Children.Add(panel);
    }

    private void OnAddClick(object? sender, RoutedEventArgs e) => AddRow(0, 0, true);

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        var cheats = new List<CheatItem>();
        foreach (var row in _rows)
        {
            if (!TryParseHex(row.Addr.Text, out int addr))
            {
                StatusText.Text = "Address must be hex, $0000-$FFFF.";
                return;
            }
            if (!int.TryParse(row.Value.Text, out int value) || value < 0 || value > 255)
            {
                StatusText.Text = "Value must be 0-255.";
                return;
            }
            cheats.Add(new CheatItem { Addr = addr, Value = value, Enabled = row.Enabled.IsChecked == true });
        }
        SettingsService.Current.Cheats = cheats;
        SettingsService.Save();
        Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close();

    private static bool TryParseHex(string? text, out int value)
    {
        text = (text ?? "").Trim();
        if (text.StartsWith("$")) text = text[1..];
        if (text.StartsWith("0x") || text.StartsWith("0X")) text = text[2..];
        return int.TryParse(text,
            System.Globalization.NumberStyles.HexNumber, null, out value)
            && value >= 0 && value <= 0xFFFF;
    }
}
