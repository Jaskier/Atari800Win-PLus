using System;
using System.Diagnostics;
using Atari800.NET.Emulator;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Atari800.NET;

public partial class PerformanceDialog : Window
{
    // ComboBox index → ProcessPriorityClass, in the order the items are declared.
    private static readonly ProcessPriorityClass[] Priorities =
    {
        ProcessPriorityClass.Idle, ProcessPriorityClass.BelowNormal, ProcessPriorityClass.Normal,
        ProcessPriorityClass.AboveNormal, ProcessPriorityClass.High, ProcessPriorityClass.RealTime,
    };

    private readonly MainWindow _main;

    public PerformanceDialog(MainWindow main)
    {
        _main = main;
        InitializeComponent();
        PriorityCombo.SelectedIndex = Math.Clamp(SettingsService.Current.ProcessPriority, 0, Priorities.Length - 1);
        FullSpeedCheck.IsChecked = SettingsService.Current.FullSpeed;

        PriorityCombo.SelectionChanged += (_, _) => ApplyPriority();
        FullSpeedCheck.IsCheckedChanged += (_, _) => _main.SetFullSpeed(FullSpeedCheck.IsChecked == true);

        Closed += (_, _) =>
        {
            SettingsService.Current.ProcessPriority = PriorityCombo.SelectedIndex;
            SettingsService.Save();
        };
    }

    /// <summary>Applies the saved priority at startup; RealTime can be denied
    /// by the OS, in which case the previous priority simply stays.</summary>
    internal static void ApplyStartupPriority()
    {
        try
        {
            Process.GetCurrentProcess().PriorityClass =
                Priorities[Math.Clamp(SettingsService.Current.ProcessPriority, 0, Priorities.Length - 1)];
        }
        catch { /* elevated privilege required — stay at Normal */ }
    }

    private bool _suppressPriority;

    private void ApplyPriority()
    {
        if (_suppressPriority) return;
        try
        {
            Process.GetCurrentProcess().PriorityClass = Priorities[PriorityCombo.SelectedIndex];
            SettingsService.Current.ProcessPriority = PriorityCombo.SelectedIndex;
            SettingsService.Save();
        }
        catch
        {
            // RealTime needs privileges: revert the combo instead of lying about it.
            _suppressPriority = true;
            PriorityCombo.SelectedIndex = Math.Clamp(SettingsService.Current.ProcessPriority, 0, Priorities.Length - 1);
            _suppressPriority = false;
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
