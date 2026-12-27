using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

// Amiga Hardware Reference Manual, chapter 2 (Coprocessor Hardware). Frame row 0 is beam line $2C.
public sealed class AmigaCopperTests
{
    private const uint Red = 0xFFFF0000, Green = 0xFF00FF00, Blue = 0xFF0000FF, Black = 0xFF000000;
    private const ushort Color0 = 0x180;
    private const uint ListAddress = 0x1000;

    [Fact]
    public void WaitsFollowTheBeamPastLine255AndTheListRestartsEveryFrame()
    {
        AmigaMachine machine = Create(
            Color0, 0x0F00,
            0x6001, 0xFFFE, Color0, 0x00F0,        // line $60
            0xFFDF, 0xFFFE, 0x2001, 0xFFFE,        // end of line 255, then line $120
            Color0, 0x000F,
            0xFFFF, 0xFFFE);

        RunFrames(machine, 2);

        Assert.Equal(Red, Row(machine, 0));
        Assert.Equal(Red, Row(machine, 0x60 - 0x2C - 1));
        Assert.Equal(Green, Row(machine, 0x60 - 0x2C));
        Assert.Equal(Green, Row(machine, 0x120 - 0x2C - 1));
        Assert.Equal(Blue, Row(machine, 0x120 - 0x2C));
        Assert.Equal(Blue, Row(machine, 255));
    }

    [Fact]
    public void AWaitLateInALineChangesTheNextLine()
    {
        AmigaMachine machine = Create(Color0, 0x0F00, 0x60DF, 0xFFFE, Color0, 0x00F0, 0xFFFF, 0xFFFE);

        RunFrames(machine, 2);

        Assert.Equal(Red, Row(machine, 0x60 - 0x2C));
        Assert.Equal(Green, Row(machine, 0x60 - 0x2C + 1));
    }

    [Theory]
    [InlineData((ushort)0x0000, false)] // copper DMA off
    [InlineData((ushort)0x8080, false)] // COPEN without the DMA master bit
    [InlineData((ushort)0x8280, true)]
    public void RunsOnlyWithCopperDma(ushort dmacon, bool runs)
    {
        AmigaMachine machine = CreateWithDma(dmacon, Color0, 0x0F00, 0xFFFF, 0xFFFE);

        RunFrames(machine, 2);

        Assert.Equal(runs ? Red : Black, Row(machine, 0));
    }

    [Theory]
    [InlineData((ushort)0x020, (ushort)0, false)] // below $40 never
    [InlineData((ushort)0x020, (ushort)2, false)]
    [InlineData((ushort)0x040, (ushort)0, false)] // $40-$7E only with COPCON danger
    [InlineData((ushort)0x040, (ushort)2, true)]
    public void AForbiddenMoveStopsTheListUntilTheNextFrame(ushort register, ushort copcon, bool continues)
    {
        AmigaMachine machine = Create(Color0, 0x0F00, register, 0, Color0, 0x00F0, 0xFFFF, 0xFFFE);
        Write(machine, 0x02E, copcon);

        RunFrames(machine, 2);

        Assert.Equal(continues ? Green : Red, Row(machine, 0));
    }

    [Fact]
    public void SkipJumpsOverOneInstructionOnceTheBeamIsThere()
    {
        // Skip (line >= 0 is always true) hides the first move; the second skip (line $F0) does not fire at the top.
        AmigaMachine machine = Create(0x0001, 0xFF01, Color0, 0x0F00, 0xF001, 0xFF01, Color0, 0x00F0, 0xFFFF, 0xFFFE);

        RunFrames(machine, 2);

        Assert.Equal(Green, Row(machine, 0));
    }

    [Fact]
    public void CopperRaisesItsInterrupt()
    {
        AmigaMachine machine = Create(0x09C, 0x8010, 0xFFFF, 0xFFFE);
        Write(machine, AmigaCustomChips.IntenaOffset, 0xC010);

        RunFrames(machine, 1);

        Assert.Equal(3, machine.Bus.InterruptLevel);
    }

