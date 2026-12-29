using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

// Amiga Hardware Reference Manual, chapter 6 (Blitter). Register offsets are relative to $DFF000.
// Expected values are worked out by hand in each comment; none are copied from the code's output.
public sealed class AmigaBlitterTests
{
    private const uint SrcA = 0x1000, SrcB = 0x1100, SrcC = 0x1200, Dst = 0x1300;
    private const uint LineBase = 0x4000; // a 64 x 16 pixel plane, 8 bytes a row
    private const uint Black = 0xFF000000, Red = 0xFFFF0000;
    private static readonly int[] SingRowPixels = [16, 8, 18, 7, 20, 6, 22, 5];
    private static readonly int[] OddPixelsOnRow8 = [17, 8, 19, 8, 21, 8];

    [Fact]
    public void CopyShiftsAndMasksWordsAcrossTheLine()
    {
        AmigaMachine machine = Create();
        PutWords(machine, SrcA, 0xABCD, 0x1234, 0xFFFF);
        SetPointer(machine, 0x050, SrcA); SetPointer(machine, 0x054, Dst);
        Write(machine, 0x044, 0xFF00); Write(machine, 0x046, 0x0FFF); // AFWM, ALWM
        Blit(machine, con0: 0x4000 | 0x0800 | 0x0100 | 0xF0, con1: 0, size: 0x43);
        Finish(machine);

        // w0: 0xABCD & AFWM = 0xAB00, shifted right 4 with prev 0 -> 0x0AB0
        // w1: prev 0xAB00, cur 0x1234 -> 0xAB001234 >> 4 = 0x0AB00123 -> 0x0123
        // w2: prev 0x1234, cur 0xFFFF & ALWM = 0x0FFF -> 0x12340FFF >> 4 = 0x012340FF -> 0x40FF
        Assert.Equal(new ushort[] { 0x0AB0, 0x0123, 0x40FF }, ReadWords(machine, Dst, 3));
    }

    [Theory]
    [InlineData((ushort)0x96, (ushort)0x33CC)] // LF bits 1, 2, 4, 7: XOR of A, B and C
    [InlineData((ushort)0x40, (ushort)0xC000)] // LF bit 6 only: A and B, not C
    public void MintermUsesTheLfBitForEachCombination(ushort lf, ushort expected)
    {
        AmigaMachine machine = Create();
        PutWords(machine, SrcA, 0xF0F0); PutWords(machine, SrcB, 0xFF00); PutWords(machine, SrcC, 0x3C3C);
        SetPointer(machine, 0x050, SrcA); SetPointer(machine, 0x04C, SrcB);
        SetPointer(machine, 0x048, SrcC); SetPointer(machine, 0x054, Dst);
        Blit(machine, con0: (ushort)(0x0F00 | lf), con1: 0, size: 0x41);
        Finish(machine);

        Assert.Equal(new ushort[] { expected }, ReadWords(machine, Dst, 1));
    }

    [Fact]
    public void DescendingCopyMovesWordsUpWithoutOverwritingItsSource()
    {
        AmigaMachine machine = Create();
        PutWords(machine, 0x1000, 1, 2, 3, 4);
        SetPointer(machine, 0x050, 0x1006); SetPointer(machine, 0x054, 0x1008);
        Blit(machine, con0: 0x0900 | 0xF0, con1: 0x0002, size: 0x44); // DESC
        Finish(machine);

        Assert.Equal(new ushort[] { 1, 1, 2, 3, 4 }, ReadWords(machine, 0x1000, 5));
    }

    [Fact]
    public void DOneWordLateKeepsTheOverlappingSourceWordsIntact()
    {
        // Ascending, destination two bytes above the source. Word k is written after word k+1 is read,
        // so the source words are still the old values: 5 6 7 8 -> 5 5 6 7 8.
        AmigaMachine machine = Create();
        PutWords(machine, 0x1000, 5, 6, 7, 8);
        SetPointer(machine, 0x050, 0x1000); SetPointer(machine, 0x054, 0x1002);
        Blit(machine, con0: 0x0900 | 0xF0, con1: 0, size: 0x44);
        Finish(machine);

        Assert.Equal(new ushort[] { 5, 5, 6, 7, 8 }, ReadWords(machine, 0x1000, 5));
    }

    [Fact]
    public void DescendingCopyWithAShiftWorksOnTheSameWordsInReverse()
    {
        // DESC, ASH 4. Word at 0x1002 (0xABCD) is first, prev 0: (0xABCD << 16) >> 12 = 0x000ABCD0 -> 0xBCD0 at 0x1302.
        // Then 0x1000 (0x1234), prev 0xABCD: 0x1234ABCD >> 12 = 0x1234A -> 0x234A at 0x1300.
        AmigaMachine machine = Create();
        PutWords(machine, SrcA, 0x1234, 0xABCD);
        SetPointer(machine, 0x050, 0x1002); SetPointer(machine, 0x054, 0x1302);
        Blit(machine, con0: 0x4000 | 0x0900 | 0xF0, con1: 0x0002, size: 0x42);
        Finish(machine);

        Assert.Equal(new ushort[] { 0x234A, 0xBCD0 }, ReadWords(machine, Dst, 2));
    }

    [Fact]
    public void HeightTwoWithAModuloAdvancesTheRowsAndLeavesTheFinalPointers()
    {
        // Source rows: 0x1000 (1 2) and 0x1008 (3 4); AMOD 4 skips to the next row. Destination is contiguous.
        // Row 0: A 0x1000 -> 0x1004, +4 at the end -> 0x1008. Row 1: 0x1008 -> 0x1010. D 0x1300 -> 0x1308.
        AmigaMachine machine = Create();
        PutWords(machine, 0x1000, 1, 2); PutWords(machine, 0x1008, 3, 4);
        SetPointer(machine, 0x050, SrcA); SetPointer(machine, 0x054, Dst);
        Write(machine, 0x064, 4); // AMOD
        Blit(machine, con0: 0x0900 | 0xF0, con1: 0, size: 0x82); // 2 rows of 2 words
        Finish(machine);

        Assert.Equal(new ushort[] { 1, 2, 3, 4 }, ReadWords(machine, Dst, 4));
        AmigaBlitterSnapshot state = machine.Bus.Custom.Blitter.Capture();
        Assert.Equal(0x1010u, state.PtA);
        Assert.Equal(0x1308u, state.PtD);
    }

    [Fact]
    public void HeightTwoDescendingWithAModuloAdvancesTheRowsAndLeavesTheFinalPointers()
    {
        // Row 0 is the upper block: A 0x100A, 0x1008; row 1 is 0x1002, 0x1000 (values 1 2 3 4 in address order).
        // Destination words are written from 0x1302 down: 4 3 at 0x1302/0x1300, then 2 1 at 0x12FE/0x12FC.
        // A: row 0 ends at 0x1006, -4 at the line end -> 0x1002; row 1 ends at 0x0FFE, -4 -> 0x0FFA.
        // D: 0x1302 -> 0x12FA after four words (no modulo).
        AmigaMachine machine = Create();
        PutWords(machine, 0x1000, 1, 2); PutWords(machine, 0x1008, 3, 4);
        SetPointer(machine, 0x050, 0x100A); SetPointer(machine, 0x054, 0x1302);
        Write(machine, 0x064, 4); // AMOD, subtracted in DESC
        Blit(machine, con0: 0x0900 | 0xF0, con1: 0x0002, size: 0x82); // 2 rows of 2 words
        Finish(machine);

        Assert.Equal(new ushort[] { 1, 2, 3, 4 }, new[] { ReadWord(machine, 0x12FC), ReadWord(machine, 0x12FE), ReadWord(machine, 0x1300), ReadWord(machine, 0x1302) });
        AmigaBlitterSnapshot state = machine.Bus.Custom.Blitter.Capture();
        Assert.Equal(0x0FFAu, state.PtA);
        Assert.Equal(0x12FAu, state.PtD);
    }

