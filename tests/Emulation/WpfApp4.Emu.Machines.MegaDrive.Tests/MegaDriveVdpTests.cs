using Xunit;

namespace WpfApp4.Emu.Machines.MegaDrive.Tests;

public sealed class MegaDriveVdpTests
{
    [Fact]
    public void ControlPortCombinesTwoCommandWordsAndFifoDrainsOnVdpSlots()
    {
        var vdp = new MegaDriveVdp();
        WriteRegister(vdp, 15, 2);
        WriteCommand(vdp, 0x0000, code: 1);

        vdp.WriteWord(0, 0x1234);
        Assert.Equal(1, vdp.FifoCount);
        vdp.Advance(112, MegaDriveProfile.All[0]);

        MegaDriveVdpSnapshot state = vdp.Capture();
        Assert.Equal(0, vdp.FifoCount);
        Assert.Equal((byte)0x12, state.Vram[0]);
        Assert.Equal((byte)0x34, state.Vram[1]);
    }

    [Fact]
    public void FillDmaIsSeededByDataPortAndTransfersSubsequentBytes()
    {
        var vdp = new MegaDriveVdp();
        WriteRegister(vdp, 1, 0x50); // display on, DMA enabled
        WriteRegister(vdp, 15, 1);
        WriteRegister(vdp, 19, 3);
        WriteRegister(vdp, 20, 0);
        WriteRegister(vdp, 23, 0x80); // fill mode
        WriteCommand(vdp, 0x0100, code: 1);

        vdp.WriteWord(0, 0x00AB);
        Assert.True(vdp.DmaActive);
        vdp.Advance(112 * 3, MegaDriveProfile.All[0]);

        MegaDriveVdpSnapshot state = vdp.Capture();
        Assert.False(vdp.DmaActive);
        Assert.Equal((byte)0xAB, state.Vram[0x0100]);
        Assert.Equal((byte)0xAB, state.Vram[0x0101]);
        Assert.Equal((byte)0xAB, state.Vram[0x0102]);
    }

    [Fact]
    public void VramCopyDmaCopiesBytesFromItsIndependentSourceCounter()
    {
        var vdp = new MegaDriveVdp();
        WriteRegister(vdp, 1, 0x50); WriteRegister(vdp, 15, 1);
        WriteCommand(vdp, 0x0100, code: 1); vdp.WriteWord(0, 0xABCD);
        vdp.Advance(112, MegaDriveProfile.All[0]);
        Assert.Equal((byte)0xAB, vdp.Capture().Vram[0x0100]);
        WriteRegister(vdp, 19, 2); WriteRegister(vdp, 20, 0);
        WriteRegister(vdp, 21, 0); WriteRegister(vdp, 22, 1); WriteRegister(vdp, 23, 0xC0);
        WriteCommand(vdp, 0x0200, code: 0x21);
        vdp.Advance(224, MegaDriveProfile.All[0]);

        MegaDriveVdpSnapshot state = vdp.Capture();
        Assert.True(state.Vram[0x0200] == 0xAB, $"dst={state.Vram[0x0200]:X2}, src={state.Vram[0x0100]:X2}, address={state.Address:X}, code={state.Code:X2}, mode={state.DmaMode}, words={state.DmaWordsProcessed}, active={state.DmaActive}, len={state.DmaLength}");
        Assert.Equal((byte)0xCD, state.Vram[0x0201]);
    }

    [Theory]
    [InlineData(true, false, 0xFFFF0000u)]
    [InlineData(false, true, 0xFF00FF00u)]
    public void WindowAndPlaneRespectPriority(bool planeIsHigh, bool windowIsHigh, uint expectedPixel)
    {
        var vdp = new MegaDriveVdp();
        MegaDriveVdpSnapshot state = vdp.Capture();
        state.Registers[1] = 0x50; // display on and window enable
        state.Registers[2] = 8;    // plane A at $2000
        state.Registers[3] = 0x10; // window at $4000
        state.Registers[4] = 0x20; // plane B wraps to empty map at $0000
        state.Registers[12] = 0;   // H32
        state.Registers[17] = 0x80; state.Registers[18] = 0x80; // window covers top-left
        state.Vram[0x2000] = (byte)((planeIsHigh ? 0x80 : 0) | 0x00);
        state.Vram[0x2001] = 0x01; // plane A tile 1
        state.Vram[0x4000] = (byte)(windowIsHigh ? 0x80 : 0); state.Vram[0x4001] = 0x02; // window tile 2
        Array.Fill(state.Vram, (byte)0x11, 32, 32);
        Array.Fill(state.Vram, (byte)0x22, 64, 32);
        state.Cram[1] = 0x000E; // red
        state.Cram[2] = 0x00E0; // green
        vdp.Restore(state);
        vdp.Advance(MegaDriveVdp.MasterCyclesPerLine, MegaDriveProfile.All[0]);

        Assert.Equal(expectedPixel, vdp.Frame.Span[8 * MegaDriveVdp.Width + 32]);
    }

