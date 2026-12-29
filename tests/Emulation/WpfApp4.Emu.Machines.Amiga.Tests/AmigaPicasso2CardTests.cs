using WpfApp4.Emu.Machines.Amiga;
using Xunit;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaPicasso2CardTests
{
    [Fact]
    public void TwoAutoconfigFunctionsReportVillageTronicPicasso2Identities()
    {
        var card = new AmigaPicasso2Card();

        // Memory board: er_Type = 0xC6 (2 MiB, no MEMLIST), Mfg 0x0877, Prod 0x0B
        Assert.Equal(0xCF, card.MemoryBoard.ReadAutoconfigByte(0xE80000));
        Assert.Equal(0x6F, card.MemoryBoard.ReadAutoconfigByte(0xE80002));
        Assert.Equal(0xFF, card.MemoryBoard.ReadAutoconfigByte(0xE80004));
        Assert.Equal(0x4F, card.MemoryBoard.ReadAutoconfigByte(0xE80006)); // ~0xB = 0x4
        Assert.Equal(0xFF, card.MemoryBoard.ReadAutoconfigByte(0xE80010)); // ~0x0
        Assert.Equal(0x7F, card.MemoryBoard.ReadAutoconfigByte(0xE80012)); // ~0x8
        Assert.Equal(0x8F, card.MemoryBoard.ReadAutoconfigByte(0xE80014)); // ~0x7
        Assert.Equal(0x8F, card.MemoryBoard.ReadAutoconfigByte(0xE80016)); // ~0x7

        card.MemoryBoard.WriteAutoconfigByte(0xE80048, 0x20); // $200000
        Assert.True(card.MemoryBoard.Configured);
        Assert.Equal(0x200000u, card.MemoryBoard.BaseAddress);

        // Register board: er_Type = 0xC1 (64 KiB), Prod 0x0C
        Assert.Equal(0xCF, card.RegisterBoard.ReadAutoconfigByte(0xE80000));
        Assert.Equal(0x1F, card.RegisterBoard.ReadAutoconfigByte(0xE80002));
        Assert.Equal(0xFF, card.RegisterBoard.ReadAutoconfigByte(0xE80004));
        Assert.Equal(0x3F, card.RegisterBoard.ReadAutoconfigByte(0xE80006)); // ~0xC = 0x3

        card.RegisterBoard.WriteAutoconfigByte(0xE8004A, 0xB0);
        card.RegisterBoard.WriteAutoconfigByte(0xE80048, 0xE0); // $EB0000
        Assert.True(card.RegisterBoard.Configured);
        Assert.Equal(0xEB0000u, card.RegisterBoard.BaseAddress);
    }

    [Fact]
    public void RamdacAndLinearFramebufferRender8BppAnd16BppModes()
    {
        var card = new AmigaPicasso2Card();
        card.MemoryBoard.WriteAutoconfigByte(0xE80048, 0x20);
        card.RegisterBoard.WriteAutoconfigByte(0xE8004A, 0xB0);
        card.RegisterBoard.WriteAutoconfigByte(0xE80048, 0xE0);

        // Program palette entry 1 via VGA DAC registers ($03C8 / $03C9)
        card.RegisterBoard.WriteByte(0xEB03C8, 1);
        card.RegisterBoard.WriteByte(0xEB03C9, 0x3F); // R=255
        card.RegisterBoard.WriteByte(0xEB03C9, 0x00); // G=0
        card.RegisterBoard.WriteByte(0xEB03C9, 0x3F); // B=255
        Assert.Equal(0xFFFF00FFu, card.GetPaletteEntry(1));

        card.ConfigureMode(2, 1, 8);
        card.MemoryBoard.WriteByte(0x200000, 1);
        card.MemoryBoard.WriteByte(0x200001, 0);

        uint[] fb = new uint[2];
        card.RenderFrame(fb, 2, 1);
        Assert.Equal(0xFFFF00FFu, fb[0]);
        Assert.Equal(0xFF000000u, fb[1]);

        card.ConfigureMode(2, 1, 16);
        card.MemoryBoard.WriteWordBigEndian(0x200000, 0xF800); // pure red RGB565
        card.MemoryBoard.WriteWordBigEndian(0x200002, 0x001F); // pure blue RGB565
        card.RenderFrame(fb, 2, 1);
        Assert.Equal(0xFFFF0000u, fb[0]);
        Assert.Equal(0xFF0000FFu, fb[1]);
    }
}