    [Theory]
    [InlineData((ushort)0x0008, (ushort)0x0024, (ushort)0x003C)] // inclusive: bits 2 to 5
    [InlineData((ushort)0x0010, (ushort)0x0024, (ushort)0x001C)] // exclusive: bits 2 to 4
    [InlineData((ushort)0x000C, (ushort)0x0000, (ushort)0xFFFF)] // FCI 1: carry starts set
    public void FillIsInclusiveOrExclusiveOfTheRightEdge(ushort con1, ushort source, ushort expected)
    {
        AmigaMachine machine = Create();
        PutWords(machine, SrcA, source);
        SetPointer(machine, 0x050, SrcA); SetPointer(machine, 0x054, Dst);
        Blit(machine, con0: 0x0900 | 0xF0, con1: con1, size: 0x41);
        Finish(machine);

        Assert.Equal(new ushort[] { expected }, ReadWords(machine, Dst, 1));
    }

    [Fact]
    public void FillCarryRunsAcrossTheWordsOfOneLine()
    {
        // 0x0001: carry 0 -> bit 0 is set, every bit 0..15 comes out 1, carry ends 1. Next word 0 gets 0xFFFF too.
        AmigaMachine machine = Create();
        PutWords(machine, SrcA, 0x0001, 0x0000);
        SetPointer(machine, 0x050, SrcA); SetPointer(machine, 0x054, Dst);
        Blit(machine, con0: 0x0900 | 0xF0, con1: 0x0008, size: 0x42);
        Finish(machine);

        Assert.Equal(new ushort[] { 0xFFFF, 0xFFFF }, ReadWords(machine, Dst, 2));
    }

    [Fact]
    public void FciRestartsAtEveryLine()
    {
        // Row 0 ends with carry 1; row 1 starts again from FCI 0, so its zero word stays zero.
        AmigaMachine machine = Create();
        PutWords(machine, SrcA, 0x0001, 0x0000);
        SetPointer(machine, 0x050, SrcA); SetPointer(machine, 0x054, Dst);
        Blit(machine, con0: 0x0900 | 0xF0, con1: 0x0008, size: 0x81);
        Finish(machine);

        Assert.Equal(new ushort[] { 0xFFFF, 0x0000 }, ReadWords(machine, Dst, 2));
    }

    [Fact]
    public void ShifterCarriesTheLastWordAcrossLines()
    {
        // Width 1, ASH 4: row 0 is 0x1234 >> 4 = 0x0123. Row 1: prev 0x1234 (not reset) and cur 0xABCD:
        // 0x1234ABCD >> 4 = 0x01234ABC -> 0x4ABC.
        AmigaMachine machine = Create();
        PutWords(machine, SrcA, 0x1234, 0xABCD);
        SetPointer(machine, 0x050, SrcA); SetPointer(machine, 0x054, Dst);
        Blit(machine, con0: 0x4000 | 0x0900 | 0xF0, con1: 0, size: 0x81);
        Finish(machine);

        Assert.Equal(new ushort[] { 0x0123, 0x4ABC }, ReadWords(machine, Dst, 2));
    }

    [Fact]
    public void UseAOffMasksAndShiftsTheDataRegisterAndKeepsIt()
    {
        // ADAT 0xABCD, AFWM 0x00FF, ALWM 0xFF00, ASH 8. Word 0: 0xABCD & 0x00FF = 0x00CD, prev 0 -> 0x0000.
        // Word 1 (last): 0xABCD & 0xFF00 = 0xAB00, prev 0x00CD -> 0x00CDAB00 >> 8 = 0x0000CDAB -> 0xCDAB.
        AmigaMachine machine = Create();
        Write(machine, 0x074, 0xABCD);
        Write(machine, 0x044, 0x00FF); Write(machine, 0x046, 0xFF00);
        SetPointer(machine, 0x054, Dst);
        Blit(machine, con0: 0x8000 | 0x0100 | 0xF0, con1: 0, size: 0x42);
        Finish(machine);

        Assert.Equal(new ushort[] { 0x0000, 0xCDAB }, ReadWords(machine, Dst, 2));
        Assert.Equal((ushort)0xABCD, machine.Bus.Custom.Blitter.Capture().Adat);
    }

    [Fact]
    public void BdatWrittenByTheCpuShiftsInTheBitsOfThePreviousWord()
    {
        // BSH 4, USEB off, D = B (LF 0xCC). First write 0x00FF: prev 0 -> 0x000F. Second write 0xF000: prev 0x00FF,
        // 0x00FFF000 >> 4 = 0x000FFF00 -> hold 0xFF00.
        AmigaMachine machine = Create();
        Write(machine, 0x042, 0x4000);
        Write(machine, 0x072, 0x00FF);
        Write(machine, 0x072, 0xF000);
        SetPointer(machine, 0x054, Dst);
        Blit(machine, con0: 0x0100 | 0xCC, con1: 0x4000, size: 0x41);
        Finish(machine);

        Assert.Equal(new ushort[] { 0xFF00 }, ReadWords(machine, Dst, 1));
    }

    [Fact]
    public void ABlitLeavesItsLastFetchedWordsForTheNextBlit()
    {
        // Blit 1 copies 0x0011, 0x0022 (USEA). ADAT is then 0x0022, the last word fetched.
        // Blit 2 has USEA off and copies ADAT: 0x0022.
        AmigaMachine machine = Create();
        PutWords(machine, SrcA, 0x0011, 0x0022);
        SetPointer(machine, 0x050, SrcA); SetPointer(machine, 0x054, Dst);
        Blit(machine, con0: 0x0900 | 0xF0, con1: 0, size: 0x42);
        Finish(machine);
        SetPointer(machine, 0x054, 0x1400);
        Blit(machine, con0: 0x0100 | 0xF0, con1: 0, size: 0x41);
        Finish(machine);

        Assert.Equal(new ushort[] { 0x0022 }, ReadWords(machine, 0x1400, 1));
    }

    [Fact]
    public void BzeroStaysSetForZeroResultsAndClearsOnANonZeroWord()
    {
        AmigaMachine machine = Create();
        SetPointer(machine, 0x050, SrcA); SetPointer(machine, 0x054, Dst);
        Blit(machine, con0: 0x0900 | 0xF0, con1: 0, size: 0x42);
        Finish(machine);
        Assert.Equal(0x2000, Read(machine, 0x002) & 0x2000);

        PutWords(machine, SrcA, 0, 0x0100);
        SetPointer(machine, 0x050, SrcA); SetPointer(machine, 0x054, Dst);
        Blit(machine, con0: 0x0900 | 0xF0, con1: 0, size: 0x42);
        Finish(machine);
        Assert.Equal(0, Read(machine, 0x002) & 0x2000);
    }

