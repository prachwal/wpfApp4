using WpfApp4.Emu.Devices.GameBoy;

namespace WpfApp4.Emu.Machines.GameBoy;

internal static partial class GameBoyDmgBootPalette
{
    private const int FirstDuplicate = 65;
    private const string FourthLetters = "BEFAARBEKEK R-URAR INAILICE R";

    public static int Select(ReadOnlySpan<byte> rom, GameBoyButtons buttons = GameBoyButtons.None)
    {
        if (SelectFromButtons(buttons) is int buttonCombination)
            return buttonCombination;

        if (rom.Length < 0x150) return 0;
        bool nintendo = rom[0x14B] == 1
            || (rom[0x14B] == 0x33 && rom[0x144] == (byte)'0' && rom[0x145] == (byte)'1');
        if (!nintendo) return 0;

        byte checksum = 0;
        foreach (byte value in rom.Slice(0x134, 16)) checksum = unchecked((byte)(checksum + value));
        for (int i = 0; i < Checksums.Length; i++)
        {
            if (Checksums[i] == checksum && (i < FirstDuplicate || FourthLetters[i - FirstDuplicate] == rom[0x137]))
                return Combinations[i];
        }
        return 0;
    }

    public static int? SelectFromButtons(GameBoyButtons buttons)
    {
        int direction = (buttons & GameBoyButtons.Right) != 0 ? 0
            : (buttons & GameBoyButtons.Left) != 0 ? 1
            : (buttons & GameBoyButtons.Up) != 0 ? 2
            : (buttons & GameBoyButtons.Down) != 0 ? 3
            : -1;
        if (direction < 0) return null;

        int modifier = (buttons & GameBoyButtons.A) != 0 ? 4
            : (buttons & GameBoyButtons.B) != 0 ? 8
            : 0;
        return ButtonCombinations[direction + modifier];
    }

    // Mapping from CGB boot ROM KeyCombinationPalettes (Right/Left/Up/Down x None/A/B).
    private static ReadOnlySpan<byte> ButtonCombinations =>
    [
        1, 48, 5, 8,   // Right, Left, Up, Down
        0, 40, 43, 3,  // + A
        6, 7, 28, 49   // + B
    ];

    public static void Apply(GameBoyPpu ppu, int combination)
    {
        int offset = combination * 3;
        ppu.WriteRegister(0x68, 0x80);
        for (int i = 0; i < 4; i++) WriteColor(ppu, 0x69, Colors[Offsets[offset + 2] + i]);
        ppu.WriteRegister(0x6A, 0x80);
        for (int palette = 0; palette < 2; palette++)
        for (int i = 0; i < 4; i++) WriteColor(ppu, 0x6B, Colors[Offsets[offset + palette] + i]);
    }

    private static void WriteColor(GameBoyPpu ppu, byte register, ushort color)
    {
        ppu.WriteRegister(register, (byte)color);
        ppu.WriteRegister(register, (byte)(color >> 8));
    }
}
