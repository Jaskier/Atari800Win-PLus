using Avalonia.Input;

namespace Atari800.NET.Emulator.Native;

/// <summary>
/// Maps Avalonia <see cref="Key"/> values + <see cref="KeyModifiers"/> to the
/// Atari 8-bit key codes (<c>AKEY_*</c>) the core's input layer consumes.
///
/// The codes mirror <c>Atari800/src/akey.h</c>. The native shim stores the code
/// in <c>g_key_code</c> and copies it into <c>INPUT_key_code</c> each frame
/// before <c>INPUT_Frame()</c> — the same path the original Win+ uses
/// (<c>INPUT_key_code = Atari_Keyboard()</c>, Sources/Atari800Win.cpp:484).
///
/// Modifiers: Shift/Ctrl are OR-ed onto the base key code (AKEY_SHFT=0x40,
/// AKEY_CTRL=0x80), so Shift+A yields AKEY_A (0x7f) and Ctrl+A yields
/// AKEY_CTRL_a (0xbf). The modifier keys themselves (LeftShift/RightShift/
/// LeftCtrl/…) map to <see cref="AKEY_NONE"/> — they carry no key code of
/// their own; the host tracks their state via KeyModifiers on each event.
/// </summary>
internal static class AtariKeyMap
{
    /// <summary>
    /// Arrow-key assignment modes — mirrors the original Win+ "Arrow keys
    /// assignment" combo (ARROWKEYS_* in Include/input_win.h, implemented by
    /// Input_SetArrowKeys in Sources/Core/input_win.c:430-457). Row order in
    /// the original tables is [Left, Up, Right, Down].
    /// </summary>
    public enum ArrowKeyMode
    {
        /// <summary>Plain arrows = Atari arrows; Ctrl+arrows = + - * = keys
        /// (Shift+Ctrl+arrows = Shift versions). The new app's historical
        /// behaviour and the default here.</summary>
        ControlPlusArrows = 0,
        /// <summary>Plain arrows = + - * = keys; Shift+Ctrl+Up/Down = Atari
        /// arrows. (The original app's registry default.)</summary>
        ArrowsOnly = 1,
        /// <summary>Arrows = F1-F4 codes (Up=F1, Down=F2, Left=F3, Right=F4).
        /// Shift/Ctrl OR their bit on; Shift+Ctrl = nothing.</summary>
        F1ToF4 = 2,
    }

    /// <summary>Current arrow-key assignment (Keyboard dialog).</summary>
    public static ArrowKeyMode ArrowMode { get; set; } = ArrowKeyMode.ControlPlusArrows;

    // --- akey.h constants (only the ones we emit) -------------------------
    public const int AKEY_NONE = -1;
    const int AKEY_SHFT = 0x40;
    const int AKEY_CTRL = 0x80;

    // letters (lowercase base; Shift ORs AKEY_SHFT on top)
    const int a = 0x3f, b = 0x15, c = 0x12, d = 0x3a, e = 0x2a, f = 0x38,
                g = 0x3d, h = 0x39, i = 0x0d, j = 0x01, k = 0x05, l = 0x00,
                m = 0x25, n = 0x23, o = 0x08, p = 0x0a, q = 0x2f, r = 0x28,
                s = 0x3e, t = 0x2d, u = 0x0b, v = 0x10, w = 0x2e, x = 0x16,
                y = 0x2b, z = 0x17;

    // digits
    const int d0 = 0x32, d1 = 0x1f, d2 = 0x1e, d3 = 0x1a, d4 = 0x18,
                d5 = 0x1d, d6 = 0x1b, d7 = 0x33, d8 = 0x35, d9 = 0x30;

    // special / navigation
    const int AKEY_RETURN = 0x0c, AKEY_SPACE = 0x21, AKEY_BACKSPACE = 0x34,
                AKEY_TAB = 0x2c, AKEY_ESCAPE = 0x1c, AKEY_DELETE_CHAR = 0xb4,
                AKEY_INSERT_CHAR = 0xb7, AKEY_HELP = 0x11, AKEY_CLEAR = 0x40 | 0x36,
                AKEY_UP = 0x8e, AKEY_DOWN = 0x8f, AKEY_LEFT = 0x86, AKEY_RIGHT = 0x87,
                AKEY_F1 = 0x03, AKEY_F2 = 0x04, AKEY_F3 = 0x13, AKEY_F4 = 0x14;