    [Fact]
    public void BzeroIsClearedByANonZeroResultEvenWhenTheDestinationIsOff()
    {
        AmigaMachine machine = Create();
        PutWords(machine, SrcA, 0x0100);
        SetPointer(machine, 0x050, SrcA); SetPointer(machine, 0x054, Dst);
        Blit(machine, con0: 0x0800 | 0xF0, con1: 0, size: 0x41); // USED off
        Finish(machine);

        Assert.Equal(0, Read(machine, 0x002) & 0x2000);
        Assert.Equal(new ushort[] { 0 }, ReadWords(machine, Dst, 1));
    }

    // Literal pixel lists, start (16,8), major length 7 (8 pixels), minor length 3, from the octant's direction bits.
    // Bresenham steps for these numbers: minor offsets per pixel 0,0,1,1,2,2,3,3; the major offset is 0..7.
    public static IEnumerable<object[]> OctantLines()
    {
        yield return new object[] { (ushort)0x18, new[] { 16, 8, 17, 8, 18, 7, 19, 7, 20, 6, 21, 6, 22, 5, 23, 5 } }; // SUD 1 SUL 1 AUL 0: right, up
        yield return new object[] { (ushort)0x04, new[] { 16, 8, 16, 7, 17, 6, 17, 5, 18, 4, 18, 3, 19, 2, 19, 1 } }; // SUD 0 SUL 0 AUL 1: right, up
        yield return new object[] { (ushort)0x0C, new[] { 16, 8, 16, 7, 15, 6, 15, 5, 14, 4, 14, 3, 13, 2, 13, 1 } }; // SUD 0 SUL 1 AUL 1: left, up
        yield return new object[] { (ushort)0x1C, new[] { 16, 8, 15, 8, 14, 7, 13, 7, 12, 6, 11, 6, 10, 5, 9, 5 } }; // SUD 1 SUL 1 AUL 1: left, up
        yield return new object[] { (ushort)0x14, new[] { 16, 8, 15, 8, 14, 9, 13, 9, 12, 10, 11, 10, 10, 11, 9, 11 } }; // SUD 1 SUL 0 AUL 1: left, down
        yield return new object[] { (ushort)0x08, new[] { 16, 8, 16, 9, 15, 10, 15, 11, 14, 12, 14, 13, 13, 14, 13, 15 } }; // SUD 0 SUL 1 AUL 0: left, down
        yield return new object[] { (ushort)0x00, new[] { 16, 8, 16, 9, 17, 10, 17, 11, 18, 12, 18, 13, 19, 14, 19, 15 } }; // SUD 0 SUL 0 AUL 0: right, down
        yield return new object[] { (ushort)0x10, new[] { 16, 8, 17, 8, 18, 9, 19, 9, 20, 10, 21, 10, 22, 11, 23, 11 } }; // SUD 1 SUL 0 AUL 0: right, down
    }

    [Theory]
    [MemberData(nameof(OctantLines))]
    public void LineHitsTheLiteralPixelsInEveryOctant(ushort control, int[] points)
    {
        AmigaMachine machine = Create();
        StartLine(machine, 16, 8, 7, 3, control, sing: false);
        Finish(machine);

        Assert.Equal(Pairs(points), Sorted(DrawnPixels(machine)));
    }

    [Fact]
    public void SingDrawsOnlyTheFirstPixelOfEachRow()
    {
        // Octant 110 from (16,8): pixels 16,8 17,8 18,7 19,7 20,6 21,6 22,5 23,5. Only the first on each row is drawn.
        AmigaMachine machine = Create();
        StartLine(machine, 16, 8, 7, 3, 0x18, sing: true);
        Finish(machine);

        Assert.Equal(Pairs(SingRowPixels), Sorted(DrawnPixels(machine)));
    }

    [Fact]
    public void LinePatternComesFromBdatRotatedByBsh()
    {
        // BDAT 0xAAAA, BSH 0, LF 0xCA draws B. Pixel 0 reads bit 0 (0), pixel 1 bit 15 (1), pixel 2 bit 14 (0) ...
        // Odd pixels are drawn: x = 17, 19, 21 on row 8.
        AmigaMachine machine = Create();
        StartLine(machine, 16, 8, 5, 0, 0x10, sing: false, bdat: 0xAAAA);
        Finish(machine);

        Assert.Equal(Pairs(OddPixelsOnRow8), Sorted(DrawnPixels(machine)));
    }

    [Fact]
    public void LineThatWrapsAshFromFifteenToZeroEndsWithTheFinalRegisters()
    {
        // Start x 12, 9 pixels to x 20 on row 8, BDAT all ones. ASH 12 -> 21 & 15 = 5; the step from 15 to 0 moves CPT by 2.
        // BSH 0 -> (0 - 9) & 15 = 7. APT = 2*0 - 8 = -8 (0xFFF8) and stays (BMOD 0); SIGN stays set.
        // CPT 0x4040 -> 0x4042. DPT ends at CPT.
        AmigaMachine machine = Create();
        StartLine(machine, 12, 8, 8, 0, 0x10, sing: false);
        Finish(machine);

        var expected = new List<(int X, int Y)>();
        for (int x = 12; x <= 20; x++) expected.Add((x, 8));
        Assert.Equal(Sorted(expected), Sorted(DrawnPixels(machine)));

        AmigaBlitterSnapshot state = machine.Bus.Custom.Blitter.Capture();
        Assert.Equal(5, (state.Con0 >> 12) & 15);
        Assert.Equal(7, (state.Con1 >> 12) & 15);
        Assert.Equal(0x40, state.Con1 & 0x40);
        Assert.Equal(0xFFF8u, state.PtA);
        Assert.Equal(0x4042u, state.PtC);
        Assert.Equal(state.PtC, state.PtD);
    }

    [Fact]
    public void LineWithUseCOffDrawsNothing()
    {
        AmigaMachine machine = Create();
        StartLine(machine, 16, 8, 7, 3, 0x18, sing: false, con0: 0x09CA); // USEC off
        Finish(machine);

        Assert.Empty(DrawnPixels(machine));
    }

    [Fact]
    public void LineWithUseAOffKeepsTheAccumulatorSoTheLineStaysOnRow8()
    {
        // APT = 2*3 - 7 = -1 (0xFFFF), SIGN set. With USEA off the accumulator is not changed, so the sign never clears:
        // every step is a major horizontal step and the line runs straight along row 8.
        AmigaMachine machine = Create();
        StartLine(machine, 16, 8, 7, 3, 0x18, sing: false, con0: 0x03CA); // USEA off
        Finish(machine);

        var expected = new List<(int X, int Y)>();
        for (int x = 16; x <= 23; x++) expected.Add((x, 8));
        Assert.Equal(Sorted(expected), Sorted(DrawnPixels(machine)));
        Assert.Equal(0xFFFFu, machine.Bus.Custom.Blitter.Capture().PtA);
    }