    [Fact]
    public void VerticalAndHorizontalInterruptsSetStatusAndAcknowledge()
    {
        var vdp = new MegaDriveVdp();
        WriteRegister(vdp, 1, 0x20);
        vdp.Advance((long)(MegaDriveProfile.All[0].VisibleLines + 1) * MegaDriveVdp.MasterCyclesPerLine, MegaDriveProfile.All[0]);
        Assert.Equal(6, vdp.InterruptLevel);
        Assert.NotEqual(0, vdp.ReadWord(4) & 0x80);
        Assert.Equal(0, vdp.InterruptLevel);

        WriteRegister(vdp, 0, 0x10);
        vdp.Advance(MegaDriveVdp.MasterCyclesPerLine, MegaDriveProfile.All[0]);
        Assert.Equal(4, vdp.InterruptLevel);
        Assert.Equal((ushort)28, vdp.AcknowledgeInterrupt(4));
        Assert.Equal(0, vdp.InterruptLevel);
    }

    [Theory]
    [InlineData(0, 8)]
    [InlineData(1, 0)]
    public void NtscAndPalVisibleLinesMapIntoThe240PixelOutput(int profileIndex, int expectedFirstRow)
    {
        var vdp = new MegaDriveVdp();
        MegaDriveVdpSnapshot state = vdp.Capture();
        state.Cram[0] = 0x000E;
        vdp.Restore(state);
        vdp.Advance(MegaDriveVdp.MasterCyclesPerLine, MegaDriveProfile.All[profileIndex]);

        Assert.Equal(0xFFFF0000u, vdp.Frame.Span[expectedFirstRow * MegaDriveVdp.Width + MegaDriveVdp.Width / 2]);
        if (profileIndex == 0) Assert.Equal(0u, vdp.Frame.Span[MegaDriveVdp.Width / 2]);
    }

    [Fact]
    public void SpriteListStopsWhenLinkIsZeroAfterSpriteZero()
    {
        var vdp = new MegaDriveVdp();
        MegaDriveVdpSnapshot state = vdp.Capture();
        state.Registers[1] = 0x40;  // display on
        state.Registers[2] = 0x10;  // plane A at $4000 (empty)
        state.Registers[4] = 0x02;  // plane B at $4000 (empty)
        state.Registers[5] = 0x00;  // sprite attribute table at $0000
        state.Registers[12] = 0x00; // H32

        // Sprite 0 at (0, 0), 1x1, link = 0, tile 1 (color 1 = red)
        state.Vram[0] = 0x00; state.Vram[1] = 128; // Y = 0
        state.Vram[2] = 0x00; state.Vram[3] = 0;   // size 1x1, link = 0
        state.Vram[4] = 0x00; state.Vram[5] = 1;   // tile 1
        state.Vram[6] = 0x00; state.Vram[7] = 128; // X = 0

        // Sprite 1 at (16, 0), 1x1, link = 0, tile 2 (color 2 = green) — must not be visited
        state.Vram[8] = 0x00; state.Vram[9] = 128;
        state.Vram[10] = 0x00; state.Vram[11] = 0;
        state.Vram[12] = 0x00; state.Vram[13] = 2;
        state.Vram[14] = 0x00; state.Vram[15] = 128 + 16;

        Array.Fill(state.Vram, (byte)0x11, 32, 32);
        Array.Fill(state.Vram, (byte)0x22, 64, 32);
        state.Cram[1] = 0x000E; // red
        state.Cram[2] = 0x00E0; // green
        vdp.Restore(state);

        vdp.Advance(MegaDriveVdp.MasterCyclesPerLine, MegaDriveProfile.All[0]);

        int xOffset = (MegaDriveVdp.Width - 256) / 2;
        int row = 8 * MegaDriveVdp.Width;
        Assert.Equal(0xFFFF0000u, vdp.Frame.Span[row + xOffset]);
        Assert.Equal(0xFF000000u, vdp.Frame.Span[row + xOffset + 16]);
        ushort status = vdp.ReadWord(4);
        Assert.Equal(0, status & 0x0060); // no sprite overflow (0x40) or collision (0x20)
    }

