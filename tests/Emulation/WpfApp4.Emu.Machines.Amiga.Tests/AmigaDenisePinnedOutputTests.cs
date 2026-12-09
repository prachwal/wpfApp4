using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

// Pins whole rendered lines across modes, scroll values, display windows, fetch windows and PF2PRI. The vectors use word-aligned OCS addresses; targeted tests cover odd-register masking and HAM preroll boundaries.
public sealed class AmigaDenisePinnedOutputTests
{
    private static readonly ushort[] Scrolls = [0x00, 0x01, 0x10, 0x21, 0x7F, 0x88, 0xF3, 0xFF];
    private static readonly (ushort Start, ushort Stop)[] Windows = [(0x2C81, 0x2CC1), (0x2C91, 0x2CA1), (0x2C92, 0x2CB0), (0x2C00, 0x2CFF), (0x2CFF, 0x2C00)];
    private static readonly (ushort Start, ushort Stop)[] Fetches = [(0x38, 0xD0), (0x3C, 0xD4), (0x18, 0xD8), (0x40, 0xA8), (0xD8, 0xD8)];
    // Word-aligned OCS addresses; two planes wrap past the end of chip RAM. Odd register writes are covered separately.
    private static readonly uint[] Pointers = [0x1000, 0x7FFF0, 0x2344, 0x3000, 0x7FFDE, 0x5000];

    [Theory]
    [InlineData((ushort)0x1000, 5178214492977114413UL)]
    [InlineData((ushort)0x2000, 13096664431676076477UL)]
    [InlineData((ushort)0x3000, 15846169259511810413UL)]
    [InlineData((ushort)0x4000, 14372266047603051197UL)]
    [InlineData((ushort)0x5000, 1353889521706872509UL)]
    [InlineData((ushort)0x6000, 9408363429759968269UL)]
    [InlineData((ushort)0x7000, 9408363429759968269UL)]
    [InlineData((ushort)0x4800, 14372266047603051197UL)]
    [InlineData((ushort)0x5800, 1549693570226819469UL)]
    [InlineData((ushort)0x6800, 15953630082875166541UL)]
    [InlineData((ushort)0x2400, 9706868687047659561UL)]
    [InlineData((ushort)0x3400, 729240252799616473UL)]
    [InlineData((ushort)0x6400, 8676679676044492513UL)]
    [InlineData((ushort)0x6C00, 8676679676044492513UL)]
    [InlineData((ushort)0x9000, 6186320799988926337UL)]
    [InlineData((ushort)0xC000, 10530737342366202297UL)]
    [InlineData((ushort)0xE800, 10530737342366202297UL)]
    [InlineData((ushort)0xA400, 4064138133357726609UL)]
    [InlineData((ushort)0xC400, 4640283966636343340UL)]
    public void RenderedLinesMatchThePinnedHash(ushort bplcon0, ulong expected)
    {
        byte[] chip = new byte[AmigaProfile.ChipRamBytes];
        new Random(1).NextBytes(chip);
        AmigaDenise denise = new();
        for (int i = 0; i < 32; i++) denise.WriteRegister((ushort)(0x180 + i * 2), (ushort)((i * 1237 + 0x35A) & 0xFFF));
        denise.WriteRegister(0x100, bplcon0);

        ulong hash = 14695981039346656037; // FNV-1a over the pixels
        foreach (ushort scroll in Scrolls)
            foreach ((ushort windowStart, ushort windowStop) in Windows)
                foreach ((ushort fetchStart, ushort fetchStop) in Fetches)
                    foreach (ushort priority in (ReadOnlySpan<ushort>)[0, 0x40])
                    {
                        denise.WriteRegister(0x102, scroll); denise.WriteRegister(0x104, priority);
                        denise.WriteRegister(0x08E, windowStart); denise.WriteRegister(0x090, windowStop);
                        denise.WriteRegister(0x092, fetchStart); denise.WriteRegister(0x094, fetchStop);
                        for (int plane = 0; plane < 6; plane++)
                        {
                            denise.WriteRegister((ushort)(0x0E0 + plane * 4), (ushort)(Pointers[plane] >> 16));
                            denise.WriteRegister((ushort)(0x0E2 + plane * 4), (ushort)Pointers[plane]);
                        }
                        denise.RenderScanline(chip, 0);
                        foreach (uint pixel in denise.Frame[..AmigaProfile.Width]) hash = unchecked((hash ^ pixel) * 1099511628211);
                    }
        Assert.Equal(expected, hash);
    }
}
