using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Atari800.NET.Emulator;

/// Registers the app for Atari media extensions in HKCU (per-user, no admin)
/// through reg.exe — keeps us free of the Microsoft.Win32.Registry package.
public static class FileAssociations
{
    public const string ProgId = "Atari800.NET.File";

    /// reg.exe based HKCU registration — Windows only. On other platforms every
    /// operation below is a no-op so the Linux app does not spawn a missing process.
    public static bool Supported { get; } = OperatingSystem.IsWindows();

    public static readonly (string Ext, string Desc)[] DefaultExtensions =
    {
        (".atr", "Atari disk image"),
        (".atx", "Atari 1050 disk image"),
        (".car", "Atari cartridge"),
        (".rom", "Atari ROM image"),
    };

    public static bool IsRegistered(string ext) =>
        Supported &&
        Run("reg", new[] { "query", $@"HKCU\Software\Classes\{ext}", "/ve" })
            .Contains(ProgId, StringComparison.Ordinal);

    public static void Register(IEnumerable<string> exts)
    {
        if (!Supported) return;
        string exe = Environment.ProcessPath!;
        Run("reg", new[] { "add", $@"HKCU\Software\Classes\{ProgId}", "/ve", "/d", "Atari800.NET media", "/f" });
        Run("reg", new[] { "add", $@"HKCU\Software\Classes\{ProgId}\shell\open\command", "/ve", "/d", $"\"{exe}\" \"%1\"", "/f" });
        foreach (string ext in exts)
            Run("reg", new[] { "add", $@"HKCU\Software\Classes\{ext}", "/ve", "/d", ProgId, "/f" });
    }

    public static void Unregister(IEnumerable<string> exts, bool removeProgId = true)
    {
        if (!Supported) return;
        foreach (string ext in exts)
            Run("reg", new[] { "delete", $@"HKCU\Software\Classes\{ext}", "/f" });
        if (removeProgId)
            Run("reg", new[] { "delete", $@"HKCU\Software\Classes\{ProgId}", "/f" });
    }

    static string Run(string file, string[] args)
    {
        var psi = new ProcessStartInfo(file)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            UseShellExecute = false,
        };
        foreach (string a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        return output;
    }
}
