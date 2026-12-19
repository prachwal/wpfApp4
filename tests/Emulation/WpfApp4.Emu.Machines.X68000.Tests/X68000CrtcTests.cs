using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Machines.X68000;

namespace WpfApp4.Emu.Machines.X68000.Tests;

public sealed class X68000CrtcTests
{
    [Theory]
    [InlineData(0x00, 4_857_953, 1, 4)]
    [InlineData(0x04, 9_715_907, 2, 7)]
    [InlineData(0x08, 9_715_907, 2, 7)]
    [InlineData(0x10, 11_591_998, 1, 5)]
    [InlineData(0x14, 17_387_997, 1, 4)]
    public void DisplayAndRasterPinsFollowScanlineBoundaries(int mode, int pixelHz, int verticalBegin, int verticalEnd)
    {
        // One CPU cycle per pixel makes the MAME h-begin, h-end and V-DISP
        // sampling positions directly observable without rounding to CPU cycles.
        ushort[] registers = new ushort[24];
        registers[0] = 7; registers[2] = 1; registers[3] = 5;
        registers[4] = 7; registers[6] = 0; registers[7] = 3;
        registers[9] = 2; registers[20] = (ushort)mode;
        Mfp68901 mfp = new(pixelHz);
        X68000Crtc crtc = new(registers, new byte[0x80000], mfp, pixelHz);
        int multiplier = verticalBegin;
        for (int line = 0; line < 8 * multiplier; line++)
        {
            CheckPins(line, 0, line > verticalBegin && line <= verticalEnd);
            crtc.Advance(2);
            CheckPins(line, 2, line >= verticalBegin && line < verticalEnd);
            crtc.Advance(7);
            CheckPins(line, 9, line >= verticalBegin && line < verticalEnd);
            crtc.Advance(31);
            CheckPins(line, 40, line >= verticalBegin && line < verticalEnd);
            crtc.Advance(24);
        }

        void CheckPins(int line, int phase, bool verticalDisplay)
        {
            bool horizontalDisplay = phase >= 9 && phase < 40;
            bool raster = horizontalDisplay && line == 2 * multiplier;
            int expected = (verticalDisplay ? 0 : 0x10) | (raster ? 0 : 0x40) |
                (horizontalDisplay ? 0 : 0x80);
            Assert.Equal(expected, mfp.GpipInput & 0xD0);
        }
    }

    [Theory]
    [InlineData(9, 0x0000)]
    [InlineData(10, 0x03FF)]
    [InlineData(13, 0x03FF)]
    [InlineData(14, 0x01FF)]
    [InlineData(19, 0x01FF)]
    public void RegisterReadsExposeOnlyReadableBits(int register, int expected)
    {
        X68000Bus bus = new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
        SetRegister(bus, register, 0xFFFF);
        uint address = X68000Bus.CrtcBase + (uint)(register * 2);
        Assert.Equal(expected, (bus.Read(address) << 8) | bus.Read(address + 1));
    }

    [Fact]
    public void InterlacedRasterInterruptUsesDoubledScanlineNumber()
    {
        X68000Bus bus = new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
        bus.Reset();
        SetRegister(bus, 0, 7); SetRegister(bus, 2, 1); SetRegister(bus, 3, 5);
        SetRegister(bus, 4, 5); SetRegister(bus, 6, 0); SetRegister(bus, 7, 3);
        SetRegister(bus, 9, 2); SetRegister(bus, 20, 0x08);
        bus.Advance(145);
        Assert.Equal(0x40, bus.Mfp.GpipInput & 0x40);
        bus.Advance(132);
        Assert.Equal(0, bus.Mfp.GpipInput & 0x40);
    }

    [Fact]
    public void DoubleScanExtendsVerticalDisplayByOneLine()
    {
        X68000Bus bus = new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
        bus.Reset();
        SetRegister(bus, 0, 7); SetRegister(bus, 2, 1); SetRegister(bus, 3, 5);
        SetRegister(bus, 4, 7); SetRegister(bus, 6, 0); SetRegister(bus, 7, 3);
        SetRegister(bus, 20, 0x10);
        bus.Advance(230);
        Assert.Equal(0, bus.Mfp.GpipInput & 0x10);
        bus.Advance(60);
        Assert.Equal(0x10, bus.Mfp.GpipInput & 0x10);
    }

