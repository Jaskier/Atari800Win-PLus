using System;
using System.IO;
using System.Linq;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("ConvertTest")]

namespace Atari800.NET.Emulator;

/// <summary>File-format converters backing the Options ▸ Convert menu
/// (originals: MainFrame.cpp ConvertRomToCart/ConvertXfdToAtr/ConvertDcmToAtr
/// and ConvertTypeDlg.cpp). Pure logic only; file picking and messages are the
/// UI's job. XFD/DCM themselves convert inside the native shim.</summary>
internal static class Converters
{
    // XFD2ATR_* codes from Include/xfd2atr.h.
    public const int XfdOk = 0, XfdQueryBoot = 1, XfdErrXfdFile = 2,
                     XfdErrCorrupt = 3, XfdErrAtrFile = 4;

    /// <summary>ROM/BIN → CAR: 'CART' + big-endian type + big-endian byte-sum
    /// checksum + 4 filler bytes, then the raw image (header at
    /// MainFrame.cpp:3947-3970, checksum = CARTRIDGE_Checksum, cartridge.c:550).</summary>
    public static void RomToCart(string romPath, string carPath, int cartType)
    {
        byte[] rom = File.ReadAllBytes(romPath);
        if (rom.Length == 0 || rom.Length % 1024 != 0 || rom.Length > 1024 * 1024)
            throw new InvalidDataException(
                "The ROM must be a non-empty multiple of 1 KB, up to 1 MB.");

        int sum = 0;
        foreach (byte b in rom) sum += b;

        using var fs = File.Create(carPath);
        fs.Write("CART"u8);
        Span<byte> be = stackalloc byte[4];
        WriteBe(be, cartType); fs.Write(be);
        WriteBe(be, sum);      fs.Write(be);
        fs.Write(stackalloc byte[4]);
        fs.Write(rom);
    }

    private static void WriteBe(Span<byte> s, int v)
    {
        s[0] = (byte)(v >> 24); s[1] = (byte)(v >> 16);
        s[2] = (byte)(v >> 8);  s[3] = (byte)v;
    }

    // ---- ATASCII <-> ASCII ---------------------------------------------

    /// <summary>National-character sets offered by the original dialog
    /// (ConvertTypeDlg.cpp s_anPanther_1250pl / s_anCapek_1250cz), pairs of
    /// (ATASCII byte, CP1250 byte).</summary>
    public static readonly (byte Atascii, byte Win1250)[][] BushSets =
    {
        Array.Empty<(byte, byte)>(),
        new (byte, byte)[] // Panther (Polish)
        {
            (0x11, 0xa5), (0x01, 0xb9), (0x16, 0xc6), (0x03, 0xe6),
            (0x12, 0xca), (0x05, 0xea), (0x0c, 0xb3), (0x7b, 0xa3),
            (0x0d, 0xd1), (0x0e, 0xf1), (0x10, 0xd3), (0x0f, 0xf3),
            (0x04, 0x8c), (0x13, 0x9c), (0x18, 0xaf), (0x1a, 0xbf),
            (0x0b, 0x9f), (0x60, 0x8f),
        },
        new (byte, byte)[] // Capek (Czech)
        {
            (0x01, 0xc1), (0x02, 0x2b), (0x03, 0xc8), (0x04, 0xef),
            (0x05, 0xc9), (0x06, 0x28), (0x07, 0x24), (0x08, 0x2a),
            (0x09, 0xcd), (0x0a, 0xd2), (0x0b, 0xd3), (0x0c, 0xbe),
            (0x0d, 0xcc), (0x0e, 0xf2), (0x0f, 0xf3), (0x10, 0xfc),
            (0x11, 0xe0), (0x12, 0xd8), (0x13, 0x8a), (0x14, 0x9d),
            (0x15, 0xda), (0x16, 0xa7), (0x17, 0xa9), (0x18, 0xf4),
            (0x19, 0xdd), (0x1a, 0x8e), (0x1c, 0xd9), (0x1d, 0x8d),
            (0x1f, 0xcf), (0x24, 0x29), (0x25, 0xec), (0x26, 0x9a),
            (0x27, 0xe8), (0x28, 0x9e), (0x29, 0xed), (0x2a, 0xe1),
            (0x2b, 0xf9), (0x40, 0xf8), (0x5b, 0xe9), (0x5c, 0xbc),
            (0x5d, 0xfa), (0x5e, 0xc4), (0x60, 0xfd), (0x7b, 0xdc),
            (0x7e, 0xf6), (0x7f, 0xe4),
        },
    };

    private const int Eol = 155, Cr = 13, Lf = 10;

    /// <summary>Whole-file ATASCII↔ASCII conversion: EOL mapping first, then
    /// the national-character table (set index into BushSets, 0 = none).
    /// Faithful to Atascii2Ascii + A8Std2Win1250, except that the CR-LF pair
    /// test sees the whole file, not 4096-byte chunks (the original could
    /// split a pair across chunks).</summary>
    public static byte[] ConvertText(byte[] src, bool atasciiToAscii, int bushSet)
    {
        var eol = new byte[src.Length + src.Length / 4 + 16];
        int d = 0;
        for (int s = 0; s < src.Length; s++)
        {
            byte c = src[s];
            if (c == (atasciiToAscii ? Eol : Cr))
            {
                if (atasciiToAscii)
                {
                    eol[d++] = Cr;
                    c = Lf;
                }
                else if (s + 1 < src.Length && src[s + 1] == Lf)
                {
                    c = Eol;
                    s++;
                }
            }
            eol[d++] = c;
        }

        var table = BushSets[bushSet];
        if (table.Length == 0) return eol.AsSpan(0, d).ToArray();

        var outBuf = new byte[d];
        for (int i = 0; i < d; i++)
        {
            byte c = eol[i];
            // CR-LF pairs are left alone (A8Std2Win1250).
            bool inPair = (c == Cr && i + 1 < d && eol[i + 1] == Lf) ||
                          (c == Lf && i > 0 && eol[i - 1] == Cr);
            if (!inPair)
                foreach (var (at, cp) in table)
                    if (c == (atasciiToAscii ? at : cp)) { c = atasciiToAscii ? cp : at; break; }
            outBuf[i] = c;
        }
        return outBuf;
    }

    /// <summary>Cartridge types matching a raw ROM size; the original picks
    /// automatically when there is exactly one, otherwise it asks
    /// (SelectCartType/CountTypes).</summary>
    public static int[] CartTypeIdsForSize(int sizeKb) =>
        CartTypes.All.Where(t => t.Kb == sizeKb).Select(t => t.Id).ToArray();
}