    [Fact]
    public void HorizontalAndVerticalScrollEntryZeroBelongsToPlaneAAndEntryOneToPlaneB()
    {
        var vdp = new MegaDriveVdp();
        MegaDriveVdpSnapshot state = vdp.Capture();
        state.Registers[1] = 0x40;  // display on
        state.Registers[2] = 0x10;  // plane A at $4000
        state.Registers[4] = 0x06;  // plane B at $C000
        state.Registers[13] = 0x20; // HScroll table at $8000
        state.Registers[12] = 0x00; // H32
        state.Vram[0x4000] = 0x00; state.Vram[0x4001] = 0x01; // plane A column 0 = tile 1 (red)
        state.Vram[0xC000] = 0x00; state.Vram[0xC001] = 0x02; // plane B column 0 = tile 2 (green)
        Array.Fill(state.Vram, (byte)0x11, 32, 32);
        Array.Fill(state.Vram, (byte)0x22, 64, 32);
        state.Vram[0x8001] = 8;     // plane A HScroll = +8 (moves right)
        state.Vram[0x8003] = 0;     // plane B HScroll = 0
        state.Cram[1] = 0x000E;
        state.Cram[2] = 0x00E0;
        vdp.Restore(state);
        vdp.Advance(MegaDriveVdp.MasterCyclesPerLine, MegaDriveProfile.All[0]);

        int xOffset = (MegaDriveVdp.Width - 256) / 2;
        int row = 8 * MegaDriveVdp.Width;
        Assert.Equal(0xFF00FF00u, vdp.Frame.Span[row + xOffset]);     // B stays; A moved away
        Assert.Equal(0xFFFF0000u, vdp.Frame.Span[row + xOffset + 8]); // A now covers column 1
    }

    [Fact]
    public void ConsecutiveDataPortReadsReturnConsecutiveWords()
    {
        var vdp = new MegaDriveVdp();
        WriteRegister(vdp, 15, 2);
        WriteCommand(vdp, 0x0100, code: 1);
        foreach (ushort word in new ushort[] { 0x1111, 0x2222, 0x3333 })
        {
            vdp.WriteWord(0, word);
            vdp.Advance(112, MegaDriveProfile.All[0]);
        }

        WriteCommand(vdp, 0x0100, code: 0);

        Assert.Equal((ushort)0x1111, vdp.ReadWord(0));
        Assert.Equal((ushort)0x2222, vdp.ReadWord(0));
        Assert.Equal((ushort)0x3333, vdp.ReadWord(0));
    }

    [Fact]
    public void MidLineRasterRegisterAndCramWritesSplitTheCurrentScanline()
    {
        var vdp = new MegaDriveVdp();
        MegaDriveProfile ntsc = MegaDriveProfile.All[0];
        WriteRegister(vdp, 12, 0x81); // H40 (320px)
        WriteRegister(vdp, 7, 0x01);  // backdrop = CRAM[1]
        // Set CRAM[1] = red (0x000E), CRAM[2] = green (0x00E0) before the visible line
        WriteRegister(vdp, 15, 2);
        WriteCommand(vdp, 0x0002, code: 3);
        vdp.WriteWord(0, 0x000E);
        vdp.WriteWord(0, 0x00E0);
        vdp.Advance(224, ntsc); // drain FIFO before line 0 active scan

        // Advance halfway through active scan of line 0 (1280 of 2560 active master ticks -> pixel 160)
        vdp.Advance(1280, ntsc);
        // Mid-line register write: change backdrop from CRAM[1] (red) to CRAM[2] (green)
        WriteRegister(vdp, 7, 0x02);
        // Advance to the three-quarter point (1920 -> pixel 240) and overwrite CRAM[2] with blue (0x0E00) via FIFO
        vdp.Advance(640, ntsc);
        WriteCommand(vdp, 0x0004, code: 3);
        vdp.WriteWord(0, 0x0E00);
        vdp.Advance(MegaDriveVdp.MasterCyclesPerLine - 1920, ntsc);

        int row = 8 * MegaDriveVdp.Width;
        Assert.Equal(0xFFFF0000u, vdp.Frame.Span[row + 40]);   // left region: red
        Assert.Equal(0xFF00FF00u, vdp.Frame.Span[row + 200]);  // middle region (after pixel 188): green
        Assert.Equal(0xFF0000FFu, vdp.Frame.Span[row + 300]);  // right region (after pixel 268): blue
    }

    private static void WriteRegister(MegaDriveVdp vdp, byte register, byte value) =>
        vdp.WriteWord(4, (ushort)(0x8000 | (register << 8) | value));

    private static void WriteCommand(MegaDriveVdp vdp, ushort address, byte code)
    {
        vdp.WriteWord(4, (ushort)(((code & 3) << 14) | (address & 0x3FFF)));
        vdp.WriteWord(4, (ushort)(((code >> 2) << 4) | ((address >> 14) & 3)));
    }
}