    [Fact]
    public void BusyFromTheBltsizeWriteAndCountdownOnlyWhileDmaRuns()
    {
        // 2 words at 4 cycles each (USEA, USED): 8 blitter cycles (4 DMA slots). DMA off: BBUSY is set and nothing counts down.
        AmigaMachine machine = Create(dmacon: 0);
        SetPointer(machine, 0x050, SrcA); SetPointer(machine, 0x054, Dst);
        Blit(machine, con0: 0x0900 | 0xF0, con1: 0, size: 0x42);

        Assert.NotEqual(0, Read(machine, 0x002) & 0x4000);
        machine.Clock.Advance(100);
        Assert.True(machine.Bus.Custom.Blitter.Busy);

        // At clock 50 (cycle 100), BLTPRI=0 yields slot 51 (4th consecutive free slot) to CPU, so 4 blitter slots span 50, 52, 53, 54 = 10 cycles.
        Write(machine, AmigaCustomChips.DmaconOffset, 0x8240); // starts the blit, the countdown runs now
        machine.Clock.Advance(9);
        Assert.True(machine.Bus.Custom.Blitter.Busy);
        machine.Clock.Advance(1);
        Assert.False(machine.Bus.Custom.Blitter.Busy);
        Assert.Equal(0, Read(machine, 0x002) & 0x4000);
        Assert.Equal(0x40, machine.Bus.Custom.Intreq & 0x40);
    }

    [Fact]
    public void SnapshotKeepsTheBusyCountAcrossARoundTrip()
    {
        // 3 words at 4 cycles each = 12 blitter cycles (6 DMA slots). Starting at slot 0 with BLTPRI=0:
        // Refresh reserves 1,3,5,7 and CPU gets slot 6 (4th free slot), so Blitter gets 0,2,4,8,9,10 (22 CPU cycles total).
        AmigaMachine machine = Create();
        SetPointer(machine, 0x050, SrcA); SetPointer(machine, 0x054, Dst);
        Blit(machine, con0: 0x0900 | 0xF0, con1: 0, size: 0x43);
        machine.Clock.Advance(5);
        AmigaMachineSnapshot snapshot = machine.Capture();

        machine.Clock.Advance(20);
        Assert.False(machine.Bus.Custom.Blitter.Busy);

        machine.Restore(snapshot);
        Assert.True(machine.Bus.Custom.Blitter.Busy);
        machine.Clock.Advance(16);
        Assert.True(machine.Bus.Custom.Blitter.Busy);
        machine.Clock.Advance(1);
        Assert.False(machine.Bus.Custom.Blitter.Busy);
        Assert.Equal(0x40, machine.Bus.Custom.Intreq & 0x40);
    }

    [Fact]
    public void DmaconWritesCannotSetBbusyOrBzero()
    {
        // A non-zero result clears BZERO; the machine is then idle, so bits 13 and 14 read 0.
        AmigaMachine machine = Create();
        PutWords(machine, SrcA, 0x0001);
        SetPointer(machine, 0x050, SrcA); SetPointer(machine, 0x054, Dst);
        Blit(machine, con0: 0x0900 | 0xF0, con1: 0, size: 0x41);
        Finish(machine);
        Assert.Equal(0, Read(machine, 0x002) & 0x6000);

        Write(machine, AmigaCustomChips.DmaconOffset, 0xE000);
        Assert.Equal(0, Read(machine, 0x002) & 0x6000);
    }

    [Theory]
    [InlineData((ushort)0x7FFF, false)] // BFD 0: the SKIP needs an idle blitter, so the MOVE runs
    [InlineData((ushort)0xFFFF, true)]  // BFD 1: the blitter is ignored, so the MOVE is skipped
    public void SkipWithBfdZeroHoldsWhileTheBlitterIsBusy(ushort skipSecond, bool skipped)
    {
        AmigaMachine machine = Create(dmacon: 0x82C0); // DMAEN, BLTEN, COPEN
        PutWords(machine, 0x1000, 0x6001, 0xFFFE, 0x6001, skipSecond, 0x0180, 0x0F00, 0xFFFF, 0xFFFE);
        Write(machine, 0x080, 0); Write(machine, 0x082, 0x1000); Write(machine, 0x088, 0);
        Blit(machine, con0: 0, con1: 0, size: 0); // about 262 000 cycles, so busy for the whole frame
        RunFrames(machine, 1);

        Assert.Equal(skipped ? Black : Red, Row(machine, 0x60 - 0x2C));
    }

    [Theory]
    [InlineData((ushort)0x7FFE, false)] // BFD 0: the wait also needs an idle blitter
    [InlineData((ushort)0xFFFE, true)]  // BFD 1: the blitter is ignored
    public void CopperWaitWithBfdZeroHoldsWhileTheBlitterIsBusy(ushort waitSecond, bool passes)
    {
        AmigaMachine machine = Create(dmacon: 0x82C0); // DMAEN, BLTEN, COPEN
        PutWords(machine, 0x1000, 0x6001, waitSecond, 0x0180, 0x0F00, 0xFFFF, 0xFFFE);
        Write(machine, 0x080, 0); Write(machine, 0x082, 0x1000); Write(machine, 0x088, 0);
        Blit(machine, con0: 0, con1: 0, size: 0); // 1024 x 64 words that touch no memory: about 262 000 cycles
        RunFrames(machine, 1);

        Assert.Equal(passes ? Red : Black, Row(machine, 0x60 - 0x2C));
    }

    [Fact]
    public void DmaHeavyFrameArbitratesBlitterSlotsAndStallsCpuWithinCycleBudget()
    {
        // 4-plane HiRes ($3C..$D4 = 40 words -> 160 slots/line) + 8 active sprites (16 slots/line) = 176 slots/line out of 227.
        static AmigaMachine SetupHeavyMachine(ushort dmacon)
        {
            AmigaMachine machine = Create(dmacon: 0);
            Write(machine, 0x100, 0xC000); // BPLCON0: HiRes, 4 planes
            Write(machine, 0x092, 0x3C);   // DDFSTRT
            Write(machine, 0x094, 0xD4);   // DDFSTOP
            for (int sprite = 0; sprite < 8; sprite++)
            {
                uint addr = 0x2000u + (uint)sprite * 0x20;
                PutWords(machine, addr, (ushort)((0x30 << 8) | (0x90 + sprite * 8)), (ushort)((0x20 << 8) | 0x92), 0x8000, 0, 0, 0); // VSTART $30, VSTOP $120
                SetPointer(machine, (ushort)(0x120 + sprite * 4), addr);
            }
            Write(machine, AmigaCustomChips.DmaconOffset, dmacon);
            return machine;
        }

        // 1) Blit during active 4-plane HiRes + 8 sprites completes slower than uncontested blit
        AmigaMachine uncontested = Create(dmacon: 0x8640); // DMAEN | BLTEN | BLTPRI
        Blit(uncontested, con0: 0x0900 | 0xF0, con1: 0, size: 0x840); // 32 rows * 64 words * 4 = 8192 cycles (223 slots/line -> ~19 lines)
        uncontested.Clock.Advance(AmigaProfile.CpuCyclesPerLine * 20);
        Assert.False(uncontested.Bus.Custom.Blitter.Busy);

        AmigaMachine heavy = SetupHeavyMachine(0x8360); // DMAEN | BPLEN | BLTEN | SPREN (BLTPRI=0)
        // Advance into visible picture (line $34) where Refresh (4) + sprites (16) + bitplanes (160) = 180 slots are active
        heavy.Clock.Advance(AmigaProfile.CpuCyclesPerLine * 0x34);
        Assert.Equal(4, heavy.Bus.Custom.LastLineRefreshDmaSlots);
        Assert.Equal(160, heavy.Bus.Custom.LastLineBitplaneDmaSlots);
        Assert.Equal(16, heavy.Bus.Custom.LastLineSpriteDmaSlots);
        Assert.Equal(180, heavy.Bus.Custom.LastLineDmaSlots);

        Blit(heavy, con0: 0x0900 | 0xF0, con1: 0, size: 0x840); // same 8192-cycle blit
        heavy.Clock.Advance(AmigaProfile.CpuCyclesPerLine * 20);
        Assert.True(heavy.Bus.Custom.Blitter.Busy); // still busy: only 47 free slots/line, and BLTPRI=0 caps Blitter at 36 slots/line
        Assert.Equal(36, heavy.Bus.Custom.LastLineBlitterDmaSlots);
        Assert.Equal(216, heavy.Bus.Custom.LastLineDmaSlots);

        // 2) Full frame budget: DMA-heavy frame runs fewer 68k instructions within FrameCycles due to DMA stall accounting
        AmigaMachine lightCpu = Create(dmacon: 0);
        lightCpu.Machine.Run(AmigaProfile.FrameCycles, CancellationToken.None);
        long lightExecuted = lightCpu.Machine.TotalCpuCycles;

        AmigaMachine heavyCpu = SetupHeavyMachine(0x8320); // DMAEN | BPLEN | SPREN
        heavyCpu.Machine.Run(AmigaProfile.FrameCycles, CancellationToken.None);
        long heavyExecuted = heavyCpu.Machine.TotalCpuCycles;

        Assert.Equal(1, heavyCpu.Clock.TotalFrames);
        Assert.True(heavyCpu.Bus.Custom.LastFrameCpuStallCycles > 0);
        Assert.True(heavyCpu.Bus.Custom.LastFrameDmaSlots > 0);
        Assert.InRange(heavyExecuted, AmigaProfile.FrameCycles, AmigaProfile.FrameCycles + 256);
        Assert.InRange(lightExecuted, AmigaProfile.FrameCycles, AmigaProfile.FrameCycles + 64);
    }

