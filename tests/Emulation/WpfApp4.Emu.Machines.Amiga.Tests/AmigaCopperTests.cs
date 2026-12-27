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

    [Fact]
    public void MidLineColor00WaitSplitsScanlineHorizontally()
    {
        // WAIT at line $30, H=$90 wakes at H=$96; MOVE COLOR00 completes at H=$9A -> dot = 0x9A * 4 - 258 = 358.
        AmigaMachine machine = Create(
            Color0, 0x0F00,
            0x3091, 0xFFFE, Color0, 0x00F0,
            0x3101, 0xFFFE, Color0, 0x000F,
            0xFFFF, 0xFFFE);

        RunFrames(machine, 1);

        int row30 = 0x30 - 0x2C;
        Assert.Equal(Red, Row(machine, row30 - 1));
        Assert.Equal(Red, Dot(machine, row30, 0));
        Assert.Equal(Red, Dot(machine, row30, 357));
        Assert.Equal(Green, Dot(machine, row30, 358));
        Assert.Equal(Green, Dot(machine, row30, AmigaProfile.Width - 1));
        Assert.Equal(Blue, Row(machine, row30 + 1));
    }

    [Fact]
    public void MidLineBplcon0Bplcon1AndColor01SplitOnBitplaneLine()
    {
        const ushort bplcon0 = 0x100, bplcon1 = 0x102, color1 = 0x182;
        AmigaMachine machine = CreateWithDma(0x8380,
            0x0E0, 0, 0x0E2, 0x4000,
            bplcon0, 0x1000, bplcon1, 0x0000,
            Color0, 0x0000, color1, 0x0F00,
            0x4071, 0xFFFE, color1, 0x00F0,  // H=$7A -> dot 230: COLOR01 = Green
            0x40A1, 0xFFFE, bplcon1, 0x0001, // H=$AA -> dot 422: BPLCON1 = 1 LoRes pixel delay (2 dots)
            0x40C1, 0xFFFE, bplcon0, 0x0000, // H=$CA -> dot 550: 0 planes
            0xFFFF, 0xFFFE);
        Array.Fill(machine.Bus.ChipRam, (byte)0xAA, 0x4000, 40 * 256);

        RunFrames(machine, 1);

        int row40 = 0x40 - 0x2C;
        Assert.Equal(Red, Dot(machine, row40, 0));      // pixel 0 (bit 7 = 1)
        Assert.Equal(Black, Dot(machine, row40, 2));    // pixel 1 (bit 6 = 0)
        Assert.Equal(Red, Dot(machine, row40, 228));    // pixel 114 (even)
        Assert.Equal(Black, Dot(machine, row40, 230));  // pixel 115 (odd)
        Assert.Equal(Green, Dot(machine, row40, 232));  // pixel 116 (even) with new COLOR01
        Assert.Equal(Black, Dot(machine, row40, 424));  // pixel 212 shifted by 1 LoRes pixel (sees pixel 211 = 0)
        Assert.Equal(Green, Dot(machine, row40, 426));  // pixel 213 shifted by 1 LoRes pixel (sees pixel 212 = 1)
        Assert.Equal(Black, Dot(machine, row40, 550));  // 0 planes -> COLOR00
        Assert.Equal(Black, Dot(machine, row40, 639));
    }

    [Fact]
    public void MidLineSpriteHorizontalReuseDrawsTwiceOnSameLine()
    {
        const ushort spr0Pos = 0x140, spr0Ctl = 0x142, spr0Data = 0x144, spr0DatB = 0x146;
        // HStart $90 -> LoRes 16 (dots 32..63); HStart $160 -> LoRes 224 (dots 448..479).
        ushort pos1 = (0x30 << 8) | 0x48, ctl1 = (0x31 << 8) | 0x00;
        ushort pos2 = (0x30 << 8) | 0xB0, ctl2 = (0x31 << 8) | 0x00;
        AmigaMachine machine = CreateWithDma(0x82A0,
            Color0, 0x0000, 0x1A2, 0x00F0, 0x1A4, 0x000F,
            0x3001, 0xFFFE,
            spr0Pos, pos1, spr0Ctl, ctl1, spr0DatB, 0x0000, spr0Data, 0x8000,
            0x3081, 0xFFFE,
            spr0Pos, pos2, spr0Ctl, ctl2, spr0DatB, 0x8000, spr0Data, 0x0000,
            0x3101, 0xFFFE,
            spr0Ctl, 0x0000,
            0xFFFF, 0xFFFE);

        RunFrames(machine, 1);

        int row30 = 0x30 - 0x2C;
        Assert.Equal(Green, Dot(machine, row30, 32));
        Assert.Equal(Green, Dot(machine, row30, 33));
        Assert.Equal(Black, Dot(machine, row30, 34));
        Assert.Equal(Blue, Dot(machine, row30, 448));
        Assert.Equal(Blue, Dot(machine, row30, 449));
        Assert.Equal(Black, Dot(machine, row30, 450));
    }

    [Fact]
    public void MidLineModuloAppliesToCurrentLineOnlyWhenWrittenBeforeFetchEnd()
    {
        const ushort bplcon0 = 0x100, bpl1Mod = 0x108, bpl2Mod = 0x10A;
        // Post-fetch write at H=$D8 (wakes $DE, MOVE completes $E2 >= fetchEndH $D8): applies to NEXT line, not line $30.
        AmigaMachine postFetch = CreateWithDma(0x8380,
            bplcon0, 0x2000, bpl1Mod, 0, bpl2Mod, 0,
            0x3001, 0xFFFE, 0x0E0, 0, 0x0E2, 0x4000, 0x0E4, 0, 0x0E6, 0x6000,
            0x30D9, 0xFFFE, bpl1Mod, 40, bpl2Mod, 20,
            0xFFFF, 0xFFFE);
        postFetch.Machine.Run((long)AmigaProfile.CpuCyclesPerLine * (0x30 + 1), CancellationToken.None);
        Assert.Equal(0x4028u, postFetch.Bus.Custom.Denise.Capture().BitplanePointers[0]);
        Assert.Equal(0x6028u, postFetch.Bus.Custom.Denise.Capture().BitplanePointers[1]);
        postFetch.Machine.Run(AmigaProfile.CpuCyclesPerLine, CancellationToken.None);
        Assert.Equal(0x4028u + 40u + 40u, postFetch.Bus.Custom.Denise.Capture().BitplanePointers[0]);
        Assert.Equal(0x6028u + 40u + 20u, postFetch.Bus.Custom.Denise.Capture().BitplanePointers[1]);

        // Pre-fetch write at H=$90 (MOVE completes $9A < fetchEndH $D8): applies to line $30 immediately.
        AmigaMachine preFetch = CreateWithDma(0x8380,
            bplcon0, 0x2000, bpl1Mod, 0, bpl2Mod, 0,
            0x3001, 0xFFFE, 0x0E0, 0, 0x0E2, 0x4000, 0x0E4, 0, 0x0E6, 0x6000,
            0x3091, 0xFFFE, bpl1Mod, 40, bpl2Mod, 20,
            0xFFFF, 0xFFFE);
        preFetch.Machine.Run((long)AmigaProfile.CpuCyclesPerLine * (0x30 + 1), CancellationToken.None);
        Assert.Equal(0x4028u + 40u, preFetch.Bus.Custom.Denise.Capture().BitplanePointers[0]);
        Assert.Equal(0x6028u + 20u, preFetch.Bus.Custom.Denise.Capture().BitplanePointers[1]);
    }

    [Fact]
    public void MidLineBitplanePointerRewriteFetchesFromNewPointerAndAdvancesRemainingBytes()
    {
        AmigaMachine machine = CreateWithDma(0x8380,
            0x0E0, 0, 0x0E2, 0x4000, 0x100, 0x1000, 0x108, 0,
            Color0, 0x0000, 0x182, 0x0F00,
            0x3091, 0xFFFE, 0x0E2, 0x5000, // H=$9A -> dot 358, originCol = ((358 / 16) & ~1) = 22
            0x3101, 0xFFFE, 0x100, 0x0000,
            0xFFFF, 0xFFFE);
        Array.Fill(machine.Bus.ChipRam, (byte)0x00, 0x4000, 40);
        Array.Fill(machine.Bus.ChipRam, (byte)0xFF, 0x5000, 40);

        machine.Machine.Run((long)AmigaProfile.CpuCyclesPerLine * (0x30 + 1), CancellationToken.None);

        int row30 = 0x30 - 0x2C;
        Assert.Equal(Black, Dot(machine, row30, 0));
        Assert.Equal(Black, Dot(machine, row30, 350));
        Assert.Equal(Red, Dot(machine, row30, 368));
        Assert.Equal(Red, Dot(machine, row30, 639));
        Assert.Equal(0x5000u + 18u, machine.Bus.Custom.Denise.Capture().BitplanePointers[0]);
    }

    [Fact]
    public void MidLineHamCarriesHeldColourAcrossColor00AndBplcon0Writes()
    {
        AmigaMachine machine = CreateWithDma(0x8380,
            0x0E0, 0, 0x0E2, 0x4000, 0x0E4, 0, 0x0E6, 0x4100, 0x0E8, 0, 0x0EA, 0x4200,
            0x0EC, 0, 0x0EE, 0x4300, 0x0F0, 0, 0x0F2, 0x4400, 0x0F4, 0, 0x0F6, 0x4500,
            0x100, 0x6800, Color0, 0x0000,
            0x2C91, 0xFFFE, Color0, 0x000F, 0x100, 0x5800, // mid-line COLOR00 -> Blue and BPLCON0 6->5 planes HAM at dots 358/374
            0x2D01, 0xFFFE, 0x100, 0x0000,
            0xFFFF, 0xFFFE);
        // Pixel 0: 0x2F (modify Red = 15 -> #FFFF0000); pixels 1..199: 0x10 (modify Blue = 0, keeps Red = 15);
        // Pixel 190 (dot 380, after both writes): 0x35 -> 5 planes keeps bits 0..4 = 0x15 (modify Blue = 5? Wait: 5 planes keeps 0..4, bit 5 is 0 -> value 0x15 = modify Blue = 5!).
        // If held stayed Red = 15 (#FFFF0000), modifying Blue = 5 gives #FFFF0055 (NOT #00000055!).
        SetHamPixel(machine.Bus.ChipRam, 0, 0x2F);
        for (int x = 1; x < 200; x++) SetHamPixel(machine.Bus.ChipRam, x, x == 190 ? 0x15 : 0x10);

        RunFrames(machine, 1);

        Assert.Equal(0xFFFF0000u, Dot(machine, 0, 0));
        Assert.Equal(0xFFFF0055u, Dot(machine, 0, 380));
    }

    [Fact]
    public void CopperWaitWithBfdZeroWakesOnExactLineWhenSteppedBlitterFinishes()
    {
        // Copper sets COLOR00=Black, waits for line $30 with BFD=0 ($3001, $7FFE), then sets COLOR00=Red.
        // Blit takes ~80 lines (BLTPRI=1: 36,000 cycles / 446 cycles per line = 81 lines -> finishes on line $50).
        AmigaMachine machine = CreateWithDma(0x86C0, // DMAEN | BLTPRI | COPEN | BLTEN
            Color0, 0x0000,
            0x3001, 0x7FFE,
            Color0, 0x0F00,
            0xFFFF, 0xFFFE);
        // 150 rows * 60 words * 4 cycles = 36,000 cycles -> finishes on line 80 ($50) after 446 cycles/line * 80 = 35,680.
        Write(machine, 0x040, 0x0000);
        Write(machine, 0x042, 0x0000);
        Write(machine, 0x058, (150 << 6) | 60);

        RunFrames(machine, 1);

        // Before finish line ($50): still Black. At and after finish line ($50): Red.
        Assert.Equal(Black, Row(machine, 0x30 - 0x2C));
        Assert.Equal(Black, Row(machine, 0x50 - 0x2C - 1));
        Assert.Equal(Red, Row(machine, 0x50 - 0x2C));
    }

    [Fact]
    public void MidLineSplitWithPreWindowDdfStrtPreservesLeftScrollWordAndPointerAdvance()
    {
        // DDFSTRT=$30 fetches one extra word before DIWSTRT=$81 (fetchStart = -32 dots, 21 words = 42 bytes/line).
        // With BPLCON1 scroll=8, pixels 0..7 come from word 0 (bytes 0..1). A mid-line COLOR01 write must NOT skip
        // word 0 or under-advance BPL1PT by 2 bytes.
        const uint PlaneStart = 0x4000;
        const int StartLine = 0x80;
        const int Row0 = StartLine - 0x2C;
        AmigaMachine machine = CreateWithDma(0x8380,
            0x008E, 0x8081, // DIWSTRT ($80)
            0x0090, 0x82C1, // DIWSTOP ($82 -> 2 lines: $80 and $81; bit 15=1 means V8=0)
            0x0092, 0x0030, // DDFSTRT ($30 -> 21 words = 42 bytes/line)
            0x0094, 0x00D0, // DDFSTOP
            0x0100, 0x1200, // 1 plane LoRes
            0x0102, 0x0008, // BPLCON1 PF1 scroll = 8 LoRes pixels
            0x0108, 0x0000, // BPL1MOD = 0
            0x00E0, 0x0000,
            0x00E2, (ushort)PlaneStart,
            0x0180, 0x0000, // COLOR00 = Black
            0x0182, 0x0F00, // COLOR01 = Red
            0x8091, 0xFFFE, // WAIT mid-line on row 0 ($80, H=$90)
            0x0182, 0x00F0, // COLOR01 = Green
            0xFFFF, 0xFFFE);

        // Fill word 0..20 of line 0 (42 bytes) with 0xFF so scrolled pixels 0..7 from word 0 must be Red.
        Array.Fill(machine.Bus.ChipRam, (byte)0xFF, (int)PlaneStart, 42);
        // Line 1 (at PlaneStart + 42) is zero, so row 1 should be Black.
        Array.Clear(machine.Bus.ChipRam, (int)PlaneStart + 42, 42);

        RunFrames(machine, 1);

        Assert.Equal(Red, Dot(machine, Row0, 0));     // word 0 shifted into x=0..7 must NOT be skipped
        Assert.Equal(Red, Dot(machine, Row0, 14));    // still word 0 (LoRes pixel 7)
        Assert.Equal(Green, Dot(machine, Row0, 400)); // right of mid-line COLOR01 split
        Assert.Equal(Black, Dot(machine, Row0 + 1, 0));   // row 1 read cleanly from PlaneStart + 42
        Assert.Equal(PlaneStart + 84u, machine.Bus.Custom.Denise.Capture().BitplanePointers[0]); // 2 lines * 42 bytes
    }

    [Fact]
    public void MidLineBitplanePointerHighLowPairDoesNotRenderTornPointer()
    {
        // Initial BPL1PT = $004000 (0x00 -> Black). Torn pointer $014000 has 0xFF -> Red; target $015000 has 0xFF -> Red.
        // Between BPL1PTH ($0001) at dot 358 and BPL1PTL ($5000) at dot 374, dots 358..373 must still render Black from $004000.
        AmigaMachine machine = CreateWithDma(0x8380,
            0x0E0, 0x0000, 0x0E2, 0x4000, 0x100, 0x1000, 0x108, 0,
            Color0, 0x0000, 0x182, 0x0F00,
            0x3091, 0xFFFE,
            0x0E0, 0x0001, // completes at H=$9A -> dot 358
            0x0E2, 0x5000, // completes at H=$9E -> dot 374, origin = 22 (dot 352)
            0x3101, 0xFFFE, 0x100, 0x0000,
            0xFFFF, 0xFFFE);
        Array.Fill(machine.Bus.ChipRam, (byte)0x00, 0x004000, 40);
        Array.Fill(machine.Bus.ChipRam, (byte)0xFF, 0x014000, 40);
        Array.Fill(machine.Bus.ChipRam, (byte)0xFF, 0x015000, 40);

        machine.Machine.Run((long)AmigaProfile.CpuCyclesPerLine * (0x30 + 1), CancellationToken.None);

        int row30 = 0x30 - 0x2C;
        Assert.Equal(Black, Dot(machine, row30, 0));
        Assert.Equal(Black, Dot(machine, row30, 358));
        Assert.Equal(Black, Dot(machine, row30, 372));
        Assert.Equal(Red, Dot(machine, row30, 384));
        Assert.Equal(Red, Dot(machine, row30, 639));
        Assert.Equal(0x015000u + 18u, machine.Bus.Custom.Denise.Capture().BitplanePointers[0]);
    }

    [Fact]
    public void MidLineBplcon0OffThenOnResumesFromAdvancedBitplanePointer()
    {
        // Bytes 0..9 ($4000..$4009) = 0xAA (even Red, odd Black). Bytes 10..39 ($400A..$4027) = 0xFF (all Red).
        // Plane 0 turns OFF at dot 166 (origin = 10 -> advances BPL1PT to $400A) and back ON at dot 358 (origin = 22).
        AmigaMachine machine = CreateWithDma(0x8380,
            0x08E, 0x3081,
            0x0E0, 0x0000, 0x0E2, 0x4000, 0x100, 0x1000, 0x108, 0,
            Color0, 0x0000, 0x182, 0x0F00,
            0x3061, 0xFFFE, 0x100, 0x0000, // H=$6A -> dot 166, origin 10
            0x3091, 0xFFFE, 0x100, 0x1000, // H=$9A -> dot 358, origin 22
            0x3101, 0xFFFE, 0x100, 0x0000,
            0xFFFF, 0xFFFE);
        Array.Fill(machine.Bus.ChipRam, (byte)0xAA, 0x4000, 10);
        Array.Fill(machine.Bus.ChipRam, (byte)0xFF, 0x400A, 30);

        machine.Machine.Run((long)AmigaProfile.CpuCyclesPerLine * (0x30 + 1), CancellationToken.None);

        int row30 = 0x30 - 0x2C;
        Assert.Equal(Red, Dot(machine, row30, 0));
        Assert.Equal(Black, Dot(machine, row30, 2));
        Assert.Equal(Black, Dot(machine, row30, 200));
        Assert.Equal(Red, Dot(machine, row30, 368));
        Assert.Equal(Red, Dot(machine, row30, 370));
        Assert.Equal(0x4000u + 28u, machine.Bus.Custom.Denise.Capture().BitplanePointers[0]);
    }

    [Fact]
    public void EarlyHamColor00BeforeDotZeroUpdatesInitialHamHeldColor()
    {
        // Wait $2C31 wakes at H=$30 -> $36; MOVE COLOR00=Red completes at H=$3A (targetDot <= 0, before 6-plane DMA blocks even slots).
        // A later split at H=$9A forces segmented rendering from dot 0, which must pick up Red as initial HAM held color.
        AmigaMachine machine = CreateWithDma(0x8380,
            0x0E0, 0, 0x0E2, 0x4000, 0x0E4, 0, 0x0E6, 0x4100, 0x0E8, 0, 0x0EA, 0x4200,
            0x0EC, 0, 0x0EE, 0x4300, 0x0F0, 0, 0x0F2, 0x4400, 0x0F4, 0, 0x0F6, 0x4500,
            0x100, 0x6800, Color0, 0x0000,
            0x2C31, 0xFFFE, Color0, 0x0F00,
            0x2C91, 0xFFFE, 0x182, 0x0000,
            0x2D01, 0xFFFE, 0x100, 0x0000,
            0xFFFF, 0xFFFE);
        SetHamPixel(machine.Bus.ChipRam, 0, 0x1F); // modify Blue = 15, keeping Red = 15 from COLOR00

        RunFrames(machine, 1);

        Assert.Equal(0xFFFF00FFu, Dot(machine, 0, 0));
    }

    [Fact]
    public void EarlyDiwStopBeforeDotZeroClosesVerticalWindowForCurrentLine()
    {
        AmigaMachine machine = CreateWithDma(0x8380,
            0x08E, 0x8081, 0x090, 0xF4C1,
            0x0E0, 0, 0x0E2, 0x4000, 0x100, 0x1000, 0x108, 0,
            Color0, 0x0000, 0x182, 0x0F00,
            0x8035, 0xFFFE, 0x090, 0x80C1, // H=$3E (targetDot <= 0): DIWSTOP V=$80 closes DIW on beam $80
            0x8091, 0xFFFE, 0x182, 0x00F0,
            0xFFFF, 0xFFFE);
        Array.Fill(machine.Bus.ChipRam, (byte)0xFF, 0x4000, 40);

        machine.Machine.Run((long)AmigaProfile.CpuCyclesPerLine * (0x80 + 1), CancellationToken.None);

        int row80 = 0x80 - 0x2C;
        Assert.Equal(Black, Dot(machine, row80, 0));
        Assert.Equal(Black, Dot(machine, row80, 400));
        Assert.Equal(0x4000u, machine.Bus.Custom.Denise.Capture().BitplanePointers[0]);
    }

    [Fact]
    public void MidLineHiresSwitchCommitsLoresBytesAndUpdatesPlaneOrigin()
    {
        // LoRes (40 bytes/line) until dot 358 (origin 22 -> BPL1PT advances to $4016), then HiRes (80 bytes/line,
        // fetchStart = -16, origin at dot 358 = 46 -> remaining = 80 - 46 = 34 bytes -> final BPL1PT = $4038).
        // Dot 384 is HiRes column 50 (relCol = 4 -> reads $401A).
        AmigaMachine machine = CreateWithDma(0x8380,
            0x08E, 0x3081,
            0x0E0, 0, 0x0E2, 0x4000, 0x100, 0x1000, 0x108, 0,
            Color0, 0x0000, 0x182, 0x0F00,
            0x3091, 0xFFFE, 0x100, 0x9000, // switch to HiRes 1 plane at dot 358
            0x3101, 0xFFFE, 0x100, 0x0000,
            0xFFFF, 0xFFFE);
        Array.Fill(machine.Bus.ChipRam, (byte)0xFF, 0x4000, 22);
        machine.Bus.ChipRam[0x401A] = 0xFF;

        machine.Machine.Run((long)AmigaProfile.CpuCyclesPerLine * (0x30 + 1), CancellationToken.None);

        int row30 = 0x30 - 0x2C;
        Assert.Equal(Red, Dot(machine, row30, 0));
        Assert.Equal(Red, Dot(machine, row30, 384));
        Assert.Equal(0x4038u, machine.Bus.Custom.Denise.Capture().BitplanePointers[0]);
    }

    [Fact]
    public void SixPlaneBitplaneDmaContentionDelaysCopperMovesPastFetchWindow()
    {
        // In 6-plane LoRes (BPLCON0=$6600) inside DDFSTRT=$38..DDFSTOP=$D0, bitplane DMA claims 2 of 4 even slots
        // per 8-clock block, so each Copper MOVE takes 8 colour clocks instead of 4.
        // 16 MOVEs after WAIT $3059 reach H>$D8 (past fetch end), so subsequent BPL1PT/BPL2PT reloads start cleanly
        // on line $31 without mid-line advance skew.
        List<ushort> list =
        [
            0x08E, 0x3081, 0x090, 0x32C1,
            0x092, 0x0038, 0x094, 0x00D0,
            0x100, 0x6600, 0x108, 0x0000, 0x10A, 0x0000,
            0x0E0, 0x0000, 0x0E2, 0x2000,
            0x0E4, 0x0000, 0x0E6, 0x3000,
            0x3059, 0xFFFE
        ];
        for (int i = 0; i < 16; i++) { list.Add(0x182); list.Add(0x0111); }
        list.AddRange([
            0x100, 0x5200,
            0x0E0, 0x0000, 0x0E2, 0x4000,
            0x0E4, 0x0000, 0x0E6, 0x5000,
            0xFFFF, 0xFFFE
        ]);

        AmigaMachine machine = CreateWithDma(0x8380, [.. list]);
        machine.Machine.Run((long)AmigaProfile.CpuCyclesPerLine * (0x31 + 1), CancellationToken.None);

        uint[] pointers = machine.Bus.Custom.Denise.Capture().BitplanePointers;
        Assert.Equal(0x4000u + 40u, pointers[0]); // exactly 1 full line ($31) from $4000
        Assert.Equal(0x5000u + 40u, pointers[1]); // exactly 1 full line ($31) from $5000, zero inter-plane skew
    }

    private static void SetHamPixel(byte[] chipRam, int x, int value)
    {
        byte mask = (byte)(0x80 >> (x & 7));
        int byteIndex = x >> 3;
        for (int plane = 0; plane < 6; plane++)
            if (((value >> plane) & 1) != 0) chipRam[0x4000 + plane * 0x100 + byteIndex] |= mask;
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
    private static uint Dot(AmigaMachine machine, int row, int dot) => machine.Bus.Custom.Denise.Frame[2 * row * AmigaProfile.Width + dot];
}
