using Avalonia.Input;
using Atari800.NET.Emulator.Native;
using HK = Atari800.NET.Emulator.KeyBindings;

namespace Atari800.NET.Emulator;

/// <summary>Translates Avalonia keyboard events into emulated Atari input: ATASCII
/// scancodes via AtariKeyMap plus the CONSOL console keys. Menu/ focus decisions stay
/// with the window — callers pass what they know and apply the returned Handled flag.</summary>
public static class KeyboardInput
{
    private static int _lastPhysicalCode = -1;
    private static bool _templateHandledStroke;

    /// <summary>Console keys (OPTION/SELECT/START) are not ATASCII — they pull the
    /// CONSOL ($D01F) lines; masks match INPUT_CONSOL_*. F1-F3 steal them from the
    /// ATASCII table (matches Win+ behaviour).</summary>
    private static int ConsoleMask(Key key) => key switch
    {
        Key.F1 => 4, // INPUT_CONSOL_OPTION
        Key.F2 => 2, // INPUT_CONSOL_SELECT
        Key.F3 => 1, // INPUT_CONSOL_START
        _ => 0,
    };

    /// <summary>Tunnelled KeyDown: inject the press. True = handled — the caller must
    /// stop Menu from treating arrows as focus navigation.</summary>
    public static bool HandleKeyDown(Key key, KeyModifiers mods)
    {
        if (!EmulatorNetCore.IsInitialized) return false;
        if (mods.HasFlag(KeyModifiers.Alt)) return false; // menu accelerators (Alt+F, Alt+F10)
        if (HK.IsHotkey(key, mods)) return false;         // host hotkey — keep it out of the emulated keyboard
        int consol = ConsoleMask(key);
        if (consol != 0)
        {
            EmulatorNetCore.ConsoleKey(consol, true);
            return true;
        }
        int code = AtariKeyMap.ToAtariScancode(key, mods, out bool viaTemplate);
        if (code < 0) return false;
        _lastPhysicalCode = code; // lets HandleTextInput skip the duplicate character
        _templateHandledStroke = viaTemplate; // template key: TextInput must not re-type it
        EmulatorNetCore.Key(code, true);
        return true;
    }

    /// <summary>KeyUp: release. The release of F1-F3 rides on the non-tunnelled
    /// KeyUp -> here with down semantics handled by ConsoleMask.</summary>
    public static void SendKey(Key key, KeyModifiers mods, bool down)
    {
        if (!down) { _lastPhysicalCode = -1; _templateHandledStroke = false; } // TextInput for this keystroke is done
        if (!EmulatorNetCore.IsInitialized) return;
        if (HK.IsHotkey(key, mods)) return; // host hotkey — keep it out of the emulated Atari keyboard
        int consol = ConsoleMask(key);
        if (consol != 0)
        {
            EmulatorNetCore.ConsoleKey(consol, down);
            return;
        }
        int scancode = AtariKeyMap.ToAtariScancode(key, mods);
        if (scancode >= 0)
            EmulatorNetCore.Key(scancode, down);
    }

    /// <summary>Layout-produced characters (AltGr, IME, non-US keyboards) arrive as
    /// TextInput; physical-key injection in HandleKeyDown stays for US positions.
    /// True = handled. A template-handled stroke must be swallowed even with the menu
    /// focused, so menuHasFocus is checked after that (original ordering preserved).</summary>
    public static bool HandleTextInput(string text, bool menuHasFocus)
    {
        if (!EmulatorNetCore.IsInitialized) return false;
        if (_templateHandledStroke) return true;
        if (menuHasFocus) return false;
        bool handled = false;
        foreach (var ch in text)
        {
            int code = AtariKeyMap.FromChar(ch);
            if (code < 0 || code == _lastPhysicalCode) continue; // already injected via KeyDown
            EmulatorNetCore.Key(code, true);
            EmulatorNetCore.Key(code, false);
            handled = true;
        }
        return handled;
    }
}
