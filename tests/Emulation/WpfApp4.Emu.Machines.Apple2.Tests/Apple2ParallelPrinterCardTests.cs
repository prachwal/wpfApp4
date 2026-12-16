using WpfApp4.Emu.Machines.Apple2;

namespace WpfApp4.Emu.Machines.Apple2.Tests;

public sealed class Apple2ParallelPrinterCardTests
{
    [Fact]
    public void SlotOneLatchNeedsAnExplicitStrobeAndHasNoFirmwareRom()
    {
        List<byte> printed = [];
        Apple2ExpansionBus expansions = new();
        Apple2ParallelPrinterCard card = new(printed.Add);
        expansions.Insert(1, card);

        expansions.Write(0xC090, 0x41);
        Assert.Empty(printed);
        expansions.Write(0xC092, 0);

        Assert.Collection(printed, value => Assert.Equal((byte)0x41, value));
        Assert.False(card.HasSlotRom);
        Assert.False(card.HasExpansionRom);
        Assert.Equal(0xFF, expansions.Read(0xC100));
    }

    [Fact]
    public void StrobeRepeatsTheLatchedByte()
    {
        List<byte> printed = [];
        Apple2ParallelPrinterCard card = new(printed.Add);

        card.WriteIo(0, 0x5A);
        card.WriteIo(2, 0);
        card.WriteIo(2, 0);

        Assert.Collection(printed, value => Assert.Equal((byte)0x5A, value), value => Assert.Equal((byte)0x5A, value));
    }

    [Fact]
    public void CardWithPromExposesSlotRomAndPrintsOnSlotZeroWrite()
    {
        byte[] prom = new byte[Apple2ParallelPrinterCard.RomLength];
        prom[0] = 0x18;
        prom[0xFF] = 0x60;
        List<byte> printed = [];
        Apple2ExpansionBus expansions = new();
        Apple2ParallelPrinterCard card = new(printed.Add, prom);
        expansions.Insert(1, card);

        Assert.True(card.HasSlotRom);
        Assert.Equal(0x18, expansions.Read(0xC100));
        Assert.Equal(0x60, expansions.Read(0xC1FF));
        Assert.Equal(0x00, expansions.Read(0xC090));

        expansions.Write(0xC090, (byte)'H');
        expansions.Write(0xC090, (byte)'I');

        Assert.Equal([(byte)'H', (byte)'I'], printed);
    }
}
