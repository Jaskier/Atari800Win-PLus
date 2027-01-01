using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Atari800.NET.Emulator;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Atari800.NET;

/// <summary>Interactive 6502 monitor (monitor.c) hosted in a window — the
/// Avalonia take on the original's F8 monitor console (Phase 7 #37). The frame
/// loop stays paused while MONITOR_Run owns the machine; "q" resumes it.</summary>
public partial class MonitorWindow : Window
{
    public MonitorWindow()
    {
        InitializeComponent();
        EmulatorNetCore.OpenMonitorSession();
        CmdBox.Focus();
        Task.Run(PumpTranscript);
    }

    /// <summary>Background reader: blocking pipe reads -> UI appends. Ends on
    /// EOF (monitor exited); then the window closes itself.</summary>
    private void PumpTranscript()
    {
        var buf = new byte[4096];
        while (true)
        {
            int n;
            try { n = EmulatorNetCore.MonitorRead(buf); }
            catch { break; }
            if (n == 0) break;                    // EOF: monitor closed
            if (n < 0) { Thread.Sleep(25); continue; } // bridge not up yet
            string chunk = Encoding.ASCII.GetString(buf, 0, n);
            Dispatcher.Post(() => Transcript.Text += chunk);
        }
        EmulatorNetCore.MonitorCloseReader();
        Dispatcher.Post(Close);
    }

    private void OnCmdKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Send(); e.Handled = true; }
    }

    private void OnSendClick(object? sender, RoutedEventArgs e) => Send();

    private void Send()
    {
        string line = CmdBox.Text ?? "";
        CmdBox.Text = "";
        Transcript.Text += line + "\n";           // the monitor does not echo
        EmulatorNetCore.MonitorSend(line);
    }

    protected override void OnClosed(EventArgs e)
    {
        // Closing the window instead of typing 'q' must still end the session.
        if (EmulatorNetCore.MonitorActive) EmulatorNetCore.MonitorSend("quit");
        base.OnClosed(e);
    }
}
