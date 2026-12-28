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
        Assert.Equal(0x415A, bus.Custom.PaulaSerial.ReadDataRegister() & 0xC7FF);
        Assert.Equal(0x415A, bus.ReadWordBigEndian(AmigaBus.CustomStart + 0x018, M68kFunctionCode.SupervisorData) & 0xC7FF);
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
        custom.WriteRegister(AmigaCustomChips.IntreqOffset, 0x0008); // level-sensitive PORTS re-latches while source stays active
        Assert.Equal(2, custom.InterruptLevel);
        custom.SetInterruptSource(3, false); // deassert /INT2 (e.g. CIA-A ICR read)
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

    [Fact]
    public void A501RtcIsPresentOnlyWhenSlowRamIsConfiguredAndDecodesBcdRegisters()
    {
        byte[] rom = new byte[0x40000];
        AmigaBus bus512k = new(rom, AmigaProfile.All[0], new AmigaCustomChips(new AmigaDenise()), new AmigaCia8520(), new AmigaCia8520());
        Assert.Null(bus512k.Rtc);
        Assert.Equal(0xFF, bus512k.ReadByte(0xDC0000, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xFF, bus512k.ReadByte(0xDC0003, M68kFunctionCode.SupervisorData));
        bus512k.WriteByte(0xDC003F, 0x04, M68kFunctionCode.SupervisorData);
        Assert.Equal(0xFF, bus512k.ReadByte(0xDC003F, M68kFunctionCode.SupervisorData));

        AmigaBus bus1m = new(rom, AmigaProfile.All[1], new AmigaCustomChips(new AmigaDenise()), new AmigaCia8520(), new AmigaCia8520());
        Assert.NotNull(bus1m.Rtc);
        bus1m.Rtc.SetTime(new DateTime(1992, 11, 27, 14, 35, 49)); // Friday (5)

        // Registers 0..15 at odd bytes (offset & 0x3F), index (offset >> 2) & 0x0F.
        Assert.Equal(9, bus1m.ReadByte(0xDC0003, M68kFunctionCode.SupervisorData)); // S1
        Assert.Equal(4, bus1m.ReadByte(0xDC0007, M68kFunctionCode.SupervisorData)); // S10
        Assert.Equal(5, bus1m.ReadByte(0xDC000B, M68kFunctionCode.SupervisorData)); // MI1
        Assert.Equal(3, bus1m.ReadByte(0xDC000F, M68kFunctionCode.SupervisorData)); // MI10
        Assert.Equal(4, bus1m.ReadByte(0xDC0013, M68kFunctionCode.SupervisorData)); // H1
        Assert.Equal(1, bus1m.ReadByte(0xDC0017, M68kFunctionCode.SupervisorData)); // H10
        Assert.Equal(7, bus1m.ReadByte(0xDC001B, M68kFunctionCode.SupervisorData)); // D1
        Assert.Equal(2, bus1m.ReadByte(0xDC001F, M68kFunctionCode.SupervisorData)); // D10
        Assert.Equal(1, bus1m.ReadByte(0xDC0023, M68kFunctionCode.SupervisorData)); // MO1
        Assert.Equal(1, bus1m.ReadByte(0xDC0027, M68kFunctionCode.SupervisorData)); // MO10
        Assert.Equal(2, bus1m.ReadByte(0xDC002B, M68kFunctionCode.SupervisorData)); // Y1
        Assert.Equal(9, bus1m.ReadByte(0xDC002F, M68kFunctionCode.SupervisorData)); // Y10
        Assert.Equal(5, bus1m.ReadByte(0xDC0033, M68kFunctionCode.SupervisorData)); // W
        Assert.Equal(0, bus1m.ReadByte(0xDC0037, M68kFunctionCode.SupervisorData)); // CD
        Assert.Equal(0, bus1m.ReadByte(0xDC003B, M68kFunctionCode.SupervisorData)); // CE
        Assert.Equal(4, bus1m.ReadByte(0xDC003F, M68kFunctionCode.SupervisorData)); // CF (24h mode)
        Assert.Equal(0xFF, bus1m.ReadByte(0xDC0002, M68kFunctionCode.SupervisorData)); // even byte undriven

        // 4-bit register write/read and mirroring across $DC0000-$DCFFFF.
        bus1m.WriteByte(0xDC0043, 0xA7, M68kFunctionCode.SupervisorData); // reg 0 mirror
        Assert.Equal(7, bus1m.ReadByte(0xDC0003, M68kFunctionCode.SupervisorData));
        bus1m.WriteByte(0xDC0037, 0x0F, M68kFunctionCode.SupervisorData); // CD: bit 1 BUSY stays 0
        Assert.Equal(0x0D, bus1m.ReadByte(0xDC0037, M68kFunctionCode.SupervisorData));

        AmigaBusSnapshot snapshot = bus1m.Capture();
        bus1m.WriteByte(0xDC0003, 0x01, M68kFunctionCode.SupervisorData);
        Assert.Equal(1, bus1m.ReadByte(0xDC0003, M68kFunctionCode.SupervisorData));
        bus1m.Restore(snapshot);
        Assert.Equal(7, bus1m.ReadByte(0xDC0003, M68kFunctionCode.SupervisorData));

        // Legacy snapshots without Rtc remain compatible.
        bus1m.Restore(snapshot with { Rtc = null });
        Assert.Equal(7, bus1m.ReadByte(0xDC0003, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void Pot0DatAndPot1DatResetOnPotGoStartAndSurviveSnapshot()
    {
        (AmigaBus bus, _) = CreateBus();
        Assert.Equal(0, bus.ReadWordBigEndian(0xDFF012, M68kFunctionCode.SupervisorData));
        Assert.Equal(0, bus.ReadWordBigEndian(0xDFF014, M68kFunctionCode.SupervisorData));

        AmigaCustomSnapshot seeded = bus.Custom.Capture() with { Pot0Dat = 0x1234, Pot1Dat = 0xABCD };
        bus.Custom.Restore(seeded);
        Assert.Equal(0x1234, bus.ReadWordBigEndian(0xDFF012, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xABCD, bus.ReadWordBigEndian(0xDFF014, M68kFunctionCode.SupervisorData));

        // Writing POTGO without START (bit 0 = 0) preserves POT0DAT/POT1DAT.
        bus.WriteWordBigEndian(0xDFF034, 0xFF00, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x1234, bus.ReadWordBigEndian(0xDFF012, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xABCD, bus.ReadWordBigEndian(0xDFF014, M68kFunctionCode.SupervisorData));

        // Writing POTGO with START (bit 0 = 1) resets both counters to 0.
        bus.WriteWordBigEndian(0xDFF034, 0x0001, M68kFunctionCode.SupervisorData);
        Assert.Equal(0, bus.ReadWordBigEndian(0xDFF012, M68kFunctionCode.SupervisorData));
        Assert.Equal(0, bus.ReadWordBigEndian(0xDFF014, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void ChipAndSlowRamIncurAgnusDmaWaitStatesWhileKickstartRomDoesNot()
    {
        static AmigaMachine CreateProgramMachine(uint codeStart, bool useBlitterPriority, bool useSixBitplanes)
        {
            byte[] rom = new byte[256 * 1024];
            // SSP = $0007F000, initial PC = $00F80100 (Kickstart ROM so OVL can be disabled cleanly)
            rom[0] = 0x00; rom[1] = 0x07; rom[2] = 0xF0; rom[3] = 0x00;
            rom[4] = 0x00; rom[5] = 0xF8; rom[6] = 0x01; rom[7] = 0x00;

            // Trampoline at $F80100: disable OVL, set BPLCON0/DDFSTRT/DDFSTOP if requested, start blit if requested, jump to codeStart.
            List<ushort> boot =
            [
                0x13FC, 0x0001, 0x00BF, 0xE201, // MOVE.B #1,$BFE201
                0x13FC, 0x0000, 0x00BF, 0xE001, // MOVE.B #0,$BFE001 (OVL=0)
            ];
            if (useSixBitplanes)
            {
                boot.AddRange([0x33FC, 0xC000, 0x00DF, 0xF100]); // MOVE.W #$C000,$DFF100 (HiRes 4 planes: 100% even slots busy in DDF)
                boot.AddRange([0x33FC, 0x003C, 0x00DF, 0xF092]); // MOVE.W #$003C,$DFF092 (DDFSTRT)
                boot.AddRange([0x33FC, 0x00D4, 0x00DF, 0xF094]); // MOVE.W #$00D4,$DFF094 (DDFSTOP)
                boot.AddRange([0x33FC, 0x8300, 0x00DF, 0xF096]); // MOVE.W #$8300,$DFF096 (DMAEN | BPLEN)
            }
            if (useBlitterPriority)
            {
                boot.AddRange([0x33FC, 0x8640, 0x00DF, 0xF096]); // MOVE.W #$8640,$DFF096 (DMAEN | BLTEN | BLTPRI)
                boot.AddRange([0x33FC, 0x09F0, 0x00DF, 0xF040]); // MOVE.W #$09F0,$DFF040 (BLTCON0: USEA | USED full-bus copy)
                boot.AddRange([0x33FC, 0x0002, 0x00DF, 0xF050]); // MOVE.W #$0002,$DFF050 (BLTAPTH = $20000)
                boot.AddRange([0x33FC, 0x0000, 0x00DF, 0xF052]); // MOVE.W #$0000,$DFF052
                boot.AddRange([0x33FC, 0x0002, 0x00DF, 0xF054]); // MOVE.W #$0002,$DFF054 (BLTDPTH = $20000)
                boot.AddRange([0x33FC, 0x0000, 0x00DF, 0xF056]); // MOVE.W #$0000,$DFF056
                boot.AddRange([0x33FC, 0xFFC0, 0x00DF, 0xF058]); // MOVE.W #$FFC0,$DFF058 (BLTSIZE: 1024*64 words)
            }
            boot.AddRange([0x4EF9, (ushort)(codeStart >> 16), (ushort)codeStart]); // JMP codeStart
            for (int i = 0; i < boot.Count; i++)
            {
                rom[0x100 + i * 2] = (byte)(boot[i] >> 8);
                rom[0x100 + i * 2 + 1] = (byte)boot[i];
            }

            // Counter loop at codeStart: ADDQ.L #1,D0 (0x5280); BRA.S -4 (0x60FC)
            const ushort opAddq = 0x5280;
            const ushort opBra = 0x60FC;
            if (codeStart >= 0xF80000)
            {
                int offset = (int)(codeStart - 0xF80000);
                rom[offset] = (byte)(opAddq >> 8); rom[offset + 1] = (byte)(opAddq & 0xFF);
                rom[offset + 2] = (byte)(opBra >> 8); rom[offset + 3] = (byte)(opBra & 0xFF);
            }

            AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[1], rom); // a500-pal-1m (Chip + Slow RAM)
            machine.Reset();
            if (codeStart < 0xF80000)
            {
                machine.Bus.WriteWordBigEndian(codeStart, opAddq, M68kFunctionCode.SupervisorData);
                machine.Bus.WriteWordBigEndian(codeStart + 2, opBra, M68kFunctionCode.SupervisorData);
                // Temporarily bypass OVL for initial placement in Chip RAM
                if (codeStart < AmigaProfile.ChipRamBytes)
                {
                    machine.Bus.ChipRam[codeStart] = (byte)(opAddq >> 8);
                    machine.Bus.ChipRam[codeStart + 1] = (byte)(opAddq & 0xFF);
                    machine.Bus.ChipRam[codeStart + 2] = (byte)(opBra >> 8);
                    machine.Bus.ChipRam[codeStart + 3] = (byte)(opBra & 0xFF);
                }
            }
            return machine;
        }

        static long MeasureIterations(uint codeStart, bool bltPri, bool bitplanes)
        {
            AmigaMachine machine = CreateProgramMachine(codeStart, bltPri, bitplanes);
            // Run past boot trampoline + into active visible lines (frame 0)
            machine.Machine.Run(AmigaProfile.FrameCycles, CancellationToken.None);
            var cpu = (WpfApp4.Emu.Abstractions.Debugging.IDebuggableCpu)machine.Machine.Cpu;
            long before = cpu.GetRegister("D0");
            machine.Machine.Run(AmigaProfile.FrameCycles, CancellationToken.None);
            return cpu.GetRegister("D0") - before;
        }

        long romNoDma = MeasureIterations(0x00F8_2000, bltPri: false, bitplanes: false);
        long romBlitter = MeasureIterations(0x00F8_2000, bltPri: true, bitplanes: false);
        long romPlanes = MeasureIterations(0x00F8_2000, bltPri: false, bitplanes: true);
        Assert.InRange(romBlitter, romNoDma - 1, romNoDma + 1);
        Assert.InRange(romPlanes, romNoDma - 1, romNoDma + 1);

        // Direct bus check: under active HiRes 4-plane DMA inside DDF ($3C..$D4), Kickstart ROM incurs 0 stall cycles while Chip RAM and Slow RAM stall.
        AmigaMachine direct = CreateProgramMachine(0x00F8_2000, useBlitterPriority: false, useSixBitplanes: true);
        direct.Machine.Run(AmigaProfile.FrameCycles, CancellationToken.None);
        direct.Clock.Advance(AmigaProfile.CpuCyclesPerLine * 0x40 + 0xA0); // line $40, colour clock $50 (inside $3C..$D4)
        direct.Bus.TakeStallCycles(0);
        _ = direct.Bus.ReadWordBigEndian(0x00F8_2000, M68kFunctionCode.SupervisorProgram);
        Assert.Equal(0, direct.Bus.TakeStallCycles(4));
        _ = direct.Bus.ReadWordBigEndian(0x0000_2000, M68kFunctionCode.SupervisorProgram);
        Assert.True(direct.Bus.TakeStallCycles(4) > 0, "Chip RAM read during active HiRes bitplanes should incur wait-states.");
        _ = direct.Bus.ReadWordBigEndian(0x00C0_2000, M68kFunctionCode.SupervisorProgram);
        Assert.True(direct.Bus.TakeStallCycles(4) > 0, "Slow RAM read during active HiRes bitplanes should incur wait-states.");

        long chipNoDma = MeasureIterations(0x0000_2000, bltPri: false, bitplanes: false);
        long chipBlitter = MeasureIterations(0x0000_2000, bltPri: true, bitplanes: false);
        long chipPlanes = MeasureIterations(0x0000_2000, bltPri: false, bitplanes: true);
        Assert.True(chipBlitter < chipNoDma / 2, $"Chip RAM under BLTPRI=1 should stall heavily: {chipBlitter} vs {chipNoDma}.");
        Assert.True(chipPlanes < chipNoDma, $"Chip RAM under 4 HiRes bitplanes should stall: {chipPlanes} vs {chipNoDma}.");

        long slowNoDma = MeasureIterations(0x00C0_2000, bltPri: false, bitplanes: false);
        long slowBlitter = MeasureIterations(0x00C0_2000, bltPri: true, bitplanes: false);
        long slowPlanes = MeasureIterations(0x00C0_2000, bltPri: false, bitplanes: true);
        Assert.True(slowBlitter < slowNoDma / 2, $"Slow RAM under BLTPRI=1 should stall heavily: {slowBlitter} vs {slowNoDma}.");
        Assert.True(slowPlanes < slowNoDma, $"Slow RAM under 4 HiRes bitplanes should stall: {slowPlanes} vs {slowNoDma}.");
    }

    [Fact]
    public void PeekByteReadsWithoutInjectingStallsOrTriggeringSideEffects()
    {
        byte[] rom = new byte[256 * 1024];
        rom[0x1234] = 0x5A;
        AmigaMachine machine = AmigaMachine.Create(AmigaProfile.All[1], rom); // 512K Chip + 512K Slow
        machine.Bus.WriteByte(0xBFE201, 1, M68kFunctionCode.SupervisorData);
        machine.Bus.WriteByte(0xBFE001, 0, M68kFunctionCode.SupervisorData); // OVL=0
        machine.Bus.ChipRam[0x2000] = 0xA5;
        machine.Bus.SlowRam[0x2000] = 0x3C;

        // Enable 4 HiRes bitplanes across DDF $3C..$D4 and step into active display (line $40, clock $50).
        machine.Bus.WriteWordBigEndian(0xDFF100, 0xC000, M68kFunctionCode.SupervisorData);
        machine.Bus.WriteWordBigEndian(0xDFF092, 0x003C, M68kFunctionCode.SupervisorData);
        machine.Bus.WriteWordBigEndian(0xDFF094, 0x00D4, M68kFunctionCode.SupervisorData);
        machine.Bus.WriteWordBigEndian(0xDFF096, 0x8300, M68kFunctionCode.SupervisorData);
        machine.Clock.Advance(AmigaProfile.CpuCyclesPerLine * 0x40 + 0xA0);

        // Trigger a pending CIA-A timer IRQ flag so we verify PeekByte does not acknowledge/clear ICR.
        machine.Bus.CiaA.WriteRegister(4, 1);
        machine.Bus.CiaA.WriteRegister(5, 0);
        machine.Bus.CiaA.WriteRegister(13, 0x81);
        machine.Bus.CiaA.WriteRegister(14, 0x11);
        machine.Bus.CiaA.AdvanceEClock(4);
        Assert.True(machine.Bus.CiaA.IrqAsserted);

        machine.Bus.TakeStallCycles(0);

        Assert.Equal(0xA5, machine.Bus.PeekByte(0x002000));
        Assert.Equal(0x3C, machine.Bus.PeekByte(0xC02000));
        Assert.Equal(0x5A, machine.Bus.PeekByte(0xF81234));
        Assert.Equal(0xFF, machine.Bus.PeekByte(0xDFF00E));
        Assert.Equal(0xFF, machine.Bus.PeekByte(0xDFF018));
        Assert.Equal(0xFF, machine.Bus.PeekByte(0xDFF01A));
        Assert.Equal(0x81, machine.Bus.PeekByte(0xBFED01));

        // Zero phantom Chip-bus stalls injected and CIA-A ICR remained asserted.
        Assert.Equal(0, machine.Bus.TakeStallCycles(4));
        Assert.True(machine.Bus.CiaA.IrqAsserted);
        Assert.Equal(0x81, machine.Bus.CiaA.ReadRegister(13));
    }

    private static (AmigaBus Bus, AmigaDenise Denise) CreateBus(int romSize = 0x40000, byte fill = 0xEA)
    {
        byte[] rom = new byte[romSize]; Array.Fill(rom, fill);
        AmigaDenise denise = new(); AmigaCustomChips custom = new(denise);
        return (new AmigaBus(rom, AmigaProfile.All[0], custom, new AmigaCia8520(), new AmigaCia8520()), denise);
    }
}
