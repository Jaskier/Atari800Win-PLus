using System;
using System.IO;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace Atari800.NET;

public partial class App : Application
{
    public override void Initialize()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "atari800net-crash.log"),
                DateTime.Now + "\n" + e.ExceptionObject);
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
                DispatcherTimer.RunOnce(() => desktop.Shutdown(), TimeSpan.FromMilliseconds(1200));
                base.OnFrameworkInitializationCompleted();
                return;
            }
            desktop.MainWindow = new MainWindow();
        }

        base.OnFrameworkInitializationCompleted();
    }
}