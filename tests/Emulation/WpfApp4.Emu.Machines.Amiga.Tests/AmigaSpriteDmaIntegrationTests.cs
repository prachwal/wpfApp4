using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaSpriteDmaIntegrationTests
{
    [Theory]
    [InlineData((ushort)0x0020, false)] // SPREN without DMAEN
    [InlineData((ushort)0x0200, false)] // DMAEN without SPREN
    [InlineData((ushort)0x8220, true)]  // both enabled
    public void SpriteListRequiresDmaMasterAndSpriteEnable(ushort dmacon, bool fetches)
    {
        AmigaMachine machine = CreateWithSpriteList();
        Write(machine, AmigaCustomChips.DmaconOffset, dmacon);

        AdvanceLines(machine, 26); // through beam line 25, when the sprite list starts

        Assert.Equal(fetches ? 0x2004u : 0x2000u, machine.Bus.Custom.Denise.Capture().Sprites!.Pointers[0]);
    }

    [Fact]
    public void DisablingSpriteDmaMidSpriteStopsFurtherChipRamFetches()
    {
        AmigaMachine machine = CreateWithSpriteList();
        Write(machine, AmigaCustomChips.DmaconOffset, 0x8220);
        AdvanceLines(machine, 0x31); // through beam line $30, which fetches the first sprite data row
        Assert.Equal(0x2008u, machine.Bus.Custom.Denise.Capture().Sprites!.Pointers[0]);

        Write(machine, AmigaCustomChips.DmaconOffset, 0x0020); // keep SPREN, clear DMAEN
        AdvanceLines(machine, 3);

        Assert.Equal(0x2008u, machine.Bus.Custom.Denise.Capture().Sprites!.Pointers[0]);
    }

    [Fact]
    public void PointerPositionSurvivesTheEndOfListWordsAndResets()
    {
        AmigaMachine machine = CreateWithSpriteList();
        Assert.False(machine.Bus.Custom.Denise.TryGetPointerPosition(out _, out _));
        Write(machine, AmigaCustomChips.DmaconOffset, 0x8220);

        AdvanceLines(machine, 0x2F); // the list started at line 25: the POS/CTL words are fetched
        Assert.True(machine.Bus.Custom.Denise.TryGetPointerPosition(out int x, out int y));
        Assert.Equal((0x120 - 0x80) * 2, x); // HSTART $90 << 1, LoRes pixel from $80, two dots each
        Assert.Equal((0x30 - 0x2C) * 2, y);  // beam line $30, picture starts at $2C, two frame rows a line

        AdvanceLines(machine, 8); // the end-of-list words (0, 0) are fetched at VSTOP: the position stays
        Assert.True(machine.Bus.Custom.Denise.TryGetPointerPosition(out int xAfter, out int yAfter));
        Assert.Equal((x, y), (xAfter, yAfter));

        machine.Reset();
        Assert.False(machine.Bus.Custom.Denise.TryGetPointerPosition(out _, out _));
    }

    private static AmigaMachine CreateWithSpriteList()
    {
        byte[] rom = new byte[256 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1;
        rom[0x100] = 0x60; rom[0x101] = 0xFE;
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], rom);
        machine.Reset();
        byte[] chip = machine.Bus.ChipRam;
        PutWord(chip, 0x2000, (ushort)((0x30 << 8) | 0x90)); // sprite starts at beam line $30
        PutWord(chip, 0x2002, (ushort)((0x32 << 8) | 0x90)); // stops at beam line $32
        PutWord(chip, 0x2004, 0x8000);
        PutWord(chip, 0x2006, 0);
        PutWord(chip, 0x2008, 0);
        PutWord(chip, 0x200A, 0);
        Write(machine, 0x120, 0);
        Write(machine, 0x122, 0x2000);
        return machine;
    }

    private static void PutWord(byte[] memory, int address, ushort value)
    {
        memory[address] = (byte)(value >> 8);
        memory[address + 1] = (byte)value;
    }

    private static void Write(AmigaMachine machine, ushort register, ushort value) =>
        machine.Bus.WriteWordBigEndian(AmigaBus.CustomStart + register, value, M68kFunctionCode.SupervisorData);

    private static void AdvanceLines(AmigaMachine machine, int count)
    {
        for (int line = 0; line < count; line++) machine.Clock.Advance(AmigaProfile.CpuCyclesPerLine);
    }
}

