using System;
using System.IO;
using System.Linq;
using Atari800.NET.Emulator;
using Atari800.NET.Emulator.Native;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace Atari800.NET;

/// <summary>
/// Keyboard dialog — arrow-key assignment (registry values 0-2 of the original
/// Win+ dialog) plus keyboard templates: load a predefined layout or edit/
/// define your own (mirrors the original "Keyboard options" Template group).
/// </summary>
public partial class KeyboardDialog : Window
{
    public KeyboardDialog()
    {
        InitializeComponent();

        ArrowCombo.SelectedIndex = (int)AtariKeyMap.ArrowMode;
        ArrowCombo.SelectionChanged += (_, _) =>
            AtariKeyMap.ArrowMode = (AtariKeyMap.ArrowKeyMode)ArrowCombo.SelectedIndex;

        UseTemplateCheck.IsChecked = SettingsService.Current.UseKeyboardTemplate;
        ReloadTemplates(SettingsService.Current.KeyboardTemplateFile);

        TemplateCombo.SelectionChanged += (_, _) => ApplySelectedTemplate();
        UseTemplateCheck.PropertyChanged += (_, e) =>
        {
            if (e.Property == CheckBox.IsCheckedProperty) ApplySelectedTemplate();
        };

        Closed += (_, _) =>
        {
            SettingsService.Current.ArrowMode = (int)AtariKeyMap.ArrowMode;
            SettingsService.Current.UseKeyboardTemplate = UseTemplateCheck.IsChecked == true;
            SettingsService.Current.KeyboardTemplateFile = TemplateCombo.SelectedItem as string ?? "";
            SettingsService.Save();
        };
    }

    void ReloadTemplates(string? select)
    {
        var items = new[] { KeyboardTemplateService.BuiltInName }
            .Concat(KeyboardTemplateService.TemplateNames()).ToList();
        TemplateCombo.ItemsSource = items;
        TemplateCombo.SelectedItem = items.Contains(select ?? "") ? select : items[0];
    }

    void ApplySelectedTemplate()
    {
        var name = TemplateCombo.SelectedItem as string ?? "";
        KeyboardTemplateService.Apply(name, UseTemplateCheck.IsChecked == true);
    }

    private async void OnBrowseClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Load keyboard template",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Keyboard template") { Patterns = new[] { "*.json" } } },
        });
        if (files.Count == 0) return;
        var src = files[0].Path.LocalPath;
        // Copy into the Keyboard folder so the combo keeps seeing the layout.
        Directory.CreateDirectory(KeyboardTemplateService.Folder);
        var dest = Path.Combine(KeyboardTemplateService.Folder, Path.GetFileName(src));
        if (!string.Equals(Path.GetFullPath(src), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
            File.Copy(src, dest, overwrite: true);
        ReloadTemplates(Path.GetFileNameWithoutExtension(dest));
    }

    private async void OnEditClick(object? sender, RoutedEventArgs e)
    {
        var name = TemplateCombo.SelectedItem as string ?? KeyboardTemplateService.BuiltInName;
        var dlg = new KeyboardTemplateEditor(KeyboardTemplateService.Load(name));
        await dlg.ShowDialog(this);
        ReloadTemplates(TemplateCombo.SelectedItem as string);
        ApplySelectedTemplate(); // re-edit of the active file takes effect at once
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