    [Fact]
    public void SnapshotKeepsTheListAddress()
    {
        AmigaMachine machine = Create(Color0, 0x0F00, 0xFFFF, 0xFFFE);
        AmigaMachineSnapshot snapshot = machine.Capture();
        Write(machine, 0x082, 0x2000);

        machine.Restore(snapshot);
        RunFrames(machine, 2);

        Assert.Equal(Red, Row(machine, 0));
    }

    [Fact]
    public void BitplanesNeedBitplaneDma()
    {
        AmigaMachine machine = Create(0x100, 0x1000, 0x182, 0x0F00, 0x0E0, 0, 0x0E2, 0x4000, 0xFFFF, 0xFFFE);
        Array.Fill(machine.Bus.ChipRam, (byte)0xFF, 0x4000, 40 * 256);

        RunFrames(machine, 2);
        Assert.Equal(Black, Row(machine, 0));

        Write(machine, AmigaCustomChips.DmaconOffset, 0x8100);
        RunFrames(machine, 2);
        Assert.Equal(Red, Row(machine, 0));
    }

    [Fact]
    public void OverwritingALatchedWaitInChipRamDoesNotWakeTheCopperMidFrame()
    {
        // Copper sets COLOR00 to Red, then sleeps on $FFFF $FFFE (end of list).
        // Overwriting that WAIT in Chip RAM mid-frame must not wake Copper until the next vertical blank.
        AmigaMachine machine = Create(Color0, 0x0F00, 0xFFFF, 0xFFFE);
        machine.Machine.Run(AmigaProfile.CpuCyclesPerLine * 50, CancellationToken.None);

        // Overwrite the $FFFF $FFFE at ListAddress + 4 with MOVE COLOR00, Green + $FFFF $FFFE.
        uint waitAddr = ListAddress + 4;
        machine.Bus.ChipRam[waitAddr] = (byte)(Color0 >> 8);
        machine.Bus.ChipRam[waitAddr + 1] = (byte)(Color0 & 0xFF);
        machine.Bus.ChipRam[waitAddr + 2] = 0x00;
        machine.Bus.ChipRam[waitAddr + 3] = 0xF0;
        machine.Bus.ChipRam[waitAddr + 4] = 0xFF;
        machine.Bus.ChipRam[waitAddr + 5] = 0xFF;
        machine.Bus.ChipRam[waitAddr + 6] = 0xFF;
        machine.Bus.ChipRam[waitAddr + 7] = 0xFE;

        // Run the rest of the current frame: Copper must remain latched on the original WAIT.
        machine.Machine.Run(AmigaProfile.CpuCyclesPerLine * 200, CancellationToken.None);
        Assert.Equal(Red, Row(machine, 150));

        // On the next frame (after VBlank restart), Copper reads the updated list and draws Green.
        RunFrames(machine, 1);
        Assert.Equal(Green, Row(machine, 150));
    }

    private static AmigaMachine Create(params ushort[] list) => CreateWithDma(0x8280, list);

    private static AmigaMachine CreateWithDma(ushort dmacon, params ushort[] list)
    {
        byte[] rom = new byte[256 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1;
        rom[0x100] = 0x60; rom[0x101] = 0xFE; // BRA self
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], rom);
        machine.Reset();
        for (int i = 0; i < list.Length; i++)
        {
            machine.Bus.ChipRam[ListAddress + i * 2] = (byte)(list[i] >> 8);
            machine.Bus.ChipRam[ListAddress + i * 2 + 1] = (byte)list[i];
        }
        Write(machine, 0x080, 0);
        Write(machine, 0x082, (ushort)ListAddress);
        Write(machine, 0x088, 0);
        if (dmacon != 0) Write(machine, AmigaCustomChips.DmaconOffset, dmacon);
        return machine;
    }

    private static void Write(AmigaMachine machine, ushort register, ushort value) =>
        machine.Bus.WriteWordBigEndian(AmigaBus.CustomStart + register, value, M68kFunctionCode.SupervisorData);

    private static void RunFrames(AmigaMachine machine, int frames) =>
        machine.Machine.Run((long)AmigaProfile.FrameCycles * frames, CancellationToken.None);

    // Picture row N is frame rows 2N and 2N+1 (the same colours without interlace); the first one is read here.
    private static uint Row(AmigaMachine machine, int row) => machine.Bus.Custom.Denise.Frame[2 * row * AmigaProfile.Width];
}
