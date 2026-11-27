using WpfApp4.Emu.Chips.C64.Contracts;
using WpfApp4.Emu.Chips.C64.VicII;

namespace WpfApp4.Emu.Tests.Machines;

public sealed class C64VicIITimingProfileTests
{
    [Theory]
    [InlineData(65, 263, 17_095)]
    [InlineData(64, 262, 16_768)]
    public void NtscProfiles_DescribeIndependentRasterGeometry(int cyclesPerLine, int linesPerFrame, int totalCycles)
    {
        var profile = cyclesPerLine == 65
            ? C64VicIITimingProfile.Ntsc6567R8
            : C64VicIITimingProfile.Ntsc6567R56A;

        Assert.Equal(cyclesPerLine, profile.CyclesPerLine);
        Assert.Equal(linesPerFrame, profile.LinesPerFrame);
        Assert.Equal(totalCycles, profile.TotalCyclesPerFrame);
        Assert.True(profile.IsBadLineCandidate(0x30, 0x10));
        Assert.True(profile.IsBadLineCandidate(0xF7, 0x17));
        Assert.False(profile.IsBadLineCandidate(0xF8, 0x10));
    }

    [Fact]
    public void Ntsc6567R8_UsesItsOwnSpritePointerSlotsAndRasterRollover()
    {
        var profile = C64VicIITimingProfile.Ntsc6567R8;

        Assert.Equal([59, 61, 63, 65, 2, 4, 6, 8],
            Enumerable.Range(0, 8).Select(profile.SpritePointerCycle));
        Assert.Equal(new C64VicIISlot(0, 1), profile.Advance(new C64VicIISlot(262, 65)));
        Assert.Equal(new C64VicIISlot(262, 65), profile.Advance(new C64VicIISlot(262, 64)));
    }

    [Fact]
    public void RasterScheduler_AdvancesAcrossAnNtsc6567R8Frame()
    {
        var host = new C64CycleHost(new IdleCpu(), new EmptyMemory());
        var scheduler = new C64VicIIPalRasterScheduler(host, 0, 0x0400, 0x1000,
            d011: 0, profile: C64VicIITimingProfile.Ntsc6567R8);

        for (var cycle = 0; cycle < C64VicIITimingProfile.Ntsc6567R8.TotalCyclesPerFrame; cycle++)
            scheduler.Tick();

        Assert.Equal(new C64VicIISlot(0, 1), scheduler.Slot);
        Assert.Equal((ulong)C64VicIITimingProfile.Ntsc6567R8.TotalCyclesPerFrame, host.CycleCount);
    }

    [Theory]
    [InlineData(65, 263)]
    [InlineData(64, 262)]
    public void NtscRasterRegisters_ExposeLastLineThenWrapToZero(int cyclesPerLine, int linesPerFrame)
    {
        var profile = cyclesPerLine == 65
            ? C64VicIITimingProfile.Ntsc6567R8
            : C64VicIITimingProfile.Ntsc6567R56A;
        var registers = new C64VicIIRegisters();
        var host = new C64CycleHost(new IdleCpu(), new EmptyMemory());
        var scheduler = new C64VicIIPalRasterScheduler(host, 0, 0x0400, 0x1000,
            d011: 0, profile: profile, registers: registers);

        for (var cycle = 0; cycle < (linesPerFrame - 1) * cyclesPerLine; cycle++) scheduler.Tick();
        scheduler.Tick(); // Line 262/261, cycle 1.
        Assert.Equal(linesPerFrame - 1, ReadRasterCounter(registers));

        for (var cycle = 1; cycle < cyclesPerLine; cycle++) scheduler.Tick();
        scheduler.Tick(); // Line 0, cycle 1.
        Assert.Equal(0, ReadRasterCounter(registers));
    }

    [Theory]
    [InlineData(65)]
    [InlineData(64)]
    public void NtscRasterIrq_LineZeroComparesOnCycleTwo(int cyclesPerLine)
    {
        var profile = cyclesPerLine == 65
            ? C64VicIITimingProfile.Ntsc6567R8
            : C64VicIITimingProfile.Ntsc6567R56A;
        var registers = new C64VicIIRegisters();
        registers.Write(0x1A, 0x01);
        var host = new C64CycleHost(new IdleCpu(), new EmptyMemory());
        var scheduler = new C64VicIIPalRasterScheduler(host, 0, 0x0400, 0x1000,
            d011: 0, profile: profile, registers: registers);

        scheduler.Tick();
        Assert.False(host.Interrupts.IrqAsserted);
        scheduler.Tick();
        Assert.True(host.Interrupts.IrqAsserted);
        Assert.True(registers.IrqAsserted);
    }

    private static int ReadRasterCounter(C64VicIIRegisters registers) =>
        ((registers.Read(C64VicIIRegisters.DisplayControlOffset) & 0x80) << 1)
        | registers.Read(C64VicIIRegisters.RasterOffset);

    [Theory]
    [InlineData(12, false)]
    [InlineData(13, true)]
    [InlineData(40, true)]
    [InlineData(41, false)]
    public void Ntsc6567R8Geometry_RecognizesItsVerticalBlanking(int rasterLine, bool blanked)
    {
        Assert.Equal(blanked, C64VicIIBorderGeometry.Ntsc6567R8.IsVerticallyBlanked(rasterLine));
    }

    [Fact]
    public void Ntsc6567R8Geometry_OrdersVisibleRowsAcrossRasterRollover()
    {
        var geometry = C64VicIIBorderGeometry.Ntsc6567R8;
        var profile = C64VicIITimingProfile.Ntsc6567R8;

        Assert.Equal(235, geometry.VisibleLineCount(profile));
        Assert.Equal(41, geometry.VisibleFirstLine(profile));
        Assert.Equal(0, geometry.VisibleRow(41, profile));
        Assert.Equal(221, geometry.VisibleRow(262, profile));
        Assert.Equal(222, geometry.VisibleRow(0, profile));
        Assert.Equal(234, geometry.VisibleRow(12, profile));
        Assert.Equal(94, geometry.VisibleCropStart(C64VicIIFrameRenderer.VisibleWidth));
    }

    private sealed class IdleCpu : IC64HostCpu
    {
        public ushort ProgramCounter => 0;
        public Mos6502BusTransfer? LastBusTransfer => null;
        public Mos6502TickResult Tick(bool rdyHigh, bool aecHigh) => Mos6502TickResult.Advanced;
        public void SetIrq(bool asserted) { }
        public void SetNmiPinHigh(bool high) { }
    }

    private sealed class EmptyMemory : IC64HostMemory
    {
        public byte ReadVic(byte bank, ushort offset) => 0;
        public byte ReadVicColorRam(ushort offset) => 0;
        public byte ReadRam(ushort address) => 0;
    }
}