    // punctuation / symbols (US layout)
    const int AKEY_FULLSTOP = 0x22, AKEY_COMMA = 0x20, AKEY_SEMICOLON = 0x02,
                AKEY_SLASH = 0x26, AKEY_MINUS = 0x0e, AKEY_EQUAL = 0x0f,
                AKEY_PLUS = 0x06, AKEY_ASTERISK = 0x07, AKEY_QUOTE = 0x73,
                AKEY_AT = 0x75, AKEY_PARENLEFT = 0x70, AKEY_PARENRIGHT = 0x72,
                AKEY_LESS = 0x36, AKEY_GREATER = 0x37, AKEY_QUESTION = 0x66,
                AKEY_EXCLAMATION = 0x5f, AKEY_DBLQUOTE = 0x5e, AKEY_HASH = 0x5a,
                AKEY_DOLLAR = 0x58, AKEY_PERCENT = 0x5d, AKEY_AMPERSAND = 0x5b,
                AKEY_COLON = 0x42, AKEY_UNDERSCORE = 0x4e,
                AKEY_BRACKETLEFT = 0x60, AKEY_BRACKETRIGHT = 0x62,
                AKEY_BACKSLASH = 0x46, AKEY_BAR = 0x4f, AKEY_CIRCUMFLEX = 0x47;

    /// <summary>
    /// Returns the Atari key code for <paramref name="key"/> with
    /// <paramref name="mods"/> applied, or <see cref="AKEY_NONE"/> when the key
    /// has no Atari equivalent (unmapped keys, or a bare modifier press).
    /// </summary>
    public static int ToAtariScancode(Key key, KeyModifiers mods)
        => ToAtariScancode(key, mods, out _);

    /// <summary><paramref name="viaTemplate"/> is true when a keyboard-template
    /// entry produced the code — MainWindow then suppresses the duplicate
    /// TextInput injection for the same keystroke.</summary>
    public static int ToAtariScancode(Key key, KeyModifiers mods, out bool viaTemplate)
    {
        viaTemplate = false;
        // User template wins over the built-in table (Keyboard dialog).
        if (KeyboardTemplateService.Active is { } tpl
            && tpl.TryMap(key, mods.HasFlag(KeyModifiers.Shift), mods.HasFlag(KeyModifiers.Control), out int tc))
        { viaTemplate = true; return tc; }

        // Arrow keys have mode-dependent mappings — handled before the table.
        if (key is Key.Up or Key.Down or Key.Left or Key.Right)
            return ArrowCode(key, mods);

        int code = key switch
        {
            // letters
            Key.A => a, Key.B => b, Key.C => c, Key.D => d, Key.E => e,
            Key.F => f, Key.G => g, Key.H => h, Key.I => i, Key.J => j,
            Key.K => k, Key.L => l, Key.M => m, Key.N => n, Key.O => o,
            Key.P => p, Key.Q => q, Key.R => r, Key.S => s, Key.T => t,
            Key.U => u, Key.V => v, Key.W => w, Key.X => x, Key.Y => y,
            Key.Z => z,

            // digits — top row + numpad
            Key.D0 => d0, Key.D1 => d1, Key.D2 => d2, Key.D3 => d3, Key.D4 => d4,
            Key.D5 => d5, Key.D6 => d6, Key.D7 => d7, Key.D8 => d8, Key.D9 => d9,
            Key.NumPad0 => d0, Key.NumPad1 => d1, Key.NumPad2 => d2, Key.NumPad3 => d3,
            Key.NumPad4 => d4, Key.NumPad5 => d5, Key.NumPad6 => d6, Key.NumPad7 => d7,
            Key.NumPad8 => d8, Key.NumPad9 => d9,

            // navigation / editing
            Key.Enter => AKEY_RETURN,
            Key.Space => AKEY_SPACE,
            Key.Back => AKEY_BACKSPACE,
            Key.Tab => AKEY_TAB,
            Key.Escape => AKEY_ESCAPE,
            Key.Delete => AKEY_DELETE_CHAR,
            Key.Insert => AKEY_INSERT_CHAR,
            Key.Help => AKEY_HELP,
            Key.Up => AKEY_UP,
            Key.Down => AKEY_DOWN,
            Key.Left => AKEY_LEFT,
            Key.Right => AKEY_RIGHT,

            // function keys
            Key.F1 => AKEY_F1, Key.F2 => AKEY_F2, Key.F3 => AKEY_F3, Key.F4 => AKEY_F4,

            // punctuation / symbols (US layout)
            Key.OemPeriod => AKEY_FULLSTOP,
            Key.OemComma => AKEY_COMMA,
            Key.OemSemicolon => AKEY_SEMICOLON,
            Key.OemQuestion => AKEY_SLASH,
            Key.OemMinus => AKEY_MINUS,
            Key.OemPlus => AKEY_EQUAL,
            Key.OemOpenBrackets => AKEY_BRACKETLEFT,
            Key.OemCloseBrackets => AKEY_BRACKETRIGHT,
            Key.OemQuotes => AKEY_QUOTE,
            Key.OemBackslash => AKEY_BACKSLASH,
            Key.OemTilde => AKEY_CIRCUMFLEX,

            // bare modifiers carry no key code — state rides on KeyModifiers
            Key.LeftShift or Key.RightShift
                or Key.LeftCtrl or Key.RightCtrl
                or Key.LeftAlt or Key.RightAlt
                or Key.LWin or Key.RWin
                or Key.System => AKEY_NONE,

            _ => AKEY_NONE,
        };

        if (code == AKEY_NONE)
            return AKEY_NONE;

        if (mods.HasFlag(KeyModifiers.Shift))  code |= AKEY_SHFT;
        if (mods.HasFlag(KeyModifiers.Control)) code |= AKEY_CTRL;
        return code;
    }