    [Fact]
    public void SteppedBlitWritesIncrementallyAndRaisesIrqOnlyOnFinalCycle()
    {
        // 16 words with BLTPRI=1 starting at slot 8 (past Refresh 1,3,5,7): 16 * 4 = 64 cycles (32 slots).
        AmigaMachine machine = Create(dmacon: 0x8640); // DMAEN | BLTEN | BLTPRI
        for (int i = 0; i < 16; i++) PutWords(machine, SrcA + (uint)(i * 2), (ushort)(0xA100 + i));
        SetPointer(machine, 0x050, SrcA);
        SetPointer(machine, 0x054, Dst);
        machine.Clock.Advance(16); // move past Refresh slots 1,3,5,7

        Blit(machine, con0: 0x0900 | 0xF0, con1: 0, size: 0x40 | 16);

        // Immediately after BLTSIZE: nothing is written yet, BBUSY=1, BLIT IRQ=0.
        Assert.True(machine.Bus.Custom.Blitter.Busy);
        Assert.Equal((ushort)0, ReadWord(machine, Dst));
        Assert.Equal(0, machine.Bus.Custom.Intreq & 0x40);

        // Halfway through (32 of 64 cycles): first words written, trailing words still untouched, BBUSY=1, BLIT IRQ=0.
        machine.Clock.Advance(32);
        Assert.True(machine.Bus.Custom.Blitter.Busy);
        Assert.Equal((ushort)0xA100, ReadWord(machine, Dst));
        Assert.Equal((ushort)0, ReadWord(machine, Dst + 30));
        Assert.Equal(0, machine.Bus.Custom.Intreq & 0x40);

        // 63 cycles: last word not yet finalized, BBUSY still 1, BLIT IRQ still 0.
        machine.Clock.Advance(31);
        Assert.True(machine.Bus.Custom.Blitter.Busy);
        Assert.Equal(0, machine.Bus.Custom.Intreq & 0x40);

        // Final 64th cycle: all 16 words written, BBUSY=0, BLIT IRQ bit 6 raised.
        machine.Clock.Advance(1);
        Assert.False(machine.Bus.Custom.Blitter.Busy);
        Assert.Equal(0x40, machine.Bus.Custom.Intreq & 0x40);
        for (int i = 0; i < 16; i++) Assert.Equal((ushort)(0xA100 + i), ReadWord(machine, Dst + (uint)(i * 2)));
    }

    [Fact]
    public void SteppedBlitCanPauseAndResumeWhenBltenTogglesMidBlit()
    {
        AmigaMachine machine = Create(dmacon: 0x8640); // DMAEN | BLTEN | BLTPRI
        for (int i = 0; i < 16; i++) PutWords(machine, SrcA + (uint)(i * 2), (ushort)(0x5000 + i));
        SetPointer(machine, 0x050, SrcA);
        SetPointer(machine, 0x054, Dst);
        machine.Clock.Advance(16);

        Blit(machine, con0: 0x0900 | 0xF0, con1: 0, size: 0x40 | 16);
        machine.Clock.Advance(24); // 6 words stepped
        Assert.True(machine.Bus.Custom.Blitter.Busy);
        ushort wordAtPause = ReadWord(machine, Dst + 20);
        Assert.Equal((ushort)0, wordAtPause);

        // Disable BLTEN mid-blit and advance many cycles: BBUSY stays 1 and no more words are written.
        Write(machine, AmigaCustomChips.DmaconOffset, 0x0040);
        ushort snapshotWord4 = ReadWord(machine, Dst + 8);
        machine.Clock.Advance(500);
        Assert.True(machine.Bus.Custom.Blitter.Busy);
        Assert.Equal(snapshotWord4, ReadWord(machine, Dst + 8));
        Assert.Equal((ushort)0, ReadWord(machine, Dst + 30));
        Assert.Equal(0, machine.Bus.Custom.Intreq & 0x40);

        // Re-enable BLTEN and finish the remaining words.
        Write(machine, AmigaCustomChips.DmaconOffset, 0x8040);
        Finish(machine);
        Assert.Equal(0x40, machine.Bus.Custom.Intreq & 0x40);
        for (int i = 0; i < 16; i++) Assert.Equal((ushort)(0x5000 + i), ReadWord(machine, Dst + (uint)(i * 2)));
    }

    [Fact]
    public void SteppedBlitSaveStateMidBlitCompletesIdenticallyToUninterruptedBlit()
    {
        // Complex blit: 4 rows * 8 words with shift, AFWM/ALWM, inclusive fill, and modulo.
        static void SetupComplexBlit(AmigaMachine m)
        {
            for (int r = 0; r < 4; r++)
                for (int c = 0; c < 8; c++)
                    PutWords(m, SrcA + (uint)((r * 10 + c) * 2), (ushort)(0x0081 + r * 17 + c * 3));
            Write(m, 0x044, 0x7FFF); Write(m, 0x046, 0xFFFE); // AFWM, ALWM
            Write(m, 0x064, 4); Write(m, 0x066, 4);           // AMOD, DMOD
            SetPointer(m, 0x050, SrcA);
            SetPointer(m, 0x054, Dst);
            Blit(m, con0: 0x3000 | 0x0900 | 0xF0, con1: 0x0008, size: (4 << 6) | 8); // ASH=3, inclusive fill
        }

        AmigaMachine reference = Create(dmacon: 0x8240);
        SetupComplexBlit(reference);
        Finish(reference);

        AmigaMachine resumed = Create(dmacon: 0x8240);
        SetupComplexBlit(resumed);
        resumed.Clock.Advance(60); // partway through the 32-word blit
        Assert.True(resumed.Bus.Custom.Blitter.Busy);
        Assert.Equal((ushort)0, ReadWord(resumed, Dst + 3 * 20)); // last row not yet written

        AmigaMachineSnapshot snap = resumed.Capture();
        Finish(resumed);
        resumed.Restore(snap);
        Assert.True(resumed.Bus.Custom.Blitter.Busy);
        Finish(resumed);

        Assert.Equal(reference.Bus.Custom.Blitter.Zero, resumed.Bus.Custom.Blitter.Zero);
        Assert.Equal(reference.Bus.Custom.Blitter.Capture().PtA, resumed.Bus.Custom.Blitter.Capture().PtA);
        Assert.Equal(reference.Bus.Custom.Blitter.Capture().PtD, resumed.Bus.Custom.Blitter.Capture().PtD);
        for (uint off = 0; off < 4 * 20; off += 2)
            Assert.Equal(ReadWord(reference, Dst + off), ReadWord(resumed, Dst + off));
    }

