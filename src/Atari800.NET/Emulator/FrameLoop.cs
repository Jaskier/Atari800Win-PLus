using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Atari800.NET.Emulator.Native;

namespace Atari800.NET.Emulator;

/// <summary>Runs the core on a background task, paced at the core's TV rate
/// (49.86 Hz PAL / 59.92 Hz NTSC): the POKEY audio renderer is calibrated to it,
/// so a slower loop starves the audio ring (crackle) and a faster one drifts.
/// Task.Delay can't hold a 16.7 ms period on the default Windows timer (15.6 ms),
/// so raise the timer resolution, sleep most of the period, then spin to the deadline.</summary>
public static class FrameLoop
{
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint period);

    private static CancellationTokenSource? _cts;
    private static Task? _task;

    public static volatile bool Paused;
    public static volatile bool FullSpeed;
    public static bool IsRunning => _cts != null;

    /// <summary>Start stepping. All callbacks are invoked on the loop thread —
    /// marshal to the UI thread inside them. present gets the raw BGRA frame;
    /// onFps fires about once per second; onDriveActivity every 8th frame;
    /// afterStep runs after each core step (mouse-capture polling);
    /// onCrash fires when the CPU takes an exception (test-and-clear, once
    /// per incident) or Step throws.</summary>
    public static void Start(Action<byte[]> present, Action<int> onFps,
        Action<int, ulong, ulong> onDriveActivity, Action? afterStep = null,
        Action? onCrash = null)
    {
        Paused = false;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _task = Task.Run(async () =>
        {
            timeBeginPeriod(1);
            try
            {
                long period = (long)(Stopwatch.Frequency / EmulatorNetCore.FramesPerSecond);
                var sw = Stopwatch.StartNew();
                long next = 0;
                int fpsFrames = 0; long fpsMark = 0;
                while (!token.IsCancellationRequested)
                {
                    if (Paused)
                    {
                        try { await Task.Delay(25, token); }
                        catch (OperationCanceledException) { break; }
                        continue;
                    }
                    try
                    {
                        EmulatorNetCore.Step();
                        if (EmulatorNetCore.CimEncountered()) onCrash?.Invoke();
                    }
                    catch
                    {
                        onCrash?.Invoke();
                        break;
                    }
                    // Physical gamepads -> Atari ports: stick N ->
                    // port N; the core applies block-opposite/autofire/multijoy.
                    if (OperatingSystem.IsWindows())
                    {
                        int gs0 = SettingsService.Current.JoyPort0Stick;
                        int gs1 = SettingsService.Current.JoyPort1Stick;
                        EmulatorNetCore.SetJoystick(0, gs0 < 0 ? (byte)0xFF : Gamepad.ReadMask(gs0));
                        EmulatorNetCore.SetJoystick(1, gs1 < 0 ? (byte)0xFF : Gamepad.ReadMask(gs1));
                    }
                    // Mouse capture: the OS cursor's offset from the screen centre
                    // is this frame's movement (re-centred by the handler).
                    afterStep?.Invoke();
                    // fps counter for the status bar indicators
                    fpsFrames++;
                    if (sw.ElapsedTicks - fpsMark >= Stopwatch.Frequency)
                    {
                        fpsMark = sw.ElapsedTicks;
                        int fps = fpsFrames;
                        fpsFrames = 0;
                        onFps(fps);
                    }
                    // drive activity + sector counters for the status bar
                    if (fpsFrames % 8 == 0)
                        onDriveActivity(EmulatorNetCore.DriveActivityMask(),
                            EmulatorNetCore.SectorsRead, EmulatorNetCore.SectorsWritten);
                    // Marshal the native BGRA framebuffer into a managed buffer for the UI.
                    var buf = EmulatorNetCore.CopyFramebuffer();
                    if (buf != null) present(buf);
                    if (FullSpeed) { next = sw.ElapsedTicks; continue; }
                    next += period;
                    long remain = next - sw.ElapsedTicks;
                    if (remain <= 0) { next = sw.ElapsedTicks + period; continue; } // resync after a stall
                    int ms = (int)(remain * 1000 / Stopwatch.Frequency) - 2;
                    if (ms > 0)
                    {
                        try { await Task.Delay(ms, token); }
                        catch (OperationCanceledException) { break; }
                    }
                    while (sw.ElapsedTicks < next && !token.IsCancellationRequested)
                        Thread.SpinWait(128);
                }
            }
            finally { timeEndPeriod(1); }
        }, token);
    }

    public static void Stop()
    {
        _cts?.Cancel();
        try { _task?.Wait(500); } catch { /* task cancelled */ }
        _cts = null;
        _task = null;
    }
}
