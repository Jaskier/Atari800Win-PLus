using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Atari800.NET.Emulator.Native;
using Avalonia.Input;

namespace Atari800.NET.Emulator;

/// <summary>One PC-key -> Atari-key remap, modelled on the original Win+
/// keyboard template (PC key -> Atari key + Control/Shift, k2.png).</summary>
public sealed class KeyboardTemplateEntry
{
    public Key PcKey { get; set; }
    /// <summary>Base AKEY_* code without the shift/ctrl bits.</summary>
    public int AtariCode { get; set; }
    public bool AtariShift { get; set; }
    public bool AtariCtrl { get; set; }

    public int FinalCode =>
        AtariCode | (AtariShift ? 0x40 : 0) | (AtariCtrl ? 0x80 : 0);

    [JsonIgnore] public string Display =>
        $"{PcKey} → {AtariKeys.NameOf(AtariCode)}" + (AtariShift ? " +Shift" : "") + (AtariCtrl ? " +Ctrl" : "");
}

/// <summary>Editor/picker list of Atari key codes (base codes without the
/// shift/ctrl bits; the entry's checkboxes OR those on).</summary>
internal static class AtariKeys
{
    public static readonly (string Name, int Code)[] All =
    {
        ("BACKSPACE", 0x34), ("TAB", 0x2c), ("RETURN", 0x0c), ("CLEAR", 0x36),
        ("ESCAPE", 0x1c), ("DELETE", 0xb4), ("INSERT", 0xb7), ("HELP", 0x11),
        ("SPACE", 0x21), ("UP", 0x8e), ("DOWN", 0x8f), ("LEFT", 0x86), ("RIGHT", 0x87),
        ("F1", 0x03), ("F2", 0x04), ("F3", 0x13), ("F4", 0x14),
        (";", 0x02), (",", 0x20), (".", 0x22), ("/", 0x26), ("-", 0x0e), ("=", 0x0f),
        ("+", 0x06), ("*", 0x07), ("'", 0x73), ("@", 0x75), ("(", 0x70), (")", 0x72),
        ("<", 0x36), (">", 0x37), ("?", 0x66), ("!", 0x5f), ("\"", 0x5e), ("#", 0x5a),
        ("$", 0x58), ("%", 0x5d), ("&", 0x5b), (":", 0x42), ("_", 0x4e), ("[", 0x60),
        ("]", 0x62), ("\\", 0x46), ("|", 0x4f), ("^", 0x47),
        ("0", 0x32), ("1", 0x1f), ("2", 0x1e), ("3", 0x1a), ("4", 0x18),
        ("5", 0x1d), ("6", 0x1b), ("7", 0x33), ("8", 0x35), ("9", 0x30),
        ("A", 0x3f), ("B", 0x15), ("C", 0x12), ("D", 0x3a), ("E", 0x2a), ("F", 0x38),
        ("G", 0x3d), ("H", 0x39), ("I", 0x0d), ("J", 0x01), ("K", 0x05), ("L", 0x00),
        ("M", 0x25), ("N", 0x23), ("O", 0x08), ("P", 0x0a), ("Q", 0x2f), ("R", 0x28),
        ("S", 0x3e), ("T", 0x2d), ("U", 0x0b), ("V", 0x10), ("W", 0x2e), ("X", 0x16),
        ("Y", 0x2b), ("Z", 0x17),
    };

    public static string NameOf(int code) =>
        All.FirstOrDefault(k => k.Code == code).Name ?? $"0x{code:x2}";
}

/// <summary>A named set of remaps. Entries are matched on the bare PC key;
/// the Shift/Ctrl held at press time are still OR-ed onto the target code,
/// matching the built-in table's convention.</summary>
public sealed class KeyboardTemplate
{
    public string Name { get; set; } = "";
    public List<KeyboardTemplateEntry> Entries { get; set; } = new();

    public bool TryMap(Key key, bool shift, bool ctrl, out int code)
    {
        var e = Entries.FirstOrDefault(x => x.PcKey == key);
        if (e is null) { code = 0; return false; }
        code = e.FinalCode | (shift ? 0x40 : 0) | (ctrl ? 0x80 : 0);
        return true;
    }
}

/// <summary>Loads/keeps the keyboard template the key path consults before the
/// built-in AtariKeyMap table. Files live in &lt;exe&gt;\Keyboard\*.json.</summary>
internal static class KeyboardTemplateService
{
    public const string BuiltInName = "Default Atari-style layout (built-in)";

    // PcKey (Avalonia Key enum) is stored as a readable string — one options
    // instance must be used for Save AND Load or the enum parse fails.
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Folder => Path.Combine(AppContext.BaseDirectory, "Keyboard");

    /// <summary>Template applied on top of the built-in map; null = built-in only.</summary>
    public static KeyboardTemplate? Active { get; private set; }

    public static IEnumerable<string> TemplateNames() =>
        Directory.Exists(Folder)
            ? Directory.EnumerateFiles(Folder, "*.json").Select(f => Path.GetFileNameWithoutExtension(f) ?? "")
                    .OrderBy(n => n)
            : Enumerable.Empty<string>();

    public static string PathOf(string name) => Path.Combine(Folder, name + ".json");

    /// <summary>Select+load the template from settings. Missing/broken files
    /// degrade to the built-in map instead of failing startup.</summary>
    public static void Apply(string name, bool use)
    {
        Active = null;
        if (!use || string.IsNullOrEmpty(name) || name == BuiltInName) return;
        try
        {
            var path = Path.IsPathRooted(name) ? name : PathOf(name);
            if (File.Exists(path))
                Active = JsonSerializer.Deserialize<KeyboardTemplate>(File.ReadAllText(path), JsonOptions);
        }
        catch (Exception) { Active = null; }
    }

    public static KeyboardTemplate Load(string name)
    {
        if (name == BuiltInName || !File.Exists(PathOf(name)))
            return BuiltInSnapshot(name == BuiltInName ? BuiltInName : name + " (copy)");
        return JsonSerializer.Deserialize<KeyboardTemplate>(File.ReadAllText(PathOf(name)), JsonOptions)
               ?? BuiltInSnapshot(name);
    }

    public static void Save(KeyboardTemplate t)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(PathOf(t.Name), JsonSerializer.Serialize(t, JsonOptions));
    }

    /// <summary>Current built-in US mapping as an editable template — the
    /// starting point when the user defines their own layout.</summary>
    public static KeyboardTemplate BuiltInSnapshot(string name)
    {
        var t = new KeyboardTemplate { Name = name };
        foreach (Key k in Enum.GetValues<Key>())
        {
            // Arrows are governed by the Arrow-mode combo, not by templates.
            if (k is Key.Up or Key.Down or Key.Left or Key.Right) continue;
            int code = AtariKeyMap.ToAtariScancode(k, Avalonia.Input.KeyModifiers.None);
            if (code < 0) continue;
            t.Entries.Add(new KeyboardTemplateEntry
            {
                PcKey = k,
                AtariCode = code & ~0xC0,
                AtariShift = (code & 0x40) != 0,
                AtariCtrl = (code & 0x80) != 0,
            });
        }
        return t;
    }
}