    [Fact]
    public void Agnus227SlotSchedulerAccountsAllChannelsAndBltpriContention()
    {
        // Configure Refresh(4) + Disk(3) + Audio(4) + Sprites(16) + Bitplanes(80, 4 planes LoRes) + Copper(6) = 113 non-blitter slots.
        AmigaMachine machine = Create(dmacon: 0);
        Write(machine, 0x100, 0x4000); // BPLCON0: LoRes, 4 planes
        Write(machine, 0x092, 0x38);   // DDFSTRT
        Write(machine, 0x094, 0xD0);   // DDFSTOP (20 words -> 80 bitplane slots)
        for (int sprite = 0; sprite < 8; sprite++)
        {
            uint addr = 0x2000u + (uint)sprite * 0x20;
            PutWords(machine, addr, (ushort)((0x30 << 8) | (0x90 + sprite * 8)), (ushort)((0x20 << 8) | 0x92), 0x8000, 0, 0, 0);
            SetPointer(machine, (ushort)(0x120 + sprite * 4), addr);
        }
        // Copper list: 2 MOVEs + 1 WAIT ($6001 $FFFE) on line $30 = 6 Copper slots on line $30.
        PutWords(machine, 0x3000, 0x3001, 0xFFFE, 0x0180, 0x0F00, 0x0180, 0x00F0, 0xFFFF, 0xFFFE);
        Write(machine, 0x080, 0); Write(machine, 0x082, 0x3000); Write(machine, 0x088, 0);

        // Arm Floppy DMA (DSKPTH + DSKLEN twice).
        SetPointer(machine, 0x020, 0x4000);
        Write(machine, 0x024, 0x8100); Write(machine, 0x024, 0x8100);

        // Enable DMAEN + BPLEN + AUD0..AUD3 + DSK + SPR + COP (0x83BF).
        Write(machine, AmigaCustomChips.DmaconOffset, 0x83BF);
        machine.Clock.Advance(AmigaProfile.CpuCyclesPerLine * 0x31); // run through line $30

        Assert.Equal(4, machine.Bus.Custom.LastLineRefreshDmaSlots);
        Assert.Equal(3, machine.Bus.Custom.LastLineDiskDmaSlots);
        Assert.Equal(4, machine.Bus.Custom.LastLineAudioDmaSlots);
        Assert.Equal(16, machine.Bus.Custom.LastLineSpriteDmaSlots);
        Assert.Equal(80, machine.Bus.Custom.LastLineBitplaneDmaSlots);
        Assert.Equal(6, machine.Bus.Custom.LastLineCopperDmaSlots);
        Assert.Equal(113, machine.Bus.Custom.LastLineDmaSlots);
        Assert.Equal(227 - 113, machine.Bus.Custom.CurrentLineFreeBlitterSlots);

        // Verify fixed priority slot positions in the scheduler.
        Assert.Equal(AmigaDmaSlotOwner.Refresh, machine.Bus.Custom.GetDmaSlotOwner(0x01));
        Assert.Equal(AmigaDmaSlotOwner.Refresh, machine.Bus.Custom.GetDmaSlotOwner(0x07));
        Assert.Equal(AmigaDmaSlotOwner.Disk, machine.Bus.Custom.GetDmaSlotOwner(0x09));
        Assert.Equal(AmigaDmaSlotOwner.Disk, machine.Bus.Custom.GetDmaSlotOwner(0x0D));
        Assert.Equal(AmigaDmaSlotOwner.Audio, machine.Bus.Custom.GetDmaSlotOwner(0x0F));
        Assert.Equal(AmigaDmaSlotOwner.Audio, machine.Bus.Custom.GetDmaSlotOwner(0x15));
        Assert.Equal(AmigaDmaSlotOwner.Sprite, machine.Bus.Custom.GetDmaSlotOwner(0x17));
        Assert.Equal(AmigaDmaSlotOwner.Sprite, machine.Bus.Custom.GetDmaSlotOwner(0x35));

        // BLTPRI=0 vs BLTPRI=1 contention on identical blit during an idle line (223 free slots):
        // BLTPRI=0 yields 1 in 4 free slots -> Blitter gets 168 slots/line; BLTPRI=1 takes all 223 slots/line and stalls CPU more.
        AmigaMachine pri0 = Create(dmacon: 0x8240);
        Blit(pri0, con0: 0x0900 | 0xF0, con1: 0, size: 0x840); // 8192 cycles
        pri0.Clock.Advance(AmigaProfile.CpuCyclesPerLine * 10);
        int blitterSlotsPri0 = pri0.Bus.Custom.LastLineBlitterDmaSlots;
        long stallsPri0 = pri0.Bus.Custom.PendingCpuStallCycles;

        AmigaMachine pri1 = Create(dmacon: 0x8640);
        Blit(pri1, con0: 0x0900 | 0xF0, con1: 0, size: 0x840); // 8192 cycles
        pri1.Clock.Advance(AmigaProfile.CpuCyclesPerLine * 10);
        int blitterSlotsPri1 = pri1.Bus.Custom.LastLineBlitterDmaSlots;
        long stallsPri1 = pri1.Bus.Custom.PendingCpuStallCycles;

        Assert.Equal(168, blitterSlotsPri0);
        Assert.Equal(223, blitterSlotsPri1);
        Assert.True(stallsPri1 > stallsPri0, $"Expected BLTPRI=1 stalls ({stallsPri1}) > BLTPRI=0 stalls ({stallsPri0}).");
    }

    [Fact]
    public void BltsizeWriteUnderBltpriDoesNotSelfStallTheWritingInstruction()
    {
        AmigaMachine machine = Create(dmacon: 0x8640); // DMAEN | BLTEN | BLTPRI
        machine.Bus.WriteByte(0xBFE201, 1, M68kFunctionCode.SupervisorData);
        machine.Bus.WriteByte(0xBFE001, 0, M68kFunctionCode.SupervisorData); // clear OVL so SrcA is Chip RAM
        machine.Clock.Advance(16); // move past Refresh slots 1,3,5,7
        Write(machine, 0x040, 0x0900 | 0xF0);
        SetPointer(machine, 0x050, SrcA);
        SetPointer(machine, 0x054, Dst);
        machine.Bus.TakeStallCycles(0);

        // Writing BLTSIZE starts a long blit; the instruction writing BLTSIZE must not stall itself.
        Write(machine, 0x058, 0x8040); // 512 * 64 words
        Assert.True(machine.Bus.Custom.Blitter.Busy);
        Assert.Equal(0, machine.Bus.TakeStallCycles(12));

        // A subsequent Chip-bus access while the blit is active under BLTPRI=1 does incur wait-states.
        _ = machine.Bus.ReadWordBigEndian(SrcA, M68kFunctionCode.SupervisorData);
        Assert.True(machine.Bus.TakeStallCycles(8) > 0);
    }

