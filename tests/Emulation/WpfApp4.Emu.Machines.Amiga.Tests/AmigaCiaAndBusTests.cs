using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaCiaAndBusTests
{
    [Fact]
    public void OverlayUsesEffectiveCiaAOutputAndRomAliasesRemainMapped()
    {
        (AmigaBus bus, _) = CreateBus(0x40000, 0x5A);
        Assert.True(bus.OverlayEnabled);
        Assert.Equal(0x5A, bus.ReadByte(0, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x5A, bus.ReadByte(0xF80000, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x5A, bus.ReadByte(0xFC0000, M68kFunctionCode.SupervisorData));
        bus.WriteByte(0, 0xA5, M68kFunctionCode.SupervisorData);
        Assert.Equal(0, bus.ChipRam[0]);

        bus.WriteByte(0xBFE201, 1, M68kFunctionCode.SupervisorData); // DDRA0 output
        bus.WriteByte(0xBFE001, 0, M68kFunctionCode.SupervisorData); // PRA0 low clears OVL
        Assert.False(bus.OverlayEnabled);
        bus.WriteByte(0, 0xA5, M68kFunctionCode.SupervisorData);
        Assert.Equal(0xA5, bus.ReadByte(0, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void CiaByteLanesAreDecodedAndCia8520TimerAndIcrAreClocked()
    {
        (AmigaBus bus, _) = CreateBus();
        bus.WriteByte(0xBFE201, 0xFF, M68kFunctionCode.SupervisorData);
        bus.WriteByte(0xBFE001, 0x34, M68kFunctionCode.SupervisorData);
        bus.WriteByte(0xBFD300, 0xFF, M68kFunctionCode.SupervisorData);
        bus.WriteByte(0xBFD100, 0x56, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x34, bus.ReadByte(0xBFE001, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xFF, bus.ReadByte(0xBFE000, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x56, bus.ReadByte(0xBFD100, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xFF, bus.ReadByte(0xBFD001, M68kFunctionCode.SupervisorData));

        AmigaCia8520 cia = bus.CiaA;
        bus.WriteWordBigEndian(0xDFF09A, 0xC008, M68kFunctionCode.SupervisorData); // master + PORTS interrupt enable
        cia.WriteRegister(4, 1); cia.WriteRegister(5, 0); cia.WriteRegister(13, 0x81); cia.WriteRegister(14, 0x11);
        cia.AdvanceEClock(2);
        Assert.True(cia.IrqAsserted);
        Assert.Equal(2, bus.InterruptLevel);
        Assert.True((cia.ReadRegister(13) & 0x81) == 0x81);
        Assert.False(cia.IrqAsserted);
        Assert.Equal(0, bus.InterruptLevel);

        bus.WriteWordBigEndian(0xDFF09A, 0xA000, M68kFunctionCode.SupervisorData); // add EXTER enable; master stays enabled
        bus.CiaB.WriteRegister(6, 1); bus.CiaB.WriteRegister(7, 0); bus.CiaB.WriteRegister(13, 0x82); bus.CiaB.WriteRegister(15, 0x11);
        bus.CiaB.AdvanceEClock(2);
        Assert.Equal(6, bus.InterruptLevel);
        Assert.Equal(0x82, bus.CiaB.ReadRegister(13));
        Assert.Equal(0, bus.InterruptLevel);
    }

    [Fact]
    public void CiaTodAndAlarmAreBinary24BitAndSurviveSnapshot()
    {
        AmigaCia8520 cia = new();
        cia.WriteRegister(10, 0x00); cia.WriteRegister(9, 0xFF); cia.WriteRegister(8, 0xFE); // low byte last: it starts TOD
        cia.WriteRegister(15, 0x80); // CRB7 routes TOD writes to the alarm.
        cia.WriteRegister(8, 0x00); cia.WriteRegister(9, 0x00); cia.WriteRegister(10, 0x01);
        cia.WriteRegister(15, 0x00);
        cia.ClockTod(); cia.ClockTod();
        Assert.Equal(0x010000u, (uint)(cia.ReadRegister(10) << 16 | cia.ReadRegister(9) << 8 | cia.ReadRegister(8)));
        AmigaCia8520 restored = new(); restored.Restore(cia.Capture());
        Assert.Equal(cia.Capture(), restored.Capture());
    }

    [Fact]
    public void CustomRegistersUseSetClearAndInterruptPriority()
    {
        AmigaDenise denise = new(); AmigaCustomChips custom = new(denise);
        custom.WriteRegister(AmigaCustomChips.IntenaOffset, 0xC028); // master + PORTS + VERTB
        custom.SetInterruptSource(3, true); custom.SetInterruptSource(5, true);
        Assert.Equal(3, custom.InterruptLevel);
        custom.WriteRegister(AmigaCustomChips.IntenaOffset, 0x0020); // clear VERTB enable
        Assert.Equal(2, custom.InterruptLevel);
        custom.WriteRegister(AmigaCustomChips.IntreqOffset, 0x0008); // clear PORTS request
        Assert.Equal(0, custom.InterruptLevel);
        custom.WriteRegister(AmigaCustomChips.DmaconOffset, 0x8201);
        Assert.Equal(0x0201, custom.Dmacon);
        custom.WriteRegister(AmigaCustomChips.DmaconOffset, 0x0001);
        Assert.Equal(0x0200, custom.Dmacon);
    }

    [Fact]
    public void BusWordWritesApplySetClearOnceAndWriteOnlyReadbackStaysSeparate()
    {
        (AmigaBus bus, _) = CreateBus();
        bus.WriteWordBigEndian(0xDFF09A, 0xC008, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x4008, bus.Custom.Intena);
        bus.WriteWordBigEndian(0xDFF09C, 0x8008, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x0008, bus.Custom.Intreq);
        bus.WriteWordBigEndian(0xDFF096, 0x8201, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x0201, bus.Custom.Dmacon);
        bus.WriteWordBigEndian(0xDFF09E, 0x8123, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x0123, bus.Custom.ReadRegister(0x010));
        Assert.Equal(0xFFFF, bus.ReadWordBigEndian(0xDFF096, M68kFunctionCode.SupervisorData));
    }

    // Amiga Hardware Reference Manual, appendix F (8520): the three places where it differs from the 6526 or was missing.
    [Theory]
    [InlineData(4, 5, 14, 0x01)]
    [InlineData(6, 7, 15, 0x02)]
    public void WritingTheHighByteInOneShotModeStartsTheTimer(int low, int high, int control, int flag)
    {
        AmigaCia8520 cia = new();
        cia.WriteRegister(control, 0x08); // one-shot, not started
        cia.WriteRegister(low, 2);
        cia.WriteRegister(high, 0);
        Assert.Equal(0x09, cia.ReadRegister(control));

        cia.AdvanceEClock(3);

        Assert.Equal(flag, cia.ReadRegister(13) & flag);
        Assert.Equal(0x08, cia.ReadRegister(control)); // stopped again
    }

    [Fact]
    public void TodStopsOnAWriteToItsUpperBytesUntilTheLowByteIsWritten()
    {
        AmigaCia8520 cia = new();
        cia.WriteRegister(10, 0x00); cia.WriteRegister(9, 0x01);
        cia.ClockTod();
        Assert.Equal(0x000100u, cia.Capture().Tod);

        AmigaCia8520 restored = new(); restored.Restore(cia.Capture());
        restored.ClockTod();
        Assert.Equal(0x000100u, restored.Capture().Tod); // still stopped after a save state

        restored.WriteRegister(8, 0xFF);
        restored.ClockTod();
        Assert.Equal(0x000200u, restored.Capture().Tod);
    }

    [Fact]
    public void CiaATodCountsFramesAndCiaBTodCountsLines()
    {
        AmigaMachine machine = CreateIdleMachine();

        machine.Machine.Run(AmigaProfile.FrameCycles + AmigaProfile.CpuCyclesPerLine * 5, CancellationToken.None);

        Assert.Equal(1u, machine.Bus.CiaA.Capture().Tod);
        Assert.InRange(machine.Bus.CiaB.Capture().Tod, 317u, 318u); // 312 lines and 5 more
    }

    [Fact]
    public void TimerAShowsOnPortBBit6AndShiftsTheSerialPortOut()
    {
        AmigaCia8520 cia = new();
        cia.WriteRegister(4, 1); cia.WriteRegister(5, 0);
        cia.WriteRegister(14, 0x47); // serial output, toggle on PB6, start
        Assert.Equal(0x40, cia.ReadRegister(1) & 0x40);
        cia.AdvanceEClock(2);
        Assert.Equal(0, cia.ReadRegister(1) & 0x40);

        cia.ReadRegister(13);
        cia.WriteRegister(12, 0xA5);
        for (int i = 0; i < 40; i++) cia.AdvanceEClock(2); // eight bits, two underflows each

        Assert.Equal(0x08, cia.ReadRegister(13) & 0x08);
    }

    private static AmigaMachine CreateIdleMachine()
    {
        byte[] rom = new byte[0x40000];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1; // SSP $0007F000, PC $00000100 in the ROM overlay
        rom[0x100] = 0x60; rom[0x101] = 0xFE; // BRA to itself
        return AmigaMachine.Create(AmigaProfile.All[0], rom);
    }

    // DiagROM flashes the background with move.b VHPOSR -> COLOR00 while it waits for a key.
    [Fact]
    public void AByteWrittenToACustomRegisterLandsInBothHalves()
    {
        (AmigaBus bus, AmigaDenise denise) = CreateBus();
        bus.WriteByte(0xDFF180, 0x05, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x505, denise.Capture().Colors[0]);
        bus.WriteByte(0xDFF183, 0x0A, M68kFunctionCode.SupervisorData); // odd address, same rule
        Assert.Equal(0xA0A, denise.Capture().Colors[1]);
    }

    [Fact]
    public void VhposrAndVposrFollowTheBeam()
    {
        AmigaMachine machine = CreateIdleMachine();
        machine.Machine.Run(AmigaProfile.CpuCyclesPerLine * 300 + 100, CancellationToken.None);

        int line = machine.Clock.Line, clock = machine.Clock.LineCycleRemainder / 2;
        Assert.InRange(line, 300, 301);
        Assert.Equal(1, machine.Bus.ReadWordBigEndian(0xDFF004, M68kFunctionCode.SupervisorData));
        Assert.Equal(((line & 0xFF) << 8) | clock, machine.Bus.ReadWordBigEndian(0xDFF006, M68kFunctionCode.SupervisorData));
    }

    private static (AmigaBus Bus, AmigaDenise Denise) CreateBus(int romSize = 0x40000, byte fill = 0xEA)
    {
        byte[] rom = new byte[romSize]; Array.Fill(rom, fill);
        AmigaDenise denise = new(); AmigaCustomChips custom = new(denise);
        return (new AmigaBus(rom, AmigaProfile.All[0], custom, new AmigaCia8520(), new AmigaCia8520()), denise);
    }
}
