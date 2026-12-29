using WpfApp4.Emu.Machines.Amiga;
using Xunit;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaPicasso4CardTests
{
    [Fact]
    public void Zorro3AutoconfigReportsPicasso4IdentityAndConfiguresBaseAddress()
    {
        var card = new AmigaPicasso4Card();

        Assert.True(card.IsPresentInAutoconfigSpace);
        Assert.Equal(0x8F, card.ReadAutoconfigByte(0xFF000000)); // er_Type hi: 0x8
        Assert.Equal(0x2F, card.ReadAutoconfigByte(0xFF000100)); // er_Type lo: 0x2 (32 MiB, no MEMLIST)
        Assert.Equal(0xEF, card.ReadAutoconfigByte(0xFF000004)); // er_Product ~0x18 hi = 0xE
        Assert.Equal(0x7F, card.ReadAutoconfigByte(0xFF000104)); // er_Product ~0x18 lo = 0x7
        Assert.Equal(0xCF, card.ReadAutoconfigByte(0xFF000008)); // er_Flags ~0x30 hi = 0xC
        Assert.Equal(0xFF, card.ReadAutoconfigByte(0xFF000108)); // er_Flags ~0x30 lo = 0xF
        Assert.Equal(0xFF, card.ReadAutoconfigByte(0xFF000010)); // Mfg 0x0877 inverted
        Assert.Equal(0x7F, card.ReadAutoconfigByte(0xFF000110));
        Assert.Equal(0x8F, card.ReadAutoconfigByte(0xFF000012));
        Assert.Equal(0x8F, card.ReadAutoconfigByte(0xFF000112));

        card.WriteAutoconfigByte(0xFF000046, 0x00);
        card.WriteAutoconfigByte(0xFF000044, 0x40); // $40000000
        Assert.True(card.Configured);
        Assert.False(card.IsPresentInAutoconfigSpace);
        Assert.Equal(0x4000_0000u, card.BaseAddress);
    }

    [Fact]
    public void FourMegabyteVramAndRegistersRenderAllColorDepths()
    {
        var card = new AmigaPicasso4Card();
        card.WriteAutoconfigByte(0xFF000044, 0x40);
        uint baseAddr = card.BaseAddress;

        // 8 bpp via RAMDAC
        card.WriteByte(baseAddr + AmigaPicasso4Card.RegisterOffset + 0x03C8, 2);
        card.WriteByte(baseAddr + AmigaPicasso4Card.RegisterOffset + 0x03C9, 0x00);
        card.WriteByte(baseAddr + AmigaPicasso4Card.RegisterOffset + 0x03C9, 0x3F);
        card.WriteByte(baseAddr + AmigaPicasso4Card.RegisterOffset + 0x03C9, 0x00);
        Assert.Equal(0xFF00FF00u, card.GetPaletteEntry(2));

        uint[] fb = new uint[2];
        card.ConfigureMode(2, 1, 8);
        card.WriteByte(baseAddr, 2);
        card.WriteByte(baseAddr + 1, 0);
        card.RenderFrame(fb, 2, 1);
        Assert.Equal(0xFF00FF00u, fb[0]);
        Assert.Equal(0xFF000000u, fb[1]);

        // 16 bpp RGB565
        card.ConfigureMode(2, 1, 16);
        card.WriteWordBigEndian(baseAddr, 0xF800);
        card.WriteWordBigEndian(baseAddr + 2, 0x001F);
        card.RenderFrame(fb, 2, 1);
        Assert.Equal(0xFFFF0000u, fb[0]);
        Assert.Equal(0xFF0000FFu, fb[1]);

        // 32 bpp XRGB
        card.ConfigureMode(2, 1, 32);
        card.WriteLongBigEndian(baseAddr, 0x00112233u);
        card.WriteLongBigEndian(baseAddr + 4, 0x00AABBCCu);
        card.RenderFrame(fb, 2, 1);
        Assert.Equal(0xFF112233u, fb[0]);
        Assert.Equal(0xFFAABBCCu, fb[1]);
    }
}