    [Fact]
    public void BlitterStallCalculationConsumesOddAndEvenSlots()
    {
        // Starting at cycle 16 (slot 8, past Refresh 1,3,5,7), a 16-cycle blit (4 words * 4 cycles = 8 DMA slots)
        // consumes slots 8,9,10,11,12,13,14,15 (4 even slots = 16 CPU cycles of stall), not 8 even slots.
        AmigaMachine machine = Create(dmacon: 0x8640); // DMAEN | BLTEN | BLTPRI
        machine.Bus.WriteByte(0xBFE201, 1, M68kFunctionCode.SupervisorData);
        machine.Bus.WriteByte(0xBFE001, 0, M68kFunctionCode.SupervisorData); // clear OVL so SrcA is Chip RAM
        machine.Clock.Advance(16);
        Write(machine, 0x040, 0x0900 | 0xF0);
        SetPointer(machine, 0x050, SrcA);
        SetPointer(machine, 0x054, Dst);
        Write(machine, 0x058, 0x0044); // 1 * 4 words = 16 cycles
        machine.Bus.TakeStallCycles(0);

        _ = machine.Bus.ReadWordBigEndian(SrcA, M68kFunctionCode.SupervisorData);
        Assert.Equal(16, machine.Bus.TakeStallCycles(4));
    }

    [Fact]
    public void HalfBandwidthBlitUnderBltPri0RunsAtFullSpeed()
    {
        // D-only clear (CON0=0x01F0) uses only every second DMA slot (- D), so under BLTPRI=0
        // Agnus never hits 3 consecutive Blitter bus cycles and does not throttle it to 3/4 speed.
        AmigaMachine pri0 = Create(dmacon: 0x8240); // BLTPRI=0
        AmigaMachine pri1 = Create(dmacon: 0x8640); // BLTPRI=1
        Blit(pri0, con0: 0x01F0, con1: 0, size: (16 << 6) | 32); // 16 * 32 * 4 = 2048 cycles
        Blit(pri1, con0: 0x01F0, con1: 0, size: (16 << 6) | 32);

        pri0.Clock.Advance(AmigaProfile.CpuCyclesPerLine * 2);
        pri1.Clock.Advance(AmigaProfile.CpuCyclesPerLine * 2);
        Assert.Equal(pri1.Bus.Custom.Blitter.Capture().Remaining, pri0.Bus.Custom.Blitter.Capture().Remaining);
        Assert.Equal(pri1.Bus.Custom.LastLineBlitterDmaSlots, pri0.Bus.Custom.LastLineBlitterDmaSlots);
    }

    [Fact]
    public void AudioDmaSlotsOnlyCountLinesWithActualPaulaFetches()
    {
        // With AUD0..AUD3 enabled at period=1000 (one word fetch every ~4.4 scanlines),
        // scanlines without a Paula DMA fetch should reserve 0 audio DMA slots instead of 4.
        AmigaMachine machine = Create(dmacon: 0x820F); // DMAEN | AUD0..AUD3
        for (int ch = 0; ch < 4; ch++)
        {
            ushort baseReg = (ushort)(0x0A0 + ch * 0x10);
            SetPointer(machine, baseReg, 0x1000);
            Write(machine, (ushort)(baseReg + 4), 100);  // AUDxLEN
            Write(machine, (ushort)(baseReg + 6), 1000); // AUDxPER (~2000 CPU cycles/word = ~4.4 lines)
            Write(machine, (ushort)(baseReg + 8), 64);   // AUDxVOL
        }

        int linesWithZeroAudio = 0;
        int linesWithNonZeroAudio = 0;
        for (int line = 0; line < 20; line++)
        {
            machine.Machine.Run(AmigaProfile.CpuCyclesPerLine, CancellationToken.None);
            int slots = machine.Bus.Custom.LastLineAudioDmaSlots;
            if (slots == 0) linesWithZeroAudio++;
            else linesWithNonZeroAudio++;
        }

        Assert.True(linesWithZeroAudio > 0, "Expected scanlines without Paula fetches to report 0 audio DMA slots.");
        Assert.True(linesWithNonZeroAudio > 0, "Expected scanlines with Paula fetches to report non-zero audio DMA slots.");
    }

