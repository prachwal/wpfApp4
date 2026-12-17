namespace WpfApp4.Emu.Machines.Apple2.Tests;

public sealed class Apple2ExpansionCardsTests
{
    [Fact]
    public void MemoryExpansionCardSupports1MiBAutoIncrementAndOutOfRangeDetection()
    {
        Apple2ExpansionBus slots = new();
        Apple2MemoryExpansionCard card = new();
        slots.Insert(Apple2MemoryExpansionCard.Slot, card);

        slots.Write(0xC0C0, 0xFE);
        slots.Write(0xC0C1, 0xFF);
        slots.Write(0xC0C2, 0x0F); // 0x0FFFFE (last 2 bytes of 1 MiB)
        slots.Write(0xC0C3, 0x42);
        slots.Write(0xC0C3, 0x99);
        slots.Write(0xC0C3, 0x77); // 0x100000 -> out of 1 MiB range

        slots.Write(0xC0C0, 0xFE);
        slots.Write(0xC0C1, 0xFF);
        slots.Write(0xC0C2, 0x0F);
        Assert.Equal(0x42, slots.Read(0xC0C3));
        Assert.Equal(0x99, slots.Read(0xC0C3));
        Assert.Equal(0xFF, slots.Read(0xC0C3));
    }

    [Fact]
    public void ClockCardLatchesHostTimeInThunderclockBcdNibbles()
    {
        DateTime fixedTime = new(2026, 12, 17, 8, 5, 9);
        Apple2ClockCard card = new(timeSource: () => fixedTime);
        Apple2ExpansionBus slots = new();
        slots.Insert(Apple2ClockCard.Slot, card);

        // Strobe high latches fixedTime and resets bit index to 0.
        slots.Write(0xC0D0, 0x04);
        slots.Write(0xC0D0, 0x00);

        // First nibble = Month % 10 = 2 (0b0010 -> bits: 0, 1, 0, 0)
        int monthOnes = 0;
        for (int bit = 0; bit < 4; bit++)
        {
            if ((slots.Read(0xC0D0) & 0x80) != 0) monthOnes |= 1 << bit;
            slots.Write(0xC0D0, 0x02);
            slots.Write(0xC0D0, 0x00);
        }
        Assert.Equal(2, monthOnes);
    }
}
