using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaCiaAndBusTests
{
    [Fact]
    public void CiaBPortAConnectsPaulaSerialControlAndModemLines()
    {
        (AmigaBus bus, _) = CreateBus();
        bus.CiaB.WriteRegister(0, 0x3F);
        bus.CiaB.WriteRegister(2, 0xC0);
        bus.CiaB.WriteRegister(0, 0x3F); // /DTR and /RTS low: both asserted
        Assert.Equal(new WpfApp4.Emu.Abstractions.Serial.SerialControlLines(true, true), bus.Custom.PaulaSerial.ComputerLines);

        bus.Custom.PaulaSerial.SetDeviceLines(new(true, true, true, false));
        Assert.Equal(0x07, bus.CiaB.ReadRegister(0)); // /CD, /CTS, /DSR active low; parallel pins remain high
    }

    [Fact]
    public void CiaBRestoreRestoresPaulaSerialControlLines()
    {
        (AmigaBus bus, _) = CreateBus();
        bus.CiaB.WriteRegister(0, 0x3F);
        bus.CiaB.WriteRegister(2, 0xC0);
        AmigaCia8520Snapshot snapshot = bus.CiaB.Capture();
        bus.CiaB.WriteRegister(0, 0xFF);
        Assert.Equal(new WpfApp4.Emu.Abstractions.Serial.SerialControlLines(false, false), bus.Custom.PaulaSerial.ComputerLines);

        bus.CiaB.Restore(snapshot);

        Assert.Equal(new WpfApp4.Emu.Abstractions.Serial.SerialControlLines(true, true), bus.Custom.PaulaSerial.ComputerLines);
    }

    [Fact]
    public void PaulaSerialRegistersAndReceiveInterruptClearAreMapped()
    {
        (AmigaBus bus, _) = CreateBus();
        bus.Custom.PaulaSerial.AttachInterrupt((bit, active) => bus.Custom.SetInterruptSource(bit, active));
        bus.WriteWordBigEndian(AmigaBus.CustomStart + 0x032, 0, M68kFunctionCode.SupervisorData);
        bus.WriteWordBigEndian(AmigaBus.CustomStart + 0x030, 0x005A, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x2800, bus.ReadWordBigEndian(AmigaBus.CustomStart + 0x018, M68kFunctionCode.SupervisorData) & 0x3800);
        Assert.True(bus.Custom.PaulaSerial.TrySendToComputer(0x5A));
        bus.Custom.PaulaSerial.Advance(20);
        Assert.Equal(0x405A, bus.Custom.PaulaSerial.ReadDataRegister() & 0xC7FF);
        Assert.Equal(0x405A, bus.ReadWordBigEndian(AmigaBus.CustomStart + 0x018, M68kFunctionCode.SupervisorData) & 0xC7FF);
        Assert.Equal(0x0801, bus.Custom.Intreq);

        bus.WriteWordBigEndian(AmigaBus.CustomStart + 0x09C, 0x0800, M68kFunctionCode.SupervisorData);

        Assert.Equal(0x0001, bus.Custom.Intreq);
        Assert.Equal(0, bus.ReadWordBigEndian(AmigaBus.CustomStart + 0x018, M68kFunctionCode.SupervisorData) & 0xC000);
    }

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
        cia.AdvanceEClock(3); // two cycles of start delay, then the counts 1 and 0
        Assert.False(cia.IrqAsserted);
        cia.AdvanceEClock(1);
        Assert.True(cia.IrqAsserted);
        Assert.Equal(2, bus.InterruptLevel);
        Assert.True((cia.ReadRegister(13) & 0x81) == 0x81);
        Assert.False(cia.IrqAsserted);
        Assert.Equal(0, bus.InterruptLevel);

        bus.WriteWordBigEndian(0xDFF09A, 0xA000, M68kFunctionCode.SupervisorData); // add EXTER enable; master stays enabled
        bus.CiaB.WriteRegister(6, 1); bus.CiaB.WriteRegister(7, 0); bus.CiaB.WriteRegister(13, 0x82); bus.CiaB.WriteRegister(15, 0x11);
        bus.CiaB.AdvanceEClock(4);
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
        Assert.Equal(0, cia.ReadRegister(13) & flag);
        cia.AdvanceEClock(1);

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
        Assert.Equal(0x40, cia.ReadRegister(1) & 0x40); // the start delay: no underflow yet
        cia.AdvanceEClock(1);
        Assert.Equal(0, cia.ReadRegister(1) & 0x40);

        cia.ReadRegister(13);
        cia.WriteRegister(12, 0xA5);
        for (int i = 0; i < 40; i++) cia.AdvanceEClock(2); // eight bits, two underflows each

        Assert.Equal(0x08, cia.ReadRegister(13) & 0x08);
    }

    // Gary decodes only part of the address: Hardware Reference Manual, appendix D (memory map).
    [Fact]
    public void ChipRamRepeatsThroughTheFirstTwoMegabytes()
    {
        (AmigaBus bus, _) = CreateBus();
        DisableOverlay(bus);
        bus.WriteByte(0x001000, 0x5A, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x5A, bus.ReadByte(0x081000, M68kFunctionCode.SupervisorData));
        bus.WriteByte(0x181001, 0xA5, M68kFunctionCode.SupervisorData);
        Assert.Equal(0xA5, bus.ChipRam[0x1001]);
    }

    [Fact]
    public void CiasAnswerWhereverA12OrA13SelectsThem()
    {
        (AmigaBus bus, _) = CreateBus();
        bus.WriteByte(0xA0E201, 0x03, M68kFunctionCode.SupervisorData); // CIA-A DDRA through a mirror
        Assert.Equal(0x03, bus.CiaA.ReadRegister(2));
        bus.WriteWordBigEndian(0xBFC200, 0x1122, M68kFunctionCode.SupervisorData); // both selected, each on its half
        Assert.Equal(0x11, bus.CiaB.ReadRegister(2));
        Assert.Equal(0x22, bus.CiaA.ReadRegister(2));
    }

    [Theory]
    [InlineData(0, 0xC0009Au, true)]  // no slow RAM: the custom chips show through
    [InlineData(0, 0xDF109Au, true)]  // and repeat every 512 bytes
    [InlineData(1, 0xC0009Au, false)] // slow RAM there
    [InlineData(1, 0xC8009Au, true)]  // above it
    [InlineData(0, 0xDC009Au, false)] // the clock's place, empty on an A500
    public void CustomChipsShowThroughWhereNothingElseAnswers(int profile, uint address, bool isCustom)
    {
        byte[] rom = new byte[0x40000];
        AmigaBus bus = new(rom, AmigaProfile.All[profile], new AmigaCustomChips(new AmigaDenise()), new AmigaCia8520(), new AmigaCia8520());

        bus.WriteWordBigEndian(address, 0xC008, M68kFunctionCode.SupervisorData);

        Assert.Equal(isCustom ? 0x4008 : 0, bus.Custom.Intena);
    }

    [Fact]
    public void TheResetInstructionResetsTheChipsButKeepsMemory()
    {
        byte[] rom = new byte[0x40000];
        rom[1] = 7; rom[2] = 0xF0; rom[6] = 1;
        rom[0x100] = 0x4E; rom[0x101] = 0x70; // RESET
        rom[0x102] = 0x60; rom[0x103] = 0xFE;
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[0], rom);
        machine.Bus.ChipRam[0x2000] = 0x77;
        machine.Bus.WriteWordBigEndian(0xDFF096, 0x8200, M68kFunctionCode.SupervisorData);
        machine.Bus.CiaA.WriteRegister(2, 0x03);

        machine.Machine.RunInstruction();

        Assert.Equal(0, machine.Bus.Custom.Dmacon);
        Assert.Equal(0, machine.Bus.CiaA.ReadRegister(2));
        Assert.True(machine.Bus.OverlayEnabled);
        Assert.Equal(0x77, machine.Bus.ChipRam[0x2000]);
        Assert.Equal(0x102u, machine.Machine.Cpu.ProgramCounter); // the processor goes on
    }

    [Fact]
    public void AFallingEdgeOnFlagRaisesTheCiaInterrupt()
    {
        AmigaCia8520 cia = new();
        cia.WriteRegister(13, 0x90);
        cia.SetFlag(true);
        Assert.False(cia.IrqAsserted);
        cia.SetFlag(false); // the disk index pulse is wired here on CIA-B
        Assert.True(cia.IrqAsserted);
    }

    private static void DisableOverlay(AmigaBus bus)
    {
        bus.WriteByte(0xBFE201, 1, M68kFunctionCode.SupervisorData);
        bus.WriteByte(0xBFE001, 0, M68kFunctionCode.SupervisorData);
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
        Assert.Equal(0x8001, machine.Bus.ReadWordBigEndian(0xDFF004, M68kFunctionCode.SupervisorData)); // LOF 1 (no LACE), V8 1
        Assert.Equal(((line & 0xFF) << 8) | clock, machine.Bus.ReadWordBigEndian(0xDFF006, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void JoystickDirectionBitsEncodeEveryDirectionAndDiagonal()
    {
        (AmigaBus bus, _) = CreateBus();
        for (int mask = 0; mask < 16; mask++)
        {
            bool up = (mask & 1) != 0, down = (mask & 2) != 0;
            bool left = (mask & 4) != 0, right = (mask & 8) != 0;
            bus.SetJoystick(2, up, down, left, right, false);

            ushort data = bus.ReadWordBigEndian(0xDFF00C, M68kFunctionCode.SupervisorData);
            Assert.Equal(right, (data & 0x0002) != 0);
            Assert.Equal(left, (data & 0x0200) != 0);
            Assert.Equal(down, ((data & 0x0001) != 0) ^ ((data & 0x0002) != 0));
            Assert.Equal(up, ((data & 0x0100) != 0) ^ ((data & 0x0200) != 0));
        }
    }

    [Fact]
    public void JoystickFireUsesActiveLowCiaPinsAndSurvivesSnapshot()
    {
        (AmigaBus bus, _) = CreateBus();
        bus.SetJoystick(1, false, false, false, false, true);
        bus.SetJoystick(2, false, false, false, false, true);
        Assert.Equal(0, bus.CiaA.ReadRegister(0) & 0xC0);
        AmigaBusSnapshot snapshot = bus.Capture();

        bus.SetJoystick(1, false, false, false, false, false);
        bus.SetJoystick(2, false, false, false, false, false);
        Assert.Equal(0xC0, bus.CiaA.ReadRegister(0) & 0xC0);

        bus.Restore(snapshot);
        Assert.Equal(0, bus.CiaA.ReadRegister(0) & 0xC0);
    }

    [Fact]
    public void PortOneJoystickUsesJoy0DatAndReturnsToMouseCounterOnRelease()
    {
        (AmigaBus bus, _) = CreateBus();
        bus.Custom.MoveMouse(5, 3);
        bus.SetJoystick(1, true, false, false, true, false);
        ushort directions = bus.ReadWordBigEndian(0xDFF00A, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x0103, directions);

        bus.SetJoystick(1, false, false, false, false, false);
        Assert.Equal(0x0305, bus.ReadWordBigEndian(0xDFF00A, M68kFunctionCode.SupervisorData));
    }

    private static (AmigaBus Bus, AmigaDenise Denise) CreateBus(int romSize = 0x40000, byte fill = 0xEA)
    {
        byte[] rom = new byte[romSize]; Array.Fill(rom, fill);
        AmigaDenise denise = new(); AmigaCustomChips custom = new(denise);
        return (new AmigaBus(rom, AmigaProfile.All[0], custom, new AmigaCia8520(), new AmigaCia8520()), denise);
    }
}