    [Fact]
    public void EcsBltcon0lUpdatesOnlyLowByteMinterms()
    {
        byte[] rom = new byte[512 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1;
        rom[0x100] = 0x60; rom[0x101] = 0xFE;

        AmigaMachine ecs = AmigaMachine.Create(AmigaProfile.All.First(p => p.Id == "a600-pal-2m"), rom);
        ecs.Bus.WriteWordBigEndian(AmigaBus.CustomStart + 0x040, 0x070A, M68kFunctionCode.SupervisorData);
        ecs.Bus.WriteByte(AmigaBus.CustomStart + 0x05B, 0xCA, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x07CA, ecs.Bus.Custom.Blitter.Capture().Con0);

        AmigaMachine ocs = AmigaMachine.Create(AmigaProfile.All[0], rom);
        ocs.Bus.WriteWordBigEndian(AmigaBus.CustomStart + 0x040, 0x070A, M68kFunctionCode.SupervisorData);
        ocs.Bus.WriteByte(AmigaBus.CustomStart + 0x05B, 0xCA, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x070A, ocs.Bus.Custom.Blitter.Capture().Con0);
    }

    [Theory]
    [InlineData((ushort)0x0100, true)]  // D
    [InlineData((ushort)0x0200, true)]  // C
    [InlineData((ushort)0x0300, true)]  // C+D
    [InlineData((ushort)0x0400, true)]  // B
    [InlineData((ushort)0x0500, true)]  // B+D
    [InlineData((ushort)0x0600, true)]  // B+C
    [InlineData((ushort)0x0700, true)]  // B+C+D
    [InlineData((ushort)0x0800, true)]  // A
    [InlineData((ushort)0x0C00, true)]  // A+B
    [InlineData((ushort)0x0900, false)] // A+D
    [InlineData((ushort)0x0A00, false)] // A+C
    [InlineData((ushort)0x0B00, false)] // A+C+D
    [InlineData((ushort)0x0D00, false)] // A+B+D
    [InlineData((ushort)0x0E00, false)] // A+B+C
    [InlineData((ushort)0x0F00, false)] // A+B+C+D
    public void UsesHalfBusBandwidthCoversTwoAndThreeChannelIdleSlotModes(ushort useMask, bool expected)
    {
        AmigaMachine machine = Create(dmacon: 0x8240); // BLTPRI=0
        machine.Bus.WriteByte(0xBFE201, 1, M68kFunctionCode.SupervisorData);
        machine.Bus.WriteByte(0xBFE001, 0, M68kFunctionCode.SupervisorData); // clear OVL so SrcA is Chip RAM
        Blit(machine, con0: (ushort)(useMask | 0xF0), con1: 0, size: 0x840); // 32 * 64 words = 8192 cycles
        _ = machine.Bus.TakeStallCycles(0);

        // Request Chip bus so BLTPRI=0 yields on full-bandwidth modes (168 slots/line) while
        // single/2/3-channel modes with idle bus slots keep full rate (223 slots/line).
        _ = machine.Bus.ReadWordBigEndian(SrcA, M68kFunctionCode.SupervisorData);
        _ = machine.Bus.TakeStallCycles(4);
        machine.Clock.Advance(AmigaProfile.CpuCyclesPerLine);

        Assert.Equal(expected ? 223 : 168, machine.Bus.Custom.LastLineBlitterDmaSlots);
    }

    [Fact]
    public void BltPri0RunsAtFullRateWithoutCpuChipBusRequestsAndYieldsWithContention()
    {
        // When the CPU is active (TakeStallCycles called with 0 Chip-bus accesses, e.g. I-cache/Fast RAM/ROM),
        // BLTPRI=0 does not yield 25% of free DMA slots and runs at full 223 slots/line.
        AmigaMachine uncontended = Create(dmacon: 0x8240); // BLTPRI=0
        Blit(uncontended, con0: 0x0900 | 0xF0, con1: 0, size: 0x840); // 8192 cycles
        _ = uncontended.Bus.TakeStallCycles(4);
        uncontended.Clock.Advance(AmigaProfile.CpuCyclesPerLine * 2);
        Assert.Equal(223, uncontended.Bus.Custom.LastLineBlitterDmaSlots);

        // Once the CPU requests the Chip bus on a scanline, BLTPRI=0 yields 1 of every 4 free slots (168 slots/line).
        AmigaMachine contended = Create(dmacon: 0x8240); // BLTPRI=0
        contended.Bus.WriteByte(0xBFE201, 1, M68kFunctionCode.SupervisorData);
        contended.Bus.WriteByte(0xBFE001, 0, M68kFunctionCode.SupervisorData);
        Blit(contended, con0: 0x0900 | 0xF0, con1: 0, size: 0x840); // 8192 cycles
        _ = contended.Bus.TakeStallCycles(0);
        _ = contended.Bus.ReadWordBigEndian(SrcA, M68kFunctionCode.SupervisorData);
        _ = contended.Bus.TakeStallCycles(4);
        contended.Clock.Advance(AmigaProfile.CpuCyclesPerLine);
        Assert.Equal(168, contended.Bus.Custom.LastLineBlitterDmaSlots);
    }

    private static AmigaMachine Create(ushort dmacon = 0x8240)
    {
        byte[] rom = new byte[256 * 1024];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1;
        rom[0x100] = 0x60; rom[0x101] = 0xFE; // BRA self
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], rom);
        machine.Reset();
        if (dmacon != 0) Write(machine, AmigaCustomChips.DmaconOffset, dmacon);
        return machine;
    }

    // Sets the registers and writes BLTSIZE last, which starts the blit when DMA allows.
    private static void Blit(AmigaMachine machine, ushort con0, ushort con1, ushort size)
    {
        Write(machine, 0x040, con0); Write(machine, 0x042, con1); Write(machine, 0x058, size);
    }

    // Line mode: the accumulator is APTL (the A pointer's low word), the first pixel goes to DPT, CMOD is one row,
    // BDAT is all ones by default (LF 0xCA then draws B).
    private static void StartLine(AmigaMachine machine, int x0, int y0, int dmaj, int dmin, ushort control, bool sing,
        ushort con0 = 0x0BCA, ushort bdat = 0xFFFF)
    {
        int apt = 2 * dmin - dmaj;
        ushort con1 = (ushort)(control | 1 | (sing ? 2 : 0) | (apt < 0 ? 0x40 : 0));
        uint start = LineBase + (uint)(y0 * 8 + (x0 >> 4) * 2);
        SetPointer(machine, 0x048, start);
        SetPointer(machine, 0x054, start);
        SetPointer(machine, 0x050, (uint)(ushort)apt);
        Write(machine, 0x060, 8);                                  // CMOD
        Write(machine, 0x062, (ushort)(2 * dmin));                 // BMOD
        Write(machine, 0x064, (ushort)(2 * (dmin - dmaj)));        // AMOD
        Write(machine, 0x072, bdat);                               // BDAT
        Write(machine, 0x074, 0x8000);                             // ADAT: one pixel at ASH
        Blit(machine, con0: (ushort)(((x0 & 15) << 12) | con0), con1: con1, size: (ushort)(((dmaj + 1) << 6) | 2));
    }

    private static List<(int X, int Y)> Pairs(int[] flat)
    {
        List<(int X, int Y)> pixels = [];
        for (int i = 0; i < flat.Length; i += 2) pixels.Add((flat[i], flat[i + 1]));
        return Sorted(pixels);
    }

    private static List<(int X, int Y)> DrawnPixels(AmigaMachine machine)
    {
        List<(int X, int Y)> pixels = [];
        byte[] ram = machine.Bus.ChipRam;
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 64; x++)
            {
                int at = (int)LineBase + y * 8 + (x >> 4) * 2;
                int word = (ram[at] << 8) | ram[at + 1];
                if (((word >> (15 - (x & 15))) & 1) != 0) pixels.Add((x, y));
            }
        return pixels;
    }

    private static List<(int X, int Y)> Sorted(List<(int X, int Y)> pixels) => pixels.OrderBy(p => p.Y).ThenBy(p => p.X).ToList();

    // Bounded: a blit that never ends fails here instead of hanging the run.
    private static void Finish(AmigaMachine machine)
    {
        for (int i = 0; i < 100_000 && machine.Bus.Custom.Blitter.Busy; i++) machine.Clock.Advance(64);
        Assert.False(machine.Bus.Custom.Blitter.Busy, "The blit did not finish.");
    }

    private static void SetPointer(AmigaMachine machine, ushort register, uint address)
    {
        Write(machine, register, (ushort)(address >> 16));
        Write(machine, (ushort)(register + 2), (ushort)address);
    }

    private static void PutWords(AmigaMachine machine, uint address, params ushort[] words)
    {
        for (int i = 0; i < words.Length; i++)
        {
            machine.Bus.ChipRam[address + i * 2] = (byte)(words[i] >> 8);
            machine.Bus.ChipRam[address + i * 2 + 1] = (byte)words[i];
        }
    }

    private static ushort[] ReadWords(AmigaMachine machine, uint address, int count)
    {
        ushort[] words = new ushort[count];
        for (int i = 0; i < count; i++) words[i] = ReadWord(machine, address + (uint)(i * 2));
        return words;
    }

    private static ushort ReadWord(AmigaMachine machine, uint address) =>
        (ushort)((machine.Bus.ChipRam[address] << 8) | machine.Bus.ChipRam[address + 1]);

    private static void Write(AmigaMachine machine, ushort register, ushort value) =>
        machine.Bus.WriteWordBigEndian(AmigaBus.CustomStart + register, value, M68kFunctionCode.SupervisorData);

    private static ushort Read(AmigaMachine machine, ushort register) =>
        machine.Bus.ReadWordBigEndian(AmigaBus.CustomStart + register, M68kFunctionCode.SupervisorData);

    private static void RunFrames(AmigaMachine machine, int frames) =>
        machine.Machine.Run((long)AmigaProfile.FrameCycles * frames, CancellationToken.None);

    // Picture row N is frame rows 2N and 2N+1 (the same colours without interlace); the first one is read here.
    private static uint Row(AmigaMachine machine, int row) => machine.Bus.Custom.Denise.Frame[2 * row * AmigaProfile.Width];
}
