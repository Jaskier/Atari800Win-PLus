using System.IO;
using System.Threading.Tasks;
using Atari800.NET.Emulator;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace Atari800.NET;

/// <summary>Live view of the core's log buffer (log.c), with export to a
/// file — the Avalonia take on the original's error log window (Phase 7 #35).</summary>
public partial class LogWindow : Window
{
    public LogWindow()
    {
        InitializeComponent();
        Refresh();
    }

    private void Refresh()
    {
        string text = EmulatorNetCore.GetLog();
        LogText.Text = string.IsNullOrEmpty(text) ? "(log is empty)" : text;
        LogText.CaretIndex = LogText.Text.Length;
    }

    private void OnRefreshClick(object? sender, RoutedEventArgs e) => Refresh();

    private async void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Emulator Log",
            SuggestedFileName = "atari800.log",
            FileTypeChoices = new[] { new FilePickerFileType("Log") { Patterns = new[] { "*.log", "*.txt" } } }
        });
        if (file == null) return;
        await File.WriteAllTextAsync(file.Path.LocalPath, EmulatorNetCore.GetLog());
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
