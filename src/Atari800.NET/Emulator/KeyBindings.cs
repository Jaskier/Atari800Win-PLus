using System.Collections.Generic;
using Avalonia.Input;

namespace Atari800.NET.Emulator;

/// <summary>
/// Central hotkey table — replicates the accelerator map of the original
/// Atari800Win (Res/Atari800Win.rc:1545, IDR_MAINFRAME ACCELERATORS).
/// Each entry maps a key gesture to a command id handled by
/// <see cref="MainWindow.RunCommand"/>. Commands whose backend lands in a
/// later phase (Plan.md §3) are registered with a status and report
/// "planned" instead of silently doing nothing.
/// Later this table becomes the data source for the hotkey editor dialog.
/// </summary>
internal static class KeyBindings
{
    public record struct Binding(string Gesture, string Command, string Label, string PlannedPhase = "");

    /// <summary>All bindings, in the order of the original accelerator table.</summary>
    public static readonly Binding[] All =
    {
        new("F5",          "warmstart",     "Warm start / restart"),
        new("Shift+F5",    "coldstart",     "Cold start"),
        new("F6",          "autofire",      "Autofire",             "Faza 1"),
        new("F7",          "fullspeed",     "Full speed",           ""),
        new("F8",          "monitor",       "Atari monitor",        "Faza 7"),
        new("F9",          "pause",         "Pause",                ""),
        new("F10",         "screenshot",    "Save screenshot"),
        new("F11",         "siopatch",      "SIO patch",            ""),
        new("F12",         "capturemouse",  "Capture mouse",        "Faza 4"),
        new("Alt+Enter",   "fullscreen",    "Toggle full screen",   ""),
        new("Alt+1",       "disk1",         "Attach disk, drive 1", "Faza 2"),
        new("Alt+2",       "disk2",         "Attach disk, drive 2", "Faza 2"),
        new("Alt+3",       "disk3",         "Attach disk, drive 3", "Faza 2"),
        new("Alt+4",       "disk4",         "Attach disk, drive 4", "Faza 2"),
        new("Alt+5",       "disk5",         "Attach disk, drive 5", "Faza 2"),
        new("Alt+6",       "disk6",         "Attach disk, drive 6", "Faza 2"),
        new("Alt+7",       "disk7",         "Attach disk, drive 7", "Faza 2"),
        new("Alt+8",       "disk8",         "Attach disk, drive 8", "Faza 2"),
        new("Alt+0",       "detachdisks",   "Detach all disks",     "Faza 2"),
        new("Alt+N",       "turndisk",      "Turn disk",            "Faza 2"),
        new("Alt+Q",       "collisions",    "Disable collisions",   ""),
        new("Alt+A",       "artifacting",   "Artifacting cycle",    ""),
        new("Alt+I",       "indicators",    "Status indicators"),
        new("Alt+O",       "stereo",        "Toggle stereo sound",  ""),
        new("Alt+U",       "mute",          "Toggle mute",          ""),
        new("Alt+Z",       "savestate",     "Save state"),
        new("Alt+L",       "loadstate",     "Load state"),
    };

    /// <summary>Lookup for the phase note of a command ("" when implemented).</summary>
    public static string PlannedFor(string command)
    {
        foreach (var b in All)
            if (b.Command == command) return b.PlannedPhase;
        return "";
    }

    public static string Label(string command)
    {
        foreach (var b in All)
            if (b.Command == command) return b.Label;
        return command;
    }

    // (key, normalised mods) set built once from the gesture strings.
    private static readonly HashSet<(Key, KeyModifiers)> Hotkeys = Build();

    private static HashSet<(Key, KeyModifiers)> Build()
    {
        var set = new HashSet<(Key, KeyModifiers)>();
        foreach (var b in All)
        {
            var g = KeyGesture.Parse(b.Gesture);
            set.Add((g.Key, Normalize(g.KeyModifiers)));
        }
        return set;
    }

    /// <summary>True when this key event is a registered hotkey — such events
    /// must NOT be forwarded to the emulated Atari keyboard.</summary>
    public static bool IsHotkey(Key key, KeyModifiers mods)
        // Menu AccessKey (Alt+letter underlines) reaches KeyDown as Alt+letter
        // with e.Key == None — only real letter/F-key/Enter gestures match here.
        => key != Key.None && Hotkeys.Contains((key, Normalize(mods)));

    /// <summary>Avalonia reports the Windows key as Meta alongside Control —
    /// normalise so Ctrl+arrows (an Atari combo) is never mistaken for a hotkey
    /// and AltGr (Ctrl+Alt) does not spawn phantom gestures.</summary>
    private static KeyModifiers Normalize(KeyModifiers mods)
    {
        var m = mods & (KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt);
        // AltGr on Windows arrives as Ctrl+Alt — the Atari map has no Alt, so
        // any Alt combo means a host hotkey: drop Ctrl/Shift that ride along.
        if ((m & KeyModifiers.Alt) != 0) return KeyModifiers.Alt;
        return m & (KeyModifiers.Control | KeyModifiers.Shift);
    }
}
