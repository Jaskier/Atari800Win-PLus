using System;
using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace Atari800.NET;

public class App : Application
{
    public override void Initialize()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "atari800net-crash.log"),
                DateTime.Now + "\n" + e.ExceptionObject);
        try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch (Exception ex) { Debug.WriteLine(ex); } // terminal may not allow it
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (Environment.GetCommandLineArgs().Contains("--selftest-dialogs"))
            {
                // headless-ish smoke test: open every dialog, then exit; errors go to the crash log
                _ = new DiskDrivesDialog();
                _ = new HardDisksDialog();
                _ = new NewDiskDialog();
                _ = new TapeDialog();
                _ = new CartridgeTypeDialog(8, 1);
                _ = new BootTypeDialog("selftest.atr", 2);
                _ = new MouseDialog();
                _ = new JoystickDialog();
                _ = new AssocDialog();
                DispatcherTimer.RunOnce(() => desktop.Shutdown(), TimeSpan.FromMilliseconds(1200));
                base.OnFrameworkInitializationCompleted();
                return;
            }
            desktop.MainWindow = new MainWindow();
            WireTray();
        }

        base.OnFrameworkInitializationCompleted();
    }

    // Tray: click = show/hide; menu items carry commands (Avalonia 12 API: TrayIcon attached to Application).
    private void WireTray()
    {
        var icons = Avalonia.Controls.TrayIcon.GetIcons(this);
        if (icons is null || icons.Count == 0)
            return;
        var tray = icons[0]; // TrayIcon : Control — Clicked event
        tray.Clicked += (_, _) => ToggleMainWindow();
        if (tray.Menu is { } menu && menu.Items.Count >= 2)
        {
            ((Avalonia.Controls.NativeMenuItem)menu.Items[0]).Command = new Cmd(ToggleMainWindow);
            ((Avalonia.Controls.NativeMenuItem)menu.Items[1]).Command = new Cmd(() => { if ((ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow is MainWindow w) w.ForceExit(); });
        }
    }

    private void ToggleMainWindow()
    {
        if ((ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow is not { } w)
            return;
        if (w.IsVisible)
            w.Hide();
        else
        {
            w.Show();
            w.Activate();
        }
    }

    private sealed class Cmd(Action act) : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged;
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => act();
    }
}
