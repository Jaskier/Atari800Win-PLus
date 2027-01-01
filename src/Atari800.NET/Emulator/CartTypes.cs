namespace Atari800.NET.Emulator;

/// <summary>Cartridge hardware types, mirroring the Win32 CartridgeTypeDlg
/// table (Sources/GUI/CartridgeTypeDlg.cpp s_aCartTypeInfo) with ids from
/// Atari800/src/cartridge.h. Used by CartridgeTypeDialog to pick/force a type.</summary>
internal static class CartTypes
{
    public const int None = 0;

    public static readonly (int Id, int Kb, string Name)[] All =
    {
        (1, 8, "Standard 8 KB cartridge"),
        (2, 16, "Standard 16 KB cartridge"),
        (16, 16, "One chip 16 KB 5200 cartridge"),
        (6, 16, "Two chip 16 KB 5200 cartridge"),
        (4, 32, "Standard 32 KB 5200 cartridge"),
        (7, 40, "Bounty Bob 40 KB 5200 cartridge"),
        (5, 32, "DB 32 KB cartridge"),
        (8, 64, "Williams 64 KB cartridge"),
        (9, 64, "Express 64 KB cartridge"),
        (10, 64, "Diamond 64 KB cartridge"),
        (11, 64, "SpartaDOS X 64 KB cartridge"),
        (43, 128, "SpartaDOS X 128 KB cartridge"),
        (12, 32, "XEGS 32 KB cartridge"),
        (13, 64, "XEGS 64 KB cartridge"),
        (14, 128, "XEGS 128 KB cartridge"),
        (3, 16, "OSS '034M' 16 KB cartridge"),
        (15, 16, "OSS 'M091' 16 KB cartridge"),
        (17, 128, "Atrax 128 KB cartridge"),
        (18, 40, "Bounty Bob 40 KB cartridge"),
        (19, 8, "Standard 8 KB 5200 cartridge"),
        (20, 4, "Standard 4 KB 5200 cartridge"),
        (21, 8, "Right slot 8 KB cartridge"),
        (22, 32, "Williams 32 KB cartridge"),
        (23, 256, "XEGS 256 KB cartridge"),
        (24, 512, "XEGS 512 KB cartridge"),
        (25, 1024, "XEGS 1 MB cartridge"),
        (26, 16, "MegaCart 16 KB cartridge"),
        (27, 32, "MegaCart 32 KB cartridge"),
        (28, 64, "MegaCart 64 KB cartridge"),
        (29, 128, "MegaCart 128 KB cartridge"),
        (30, 256, "MegaCart 256 KB cartridge"),
        (31, 512, "MegaCart 512 KB cartridge"),
        (32, 1024, "MegaCart 1 MB cartridge"),
        (33, 32, "Switchable XEGS 32 KB cartridge"),
        (34, 64, "Switchable XEGS 64 KB cartridge"),
        (35, 128, "Switchable XEGS 128 KB cartridge"),
        (36, 256, "Switchable XEGS 256 KB cartridge"),
        (37, 512, "Switchable XEGS 512 KB cartridge"),
        (38, 1024, "Switchable XEGS 1 MB cartridge"),
        (39, 8, "Phoenix 8 KB cartridge"),
        (40, 16, "Blizzard 16 KB cartridge"),
        (41, 128, "Atarimax 1 Mb Flash cartridge"),
        (42, 1024, "Atarimax 8 Mb Flash cartridge"),
    };
}
