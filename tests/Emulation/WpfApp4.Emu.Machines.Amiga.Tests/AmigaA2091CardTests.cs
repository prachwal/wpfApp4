using WpfApp4.Emu.Machines.Amiga;
using Xunit;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaA2091CardTests
{
    [Fact]
    public void InterleaveU13U12PlacesU13AtEvenAndU12AtOddOffsets()
    {
        byte[] interleaved = AmigaA2091Card.InterleaveU13U12([0x90, 0x00, 0x40], [0x00, 0x88, 0x0E]);
        Assert.Equal([0x90, 0x00, 0x00, 0x88, 0x40, 0x0E], interleaved);
    }

    [Fact]
    public void AutoconfigReportsA2091IdentityAndConfiguresBaseAddress()
    {
        var card = new AmigaA2091Card(new byte[16384]);

        Assert.True(card.IsPresentInAutoconfigSpace);
        Assert.Equal(0xDF, card.ReadAutoconfigByte(0xE80000));
        Assert.Equal(0x1F, card.ReadAutoconfigByte(0xE80002));
        Assert.Equal(0xFF, card.ReadAutoconfigByte(0xE80004));
        Assert.Equal(0xCF, card.ReadAutoconfigByte(0xE80006));
        Assert.Equal(0xFF, card.ReadAutoconfigByte(0xE80010));
        Assert.Equal(0xDF, card.ReadAutoconfigByte(0xE80012));
        Assert.Equal(0xFF, card.ReadAutoconfigByte(0xE80014));
        Assert.Equal(0xDF, card.ReadAutoconfigByte(0xE80016));
        Assert.Equal(0xDF, card.ReadAutoconfigByte(0xE80028));
        Assert.Equal(0xFF, card.ReadAutoconfigByte(0xE8002A));

        card.WriteAutoconfigByte(0xE8004A, 0x90);
        card.WriteAutoconfigByte(0xE80048, 0xE0);

        Assert.True(card.Configured);
        Assert.False(card.IsPresentInAutoconfigSpace);
        Assert.Equal(0xE90000u, card.BaseAddress);
    }

    [Fact]
    public void RomMapsWithPowerOfTwoMaskStartingAtDiagVectorOffset()
    {
        var rom = new byte[16384];
        rom[0x0000] = 0xAA;
        rom[0x2000] = 0x90;
        var card = new AmigaA2091Card(rom);
        card.WriteAutoconfigByte(0xE8004A, 0x90);
        card.WriteAutoconfigByte(0xE80048, 0xE0);

        Assert.Equal(0x90, card.ReadByte(0xE92000));
        Assert.Equal(0xAA, card.ReadByte(0xE94000));
        Assert.Equal(0x90, card.ReadByte(0xE96000));
    }

    [Fact]
    public void Dmac01CntrTranslatesIntEnAndDdirWithoutTriggeringPrest()
    {
        var card = new AmigaA2091Card(new byte[16384]);
        card.WriteAutoconfigByte(0xE8004A, 0x90);
        card.WriteAutoconfigByte(0xE80048, 0xE0);

        card.WriteByte(0xE90043, 0x39); // TCEN | INTEN | DDIR | bit0

        Assert.Equal(0x39, card.ReadByte(0xE90043));
        Assert.Equal(0x06, card.Scsi.Cntr); // SDMAC INTEN (0x04) | DDIR (0x02), no PREST (0x10)
    }
}
