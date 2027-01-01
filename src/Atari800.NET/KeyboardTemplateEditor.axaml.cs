using System.Collections.ObjectModel;
using System.Linq;
using Atari800.NET.Emulator;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Atari800.NET;

/// <summary>
/// Keyboard Template editor — mirrors the original Win+ "Keyboard Template"
/// window (k2.png): press a PC key, pick the Atari key (+Control/Shift),
/// add to the list, save under a description (file name).
/// </summary>
public partial class KeyboardTemplateEditor : Window
{
    private readonly KeyboardTemplate _template;
    private readonly ObservableCollection<KeyboardTemplateEntry> _entries;
    private Key _pcKey = Key.None;

    public KeyboardTemplateEditor(KeyboardTemplate template)
    {
        InitializeComponent();
        _template = template;
        _entries = new ObservableCollection<KeyboardTemplateEntry>(template.Entries);
        EntriesList.ItemsSource = _entries;
        NameBox.Text = template.Name;

        AtariCombo.ItemsSource = AtariKeys.All.Select(k => k.Name);
        AtariCombo.SelectedIndex = 0;

        PcKeyBox.Text = "(click here, press a key)";
        PcKeyBox.AddHandler(KeyDownEvent, OnPcKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void OnPcKeyDown(object? sender, KeyEventArgs e)
    {
        // Bare modifiers carry no key of their own — wait for the actual key.
        if (e.Key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.None) return;
        _pcKey = e.Key;
        PcKeyBox.Text = e.Key.ToString();
        e.Handled = true;
    }

    private void OnAddClick(object? sender, RoutedEventArgs e)
    {
        if (_pcKey == Key.None || AtariCombo.SelectedIndex < 0) return;
        var entry = new KeyboardTemplateEntry
        {
            PcKey = _pcKey,
            AtariCode = AtariKeys.All[AtariCombo.SelectedIndex].Code,
            AtariShift = ShiftCheck.IsChecked == true,
            AtariCtrl = ControlCheck.IsChecked == true,
        };
        var old = _entries.FirstOrDefault(x => x.PcKey == entry.PcKey);
        if (old != null) _entries[_entries.IndexOf(old)] = entry;
        else _entries.Add(entry);
        EntriesList.SelectedItem = entry;
    }

    private void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (EntriesList.SelectedItem is KeyboardTemplateEntry sel)
            _entries.Remove(sel);
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        var name = NameBox.Text?.Trim();
        if (string.IsNullOrEmpty(name)) name = "Custom layout";
        foreach (var c in System.IO.Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        _template.Name = name;
        _template.Entries = _entries.ToList();
        KeyboardTemplateService.Save(_template);
        Close();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
