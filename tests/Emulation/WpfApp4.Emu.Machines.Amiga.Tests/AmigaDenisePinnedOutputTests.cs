using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

// Pins whole rendered lines across modes, scroll values, display windows, fetch windows and PF2PRI. The hashes were produced by the
// per-dot renderer and the standard-window loop before they were merged and optimised (2026-12-08): a change here means a changed pixel, not a number to refresh.
public sealed class AmigaDenisePinnedOutputTests
{
    private static readonly ushort[] Scrolls = [0x00, 0x01, 0x10, 0x21, 0x7F, 0x88, 0xF3, 0xFF];
    private static readonly (ushort Start, ushort Stop)[] Windows = [(0x2C81, 0x2CC1), (0x2C91, 0x2CA1), (0x2C92, 0x2CB0), (0x2C00, 0x2CFF), (0x2CFF, 0x2C00)];
    private static readonly (ushort Start, ushort Stop)[] Fetches = [(0x38, 0xD0), (0x3C, 0xD4), (0x18, 0xD8), (0x40, 0xA8), (0xD8, 0xD8)];
    // Odd addresses, and two planes that wrap past the end of chip RAM.
    private static readonly uint[] Pointers = [0x1000, 0x7FFF1, 0x2345, 0x3000, 0x7FFDE, 0x5001];

    [Theory]
    [InlineData((ushort)0x1000, 5178214492977114413UL)]
    [InlineData((ushort)0x2000, 5841886365556151109UL)]
    [InlineData((ushort)0x3000, 4342402726434382373UL)]
    [InlineData((ushort)0x4000, 11931094874794311893UL)]
    [InlineData((ushort)0x5000, 12490031432741661909UL)]
    [InlineData((ushort)0x6000, 3445952036426427337UL)] // EHB
    [InlineData((ushort)0x7000, 3445952036426427337UL)] // seven planes act as six
    [InlineData((ushort)0x4800, 11931094874794311893UL)] // HOMOD with four planes is plain
    [InlineData((ushort)0x5800, 354772251050959405UL)] // HAM, five planes
    [InlineData((ushort)0x6800, 1941657868552714253UL)] // HAM, six planes
    [InlineData((ushort)0x2400, 15693166440646031393UL)] // dual playfield
    [InlineData((ushort)0x3400, 16745529323110222979UL)]
    [InlineData((ushort)0x6400, 7246222485841357643UL)]
    [InlineData((ushort)0x6C00, 7246222485841357643UL)] // DBLPF wins over HOMOD
    [InlineData((ushort)0x9000, 6186320799988926337UL)] // HiRes
    [InlineData((ushort)0xC000, 4407727951622789249UL)]
    [InlineData((ushort)0xE800, 4407727951622789249UL)] // HiRes: four planes at most, no HAM
    [InlineData((ushort)0xA400, 1944918525206009161UL)] // HiRes dual playfield
    [InlineData((ushort)0xC400, 3716513532714829908UL)]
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