    /// <summary>Unicode char -> AKEY (US-layout symbol position), for TextInput so any
    /// keyboard layout can type. ATASCII has no national letters, so Latin diacritics are
    /// folded to their base letter (ą->a) — same approximation as the old PL keyset.
    /// Returns <see cref="AKEY_NONE"/> when there is no Atari equivalent.</summary>
    public static int FromChar(char ch)
    {
        if (ch > 127)
        {
            var decomposed = ch.ToString().Normalize(System.Text.NormalizationForm.FormD);
            ch = '\0';
            foreach (var t in decomposed)
                if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(t) != System.Globalization.UnicodeCategory.NonSpacingMark)
                    { ch = t; break; }
            if (ch > 127) return AKEY_NONE;
        }
        var (key, mods) = ch switch
        {
            >= 'a' and <= 'z' => ((Key)(Key.A + (ch - 'a')), (KeyModifiers)0),
            >= 'A' and <= 'Z' => ((Key)(Key.A + (ch - 'A')), KeyModifiers.Shift),
            >= '0' and <= '9' => ((Key)(Key.D0 + (ch - '0')), (KeyModifiers)0),
            '!' => (Key.D1, KeyModifiers.Shift), '@' => (Key.D2, KeyModifiers.Shift),
            '#' => (Key.D3, KeyModifiers.Shift), '$' => (Key.D4, KeyModifiers.Shift),
            '%' => (Key.D5, KeyModifiers.Shift), '^' => (Key.D6, KeyModifiers.Shift),
            '&' => (Key.D7, KeyModifiers.Shift), '*' => (Key.D8, KeyModifiers.Shift),
            '(' => (Key.D9, KeyModifiers.Shift), ')' => (Key.D0, KeyModifiers.Shift),
            ' ' => (Key.Space, (KeyModifiers)0), '\r' => (Key.Enter, (KeyModifiers)0),
            '\b' => (Key.Back, (KeyModifiers)0), '\t' => (Key.Tab, (KeyModifiers)0),
            '\x1b' => (Key.Escape, (KeyModifiers)0),
            '-' => (Key.OemMinus, (KeyModifiers)0), '_' => (Key.OemMinus, KeyModifiers.Shift),
            '=' => (Key.OemPlus, (KeyModifiers)0), '+' => (Key.OemPlus, KeyModifiers.Shift),
            '[' => (Key.OemOpenBrackets, (KeyModifiers)0), '{' => (Key.OemOpenBrackets, KeyModifiers.Shift),
            ']' => (Key.OemCloseBrackets, (KeyModifiers)0), '}' => (Key.OemCloseBrackets, KeyModifiers.Shift),
            ';' => (Key.OemSemicolon, (KeyModifiers)0), ':' => (Key.OemSemicolon, KeyModifiers.Shift),
            '\'' => (Key.OemQuotes, (KeyModifiers)0), '"' => (Key.OemQuotes, KeyModifiers.Shift),
            ',' => (Key.OemComma, (KeyModifiers)0), '<' => (Key.OemComma, KeyModifiers.Shift),
            '.' => (Key.OemPeriod, (KeyModifiers)0), '>' => (Key.OemPeriod, KeyModifiers.Shift),
            '/' => (Key.OemQuestion, (KeyModifiers)0), '?' => (Key.OemQuestion, KeyModifiers.Shift),
            '\\' => (Key.OemBackslash, (KeyModifiers)0), '|' => (Key.OemBackslash, KeyModifiers.Shift),
            '`' => (Key.OemTilde, (KeyModifiers)0), '~' => (Key.OemTilde, KeyModifiers.Shift),
            _ => (Key.None, (KeyModifiers)0),
        };
        return key == Key.None ? AKEY_NONE : ToAtariScancode(key, mods);
    }

    /// <summary>Mode-dependent arrow-key mapping (see <see cref="ArrowKeyMode"/>).
    /// Returns the final code including any Shift/Ctrl bit, or <see cref="AKEY_NONE"/>.</summary>
    static int ArrowCode(Key key, KeyModifiers mods)
    {
        bool shift = mods.HasFlag(KeyModifiers.Shift);
        bool ctrl  = mods.HasFlag(KeyModifiers.Control);

        // Math-key mapping shared by two modes: Left=+ Up=- Right=* Down==.
        int MathKey(Key k) => k switch
        {
            Key.Left  => AKEY_PLUS,
            Key.Up    => AKEY_MINUS,
            Key.Right => AKEY_ASTERISK,
            _         => AKEY_EQUAL,
        };

        switch (ArrowMode)
        {
            case ArrowKeyMode.ControlPlusArrows:
                if (ctrl)
                {
                    int m = MathKey(key);
                    return shift ? m | AKEY_SHFT : m;
                }
                if (shift)
                    return key switch
                    {
                        Key.Up   => AKEY_SHFT | AKEY_UP,
                        Key.Down => AKEY_SHFT | AKEY_DOWN,
                        _        => AKEY_NONE,
                    };
                return key switch
                {
                    Key.Left  => AKEY_LEFT,
                    Key.Up    => AKEY_UP,
                    Key.Right => AKEY_RIGHT,
                    _         => AKEY_DOWN,
                };

            case ArrowKeyMode.ArrowsOnly:
                if (shift && ctrl)
                    return key switch
                    {
                        Key.Up   => AKEY_SHFT | AKEY_UP,
                        Key.Down => AKEY_SHFT | AKEY_DOWN,
                        _        => AKEY_NONE,
                    };
                {
                    int m = MathKey(key);
                    return shift ? m | AKEY_SHFT : ctrl ? m | AKEY_CTRL : m;
                }

            case ArrowKeyMode.F1ToF4:
                if (shift && ctrl) return AKEY_NONE;
                int fn = key switch
                {
                    Key.Left  => AKEY_F3,
                    Key.Up    => AKEY_F1,
                    Key.Right => AKEY_F4,
                    _         => AKEY_F2,
                };
                return shift ? fn | AKEY_SHFT : ctrl ? fn | AKEY_CTRL : fn;
        }
        return AKEY_NONE;
    }
}