    [Fact]
    public void TimerBClocksKeyboardTransmitterAcrossSnapshots()
    {
        X68000Bus bus = new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
        bus.Reset();
        byte? sent = null;
        bus.Mfp.Transmitted += value => sent = value;
        bus.Mfp.Write(0x10, 1); bus.Mfp.Write(0x0D, 1); // Timer B, divide by four
        bus.Mfp.Write(0x14, 0x88); bus.Mfp.Write(0x16, 1); bus.Mfp.Write(0x17, 0x42);
        X68000BusSnapshot snapshot = bus.Capture();
        bus.Advance(10_000);
        Assert.Equal((byte)0x42, sent);
        Assert.NotEqual(0, bus.Mfp.Read(0x16) & 0x80);
        sent = null;
        bus.Restore(snapshot); bus.Advance(10_000);
        Assert.Equal((byte)0x42, sent);
    }

    [Fact]
    public void TimingDrivesDisplaySyncRasterAndTimerEdgesAcrossSnapshots()
    {
        X68000Bus bus = new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
        bus.Reset();
        SetRegister(bus, 0, 7); SetRegister(bus, 2, 1); SetRegister(bus, 3, 5);
        SetRegister(bus, 4, 5); SetRegister(bus, 6, 0); SetRegister(bus, 7, 3); SetRegister(bus, 9, 2);
        bus.Mfp.Write(1, 0); // falling edges
        bus.Mfp.Write(0x0F, 1); bus.Mfp.Write(0x0C, 8); // Timer A counts V-DISP falling edges
        bus.Advance(20);
        Assert.Equal(0, bus.Mfp.GpipInput & 0x80);
        bus.Advance(120);
        Assert.Equal(0, bus.Mfp.GpipInput & 0x10);
        Assert.NotEqual(0, bus.Mfp.Read(5) & 0x20);
        X68000BusSnapshot snapshot = bus.Capture();
        bus.Advance(145);
        Assert.Equal(0, bus.Mfp.GpipInput & 0x40);
        Assert.NotEqual(0, bus.Mfp.Read(5) & 0x40);
        byte pins = bus.Mfp.GpipInput;
        bus.Restore(snapshot); bus.Advance(145);
        Assert.Equal(pins, bus.Mfp.GpipInput);
    }

    [Fact]
    public void RasterCopyAndMaskedSimultaneousPlaneWritesUseSelectedPlanes()
    {
        X68000Bus bus = new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
        bus.Reset();
        SetRegister(bus, 21, 0x0350); SetRegister(bus, 23, 0xF00F);
        bus.WriteWordBigEndian(0xE00000, 0xABCD, default);
        Assert.Equal(0x0B, bus.Tvram[0]); Assert.Equal(0xC0, bus.Tvram[1]);
        Assert.Equal(0x0B, bus.Tvram[0x40000]); Assert.Equal(0, bus.Tvram[0x20000]);
        SetRegister(bus, 21, 1); SetRegister(bus, 22, 0x0001);
        bus.WriteWordBigEndian(0xE80480, 8, default);
        bus.Advance(3000);
        Assert.Equal(0x0B, bus.Tvram[512]); Assert.Equal(0xC0, bus.Tvram[513]);
        Assert.Equal(0, bus.Tvram[0x40200]);
    }

    [Fact]
    public void GuestCopiesCgromBytesIntoTextPlanes()
    {
        byte[] ipl = new byte[X68000Profile.IplRomBytes];
        byte[] cgrom = new byte[X68000Profile.CgRomBytes]; cgrom[0] = 0xA5; cgrom[1] = 0x5A;
        ipl[0x10001] = 8; ipl[0x10006] = 1; // SSP $80000, PC $100
        byte[] program = [0x30, 0x39, 0x00, 0xF0, 0x00, 0x00, // MOVE.W $F00000,D0
            0x33, 0xC0, 0x00, 0xE0, 0x00, 0x00, // MOVE.W D0,$E00000
            0x60, 0xFE];
        program.CopyTo(ipl, 0x10100);
        X68000Machine machine = X68000Machine.Create(X68000Profile.All[0], ipl, cgrom);
        machine.Machine.Run(100, CancellationToken.None);
        Assert.Equal(0xA5, machine.Bus.Tvram[0]); Assert.Equal(0x5A, machine.Bus.Tvram[1]);
    }

    private static void SetRegister(X68000Bus bus, int register, ushort value) =>
        bus.WriteWordBigEndian(X68000Bus.CrtcBase + (uint)(register * 2), value, default);
}
