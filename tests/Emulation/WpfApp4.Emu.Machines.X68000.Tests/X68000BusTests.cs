using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.X68000;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WpfApp4.Emu.Machines.X68000.Tests;

public sealed class X68000BusTests
{
    [Fact]
    public void PowerSwitchInputIsLowOnConstructionAndReset()
    {
        X68000Bus bus = CreateBus();
        Assert.Equal(0, bus.ReadByte(0xE88001, M68kFunctionCode.SupervisorData) & 4);

        bus.Mfp.GpipInput |= 4;
        Assert.Equal(4, bus.ReadByte(0xE88001, M68kFunctionCode.SupervisorData) & 4);
        bus.Reset();
        Assert.Equal(0, bus.ReadByte(0xE88001, M68kFunctionCode.SupervisorData) & 4);
    }

    [Fact]
    public void ResetOverlayMirrorsIplUpper64KiBAndHighIplReadDisablesIt()
    {
        byte[] ipl = new byte[X68000Profile.IplRomBytes];
        ipl[0x10000] = 0x12; ipl[0x10001] = 0x34; ipl[0x1FFFF] = 0x56;
        X68000Bus bus = CreateBus(ipl);

        Assert.True(bus.IplOverlayEnabled);
        Assert.Equal(0x12, bus.ReadByte(0, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x34, bus.ReadByte(1, M68kFunctionCode.UserData));
        Assert.Equal(0x56, bus.ReadByte(0xFFFF, M68kFunctionCode.SupervisorProgram));
        Assert.Equal(0x12, bus.ReadByte(0xFF0000, M68kFunctionCode.SupervisorProgram));
        Assert.False(bus.IplOverlayEnabled);
        Assert.Equal(0, bus.ReadByte(0, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void ResetOverlayWriteReachesUnderlyingRamAndGvramPagesSharePackedWords()
    {
        X68000Bus bus = CreateBus();
        bus.WriteByte(0x100, 0xA5, M68kFunctionCode.SupervisorData);
        Assert.Equal(0, bus.ReadByte(0x100, M68kFunctionCode.SupervisorData));
        _ = bus.ReadByte(0xFF0000, M68kFunctionCode.SupervisorProgram);
        Assert.Equal(0xA5, bus.ReadByte(0x100, M68kFunctionCode.UserData));

        bus.WriteByte(0xC00011, 0x0B, M68kFunctionCode.SupervisorData);
        bus.WriteByte(0xD80011, 0x07, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x0B, bus.ReadByte(0xC00011, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x07, bus.ReadByte(0xD80011, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x70, bus.Gvram[0x10]);
        Assert.Equal(0x0B, bus.Gvram[0x11]);
        bus.WriteByte(0x01000000, 0xCC, M68kFunctionCode.SupervisorData);
        Assert.Equal(0xCC, bus.ReadByte(0, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void MapsCgromAndSramAndRestoresAllMemoryAndOverlay()
    {
        byte[] cgrom = new byte[X68000Profile.CgRomBytes]; cgrom[^1] = 0xC7;
        X68000Bus bus = CreateBus(cgRom: cgrom);
        bus.WriteByte(0xE8E00D, 0x31, M68kFunctionCode.SupervisorData); // System Port #7: unlock SRAM writes.
        bus.WriteWordBigEndian(0xED0000, 0x1234, M68kFunctionCode.SupervisorData);
        Assert.Equal(0xC7, bus.ReadByte(0xFBFFFF, M68kFunctionCode.SupervisorProgram));
        Assert.Equal(0x1234, bus.ReadWordBigEndian(0xED0000, M68kFunctionCode.SupervisorData));
        bus.WriteByte(0xE20000, 0x80, M68kFunctionCode.SupervisorData);
        bus.WriteWordBigEndian(0xE82200, 0x07C0, M68kFunctionCode.SupervisorData);
        X68000BusSnapshot snapshot = bus.Capture();
        _ = bus.ReadByte(0xFF0000, M68kFunctionCode.SupervisorProgram);
        bus.WriteByte(0xED0000, 0, M68kFunctionCode.SupervisorData);
        bus.Restore(snapshot);
        Assert.True(bus.IplOverlayEnabled);
        Assert.Equal(0x1234, bus.ReadWordBigEndian(0xED0000, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x80, bus.Tvram[0x20000]);
        Assert.Equal(0x07C0, bus.TextPalette[0]);
    }

    [Fact]
    public void OddWordAccessRaisesConsumableBusError()
    {
        X68000Bus bus = CreateBus();
        _ = bus.ReadWordBigEndian(1, M68kFunctionCode.SupervisorData);
        Assert.True(bus.ConsumeBusError());
        Assert.False(bus.ConsumeBusError());
    }

    [Fact]
    public void PpiReadsActiveLowJoystickOnOddPortsAndHonorsDirectionBits()
    {
        X68000Bus bus = CreateBus();
        bus.SetJoystick(0, up: true, down: false, left: true, right: false, fire: true);
        Assert.Equal(0xFF, bus.ReadByte(0xE9A000, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xDA, bus.ReadByte(0xE9A001, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xFF, bus.ReadByte(0xE9A003, M68kFunctionCode.SupervisorData));

        bus.WriteByte(0xE9A007, 0x82, M68kFunctionCode.SupervisorData);
        Assert.Equal(0xFF, bus.ReadByte(0xE9A001, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x0B, bus.ReadByte(0xE9A005, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void PpiAliasesOnLowThreeBitsAndRestoresJoystickState()
    {
        X68000Bus bus = CreateBus();
        bus.SetJoystick(1, up: false, down: true, left: false, right: true, fire: false);
        X68000BusSnapshot snapshot = bus.Capture();
        Assert.Equal(0xF5, bus.ReadByte(0xE9A103, M68kFunctionCode.SupervisorData));
        bus.Reset();
        Assert.Equal(0xFF, bus.ReadByte(0xE9A103, M68kFunctionCode.SupervisorData));
        bus.Restore(snapshot);
        Assert.Equal(0xF5, bus.ReadByte(0xE9B003, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void OpmMapsAddressAndDataPortsAdvancesSamplesAndRestoresState()
    {
        X68000Bus bus = CreateBus();
        bus.WriteByte(0xE90001, 0x28, M68kFunctionCode.SupervisorData); // Channel 0 key code
        bus.WriteByte(0xE90003, 0x49, M68kFunctionCode.SupervisorData); // A4
        bus.WriteByte(0xE90001, 0x20, M68kFunctionCode.SupervisorData); // Channel 0 stereo and algorithm
        bus.WriteByte(0xE90003, 0xC7, M68kFunctionCode.SupervisorData);
        for (byte op = 0; op < 4; op++)
        {
            bus.WriteByte(0xE90001, (byte)(0x80 + op * 8), M68kFunctionCode.SupervisorData);
            bus.WriteByte(0xE90003, 0x1F, M68kFunctionCode.SupervisorData);
        }
        bus.WriteByte(0xE90001, 0x08, M68kFunctionCode.SupervisorData);
        bus.WriteByte(0xE90003, 0x78, M68kFunctionCode.SupervisorData); // Key on channel 0
        bus.Advance(10_000_000);

        short[] samples = new short[8];
        Assert.Equal(8, bus.Opm.ReadSamples(samples));
        Assert.Contains(samples, sample => sample != 0);

        X68000BusSnapshot snapshot = bus.Capture();
        short[] expected = new short[16];
        bus.Advance(10_000);
        Assert.Equal(16, bus.Opm.ReadSamples(expected));
        X68000Bus restored = CreateBus();
        restored.Restore(snapshot);
        restored.Advance(10_000);
        short[] actual = new short[16];
        Assert.Equal(16, restored.Opm.ReadSamples(actual));
        Assert.Equal(expected, actual);

        bus.Reset();
        Assert.Equal(0, bus.Opm.ReadSamples(actual));
    }

    [Fact]
    public void RtcMapsOddLaneAliasesRegistersAndAdvancesOnlyWhenEnabled()
    {
        X68000Bus bus = CreateBus();
        Assert.Equal(0xFF, bus.ReadByte(0xE8A000, M68kFunctionCode.SupervisorData));
        Assert.Equal(0, bus.ReadByte(0xE8A001, M68kFunctionCode.SupervisorData)); // seconds ones
        Assert.Equal(2, bus.ReadByte(0xE8A00D, M68kFunctionCode.SupervisorData)); // Tuesday, Sunday = 0
        Assert.Equal(0, bus.ReadByte(0xE8A101, M68kFunctionCode.SupervisorData)); // alias every 0x20

        bus.Advance(10_000_000);
        Assert.Equal(1, bus.ReadByte(0xE8A001, M68kFunctionCode.SupervisorData));
        bus.WriteByte(0xE8A01B, 0, M68kFunctionCode.SupervisorData); // stop clock
        bus.Advance(20_000_000);
        Assert.Equal(1, bus.ReadByte(0xE8A001, M68kFunctionCode.SupervisorData));
        bus.WriteByte(0xE8A01B, 0x08, M68kFunctionCode.SupervisorData); // start clock, bank 0
        bus.Advance(10_000_000);
        Assert.Equal(2, bus.ReadByte(0xE8A001, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x08, bus.ReadByte(0xE8A01B, M68kFunctionCode.SupervisorData) & 0x08);
    }

    [Fact]
    public void RtcBanksExposeBcdTimeAndRestoreClockPhase()
    {
        X68000Bus bus = CreateBus();
        bus.WriteByte(0xE8A01B, 0x08, M68kFunctionCode.SupervisorData);
        bus.Advance(10_000_000 * 59L);
        Assert.Equal(9, bus.ReadByte(0xE8A001, M68kFunctionCode.SupervisorData));
        Assert.Equal(5, bus.ReadByte(0xE8A003, M68kFunctionCode.SupervisorData));

        bus.WriteByte(0xE8A01B, 0x09, M68kFunctionCode.SupervisorData); // select bank 1 while running
        Assert.Equal(1, bus.ReadByte(0xE8A015, M68kFunctionCode.SupervisorData)); // 24-hour mode
        bus.WriteByte(0xE8A015, 0x00, M68kFunctionCode.SupervisorData); // select 12-hour mode
        Assert.Equal(0, bus.ReadByte(0xE8A015, M68kFunctionCode.SupervisorData));
        bus.WriteByte(0xE8A015, 0x01, M68kFunctionCode.SupervisorData); // restore 24-hour mode
        Assert.Equal(1, bus.ReadByte(0xE8A015, M68kFunctionCode.SupervisorData));

        bus.Advance(5_000_000);
        X68000BusSnapshot snapshot = bus.Capture();
        bus.Advance(5_000_000);
        X68000Bus restored = CreateBus();
        restored.Restore(snapshot);
        Assert.Equal(0, restored.ReadByte(0xE8A001, M68kFunctionCode.SupervisorData)); // bank 1 seconds are alarm registers
        restored.WriteByte(0xE8A01B, 0x08, M68kFunctionCode.SupervisorData);
        Assert.Equal(9, restored.ReadByte(0xE8A001, M68kFunctionCode.SupervisorData));
        restored.Advance(5_000_000);
        Assert.Equal(0, restored.ReadByte(0xE8A001, M68kFunctionCode.SupervisorData));
        Assert.Equal(1, restored.ReadByte(0xE8A005, M68kFunctionCode.SupervisorData)); // minute ones
    }

    [Fact]
    public void RtcUsesBcdCalendarAndLeapDayAdvancesWeekday()
    {
        X68000Bus bus = CreateBus();
        Assert.Equal(1, bus.ReadByte(0xE8A00F, M68kFunctionCode.SupervisorData)); // day ones
        Assert.Equal(0, bus.ReadByte(0xE8A011, M68kFunctionCode.SupervisorData)); // day tens
        Assert.Equal(1, bus.ReadByte(0xE8A013, M68kFunctionCode.SupervisorData)); // month ones
        Assert.Equal(0, bus.ReadByte(0xE8A017, M68kFunctionCode.SupervisorData)); // year ones
        Assert.Equal(0, bus.ReadByte(0xE8A019, M68kFunctionCode.SupervisorData)); // year tens from 1980 epoch

        bus.WriteByte(0xE8A017, 4, M68kFunctionCode.SupervisorData); // 1984
        bus.WriteByte(0xE8A01B, 0x09, M68kFunctionCode.SupervisorData); // bank 1
        Assert.Equal(0, bus.ReadByte(0xE8A017, M68kFunctionCode.SupervisorData)); // leap-year phase for 1984
        bus.WriteByte(0xE8A01B, 0x08, M68kFunctionCode.SupervisorData); // bank 0
        bus.WriteByte(0xE8A013, 2, M68kFunctionCode.SupervisorData); // February
        bus.WriteByte(0xE8A00F, 8, M68kFunctionCode.SupervisorData); // 28th
        bus.WriteByte(0xE8A011, 2, M68kFunctionCode.SupervisorData);
        bus.Advance(864_000_000_000);

        Assert.Equal(9, bus.ReadByte(0xE8A00F, M68kFunctionCode.SupervisorData));
        Assert.Equal(2, bus.ReadByte(0xE8A011, M68kFunctionCode.SupervisorData));
        Assert.Equal(3, bus.ReadByte(0xE8A00D, M68kFunctionCode.SupervisorData)); // Wednesday
    }

    [Fact]
    public void SccChannelAUsesOddCommandDataPortsAndIsSeparateFromMouseChannelB()
    {
        X68000Bus bus = CreateBus();
        List<(int Channel, byte Value)> transmitted = [];
        bus.Scc.Transmitted += (channel, value) => transmitted.Add((channel, value));

        WriteSccRegister(bus, 0xE98005, 0x05, 0x08); // Channel A WR5: transmitter enabled.
        bus.WriteByte(0xE98007, 0x41, M68kFunctionCode.SupervisorData);
        Assert.Equal([(0, (byte)0x41)], transmitted);

        WriteSccRegister(bus, 0xE98005, 0x03, 0x01); // Channel A WR3: receiver enabled.
        bus.Scc.Receive(0, 0x42);
        Assert.Equal(0xFF, bus.ReadByte(0xE98006, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x42, bus.ReadByte(0xE98007, M68kFunctionCode.SupervisorData));

        WriteSccRegister(bus, 0xE99FF9, 0x05, 0x08); // Aliased channel B still uses its own registers.
        bus.WriteByte(0xE99FFB, 0x43, M68kFunctionCode.SupervisorData);
        Assert.Equal((1, (byte)0x43), transmitted[1]);
    }

    [Fact]
    public void CrtcProvidesSixteenBitRegistersOnEvenWordAddressesAndResetsThem()
    {
        X68000Bus bus = CreateBus();
        bus.WriteWordBigEndian(0xE80000, 0x1234, M68kFunctionCode.SupervisorData);
        bus.WriteWordBigEndian(0xE8002E, 0xABCD, M68kFunctionCode.SupervisorData);
        for (int register = 1; register < 23; register++)
            bus.WriteWordBigEndian(0xE80000 + (uint)(register * 2), (ushort)(0x5000 + register), M68kFunctionCode.SupervisorData);

        Assert.Equal(0x1234, bus.ReadWordBigEndian(0xE80000, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xABCD, bus.ReadWordBigEndian(0xE8002E, M68kFunctionCode.SupervisorData));
        for (int register = 1; register < 23; register++)
        {
            int expected = register switch
            {
                9 => 0,
                >= 10 and <= 13 => (0x5000 + register) & 0x03FF,
                >= 14 and <= 19 => (0x5000 + register) & 0x01FF,
                _ => 0x5000 + register
            };
            Assert.Equal(expected, bus.ReadWordBigEndian(0xE80000 + (uint)(register * 2), M68kFunctionCode.SupervisorData));
        }
        Assert.Equal(0x12, bus.ReadByte(0xE80000, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x34, bus.ReadByte(0xE80001, M68kFunctionCode.SupervisorData));

        X68000BusSnapshot snapshot = bus.Capture();
        bus.Reset();
        Assert.Equal(137, bus.ReadWordBigEndian(0xE80000, M68kFunctionCode.SupervisorData));

        X68000Bus restored = CreateBus();
        restored.Restore(snapshot);
        Assert.Equal(0xABCD, restored.ReadWordBigEndian(0xE8002E, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void RestoreAcceptsSnapshotsWrittenBeforeCrtcStateWasAdded()
    {
        X68000Bus bus = CreateBus();
        bus.WriteWordBigEndian(0xE80000, 0x1234, M68kFunctionCode.SupervisorData);
        JsonObject legacyJson = JsonNode.Parse(JsonSerializer.Serialize(bus.Capture()))!.AsObject();
        legacyJson.Remove(nameof(X68000BusSnapshot.CrtcRegisters));
        X68000BusSnapshot legacySnapshot = legacyJson.Deserialize<X68000BusSnapshot>()!;

        X68000Bus restored = CreateBus();
        restored.Restore(legacySnapshot);

        Assert.Equal(137, restored.ReadWordBigEndian(0xE80000, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void RestoreAcceptsSnapshotsWrittenBeforeRtcStateWasAdded()
    {
        X68000Bus bus = CreateBus();
        bus.WriteByte(0xE8A001, 4, M68kFunctionCode.SupervisorData);
        JsonObject oldSnapshotJson = JsonNode.Parse(JsonSerializer.Serialize(bus.Capture()))!.AsObject();
        oldSnapshotJson.Remove(nameof(X68000BusSnapshot.Rtc));
        X68000BusSnapshot oldSnapshot = oldSnapshotJson.Deserialize<X68000BusSnapshot>()!;

        X68000Bus restored = CreateBus();
        restored.Restore(oldSnapshot);

        Assert.Equal(0, restored.ReadByte(0xE8A001, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void MfpIsMappedOnOddLaneAndTimerBInterruptUsesLevelSixAutoVector()
    {
        X68000Bus bus = CreateBus();
        bus.WriteByte(X68000Bus.MfpBase + 0x17, 0x50, M68kFunctionCode.SupervisorData); // VR
        Assert.Equal(0x50, bus.ReadByte(X68000Bus.MfpBase + 0x17, M68kFunctionCode.SupervisorData));
        Assert.Equal(0xFF, bus.ReadByte(X68000Bus.MfpBase + 0x16, M68kFunctionCode.SupervisorData));

        bus.WriteByte(X68000Bus.MfpBase + 0x07, 0x01, M68kFunctionCode.SupervisorData); // IERA: Timer B (channel 8)
        bus.WriteByte(X68000Bus.MfpBase + 0x1B, 0x01, M68kFunctionCode.SupervisorData); // TBC: /4
        bus.WriteByte(X68000Bus.MfpBase + 0x13, 0x01, M68kFunctionCode.SupervisorData); // IMRA: Timer B (channel 8)
        bus.WriteByte(X68000Bus.MfpBase + 0x21, 0x01, M68kFunctionCode.SupervisorData); // TBDR reload = 1
        bus.Advance(100);

        Assert.Equal(6, bus.InterruptLevel);
        Assert.Equal(0x58, bus.AcknowledgeInterrupt(6));
        Assert.Equal(0, bus.InterruptLevel);
    }

    [Fact]
    public void KeyboardTextUsesMakeBreakAt2400BaudAndWaitsForUdrRead()
    {
        X68000Bus bus = CreateBus();
        bus.WriteByte(X68000Bus.MfpBase + 0x2B, 0x01, M68kFunctionCode.SupervisorData); // RSR: receiver enabled.
        bus.WriteByte(X68000Bus.MfpBase + 0x07, 0x10, M68kFunctionCode.SupervisorData); // IERA: receive full (channel 12).
        bus.WriteByte(X68000Bus.MfpBase + 0x13, 0x10, M68kFunctionCode.SupervisorData); // IMRA: receive full (channel 12).
        EnableKeyboard(bus);
        Assert.True(bus.TypeText("a"));
        bus.Advance(100_000);
        Assert.False(bus.Mfp.ReceiveBufferFull); // KEY CTRL defaults disabled.
        bus.WriteByte(0xE8E007, 0x08, M68kFunctionCode.SupervisorData);
        bus.Advance(41_666);
        Assert.False(bus.Mfp.ReceiveBufferFull);
        bus.Advance(1);
        Assert.True(bus.Mfp.ReceiveBufferFull);
        Assert.Equal(6, bus.InterruptLevel);
        Assert.Equal(0x1E, bus.ReadByte(X68000Bus.MfpBase + 0x2F, M68kFunctionCode.SupervisorData));
        bus.Advance(41_666);
        Assert.False(bus.Mfp.ReceiveBufferFull);
        bus.Advance(1);
        Assert.True(bus.Mfp.ReceiveBufferFull);
        Assert.Equal(0x9E, bus.ReadByte(X68000Bus.MfpBase + 0x2F, M68kFunctionCode.SupervisorData));
    }

    private static void EnableKeyboard(X68000Bus bus)
    {
        bus.Mfp.Write(0x10, 2); // X68000 USART is clocked by Timer B.
        bus.Mfp.Write(0x0D, 1);
        bus.Mfp.Write(0x14, 0x88);
        bus.Mfp.Write(0x16, 0x01);
        bus.Mfp.Write(0x17, 0x49);
        bus.Advance(100_000);
    }

    private static void WriteSccRegister(X68000Bus bus, uint controlAddress, byte register, byte value)
    {
        bus.WriteByte(controlAddress, register, M68kFunctionCode.SupervisorData);
        bus.WriteByte(controlAddress, value, M68kFunctionCode.SupervisorData);
    }

    [Fact]
    public void KeyboardTextRejectsUnsupportedInputAtomically()
    {
        X68000Bus bus = CreateBus();
        Assert.False(bus.TypeText("ok€"));
        bus.WriteByte(X68000Bus.MfpBase + 0x2B, 0x01, M68kFunctionCode.SupervisorData);
        bus.WriteByte(0xE8E007, 0x08, M68kFunctionCode.SupervisorData);
        bus.Advance(1_000_000);
        Assert.False(bus.Mfp.ReceiveBufferFull);
    }

    [Fact]
    public void KeyboardTextUsesMatrixCodesForShiftAndBackspace()
    {
        X68000Bus bus = CreateBus();
        bus.WriteByte(X68000Bus.MfpBase + 0x2B, 0x01, M68kFunctionCode.SupervisorData);
        EnableKeyboard(bus);
        bus.WriteByte(0xE8E007, 0x08, M68kFunctionCode.SupervisorData);
        Assert.True(bus.TypeText("A\b"));
        byte[] expected = [0x70, 0x1E, 0x9E, 0xF0, 0x07, 0x87];
        foreach (byte value in expected)
        {
            bus.Advance(41_667);
            Assert.True(bus.Mfp.ReceiveBufferFull);
            Assert.Equal(value, bus.ReadByte(X68000Bus.MfpBase + 0x2F, M68kFunctionCode.SupervisorData));
        }
    }

    [Fact]
    public void GpipEdgeAndMfpSnapshotRestoreInterruptState()
    {
        X68000Bus bus = CreateBus();
        bus.WriteByte(X68000Bus.MfpBase + 0x07, 0x80, M68kFunctionCode.SupervisorData); // IERA: GPIP7 (channel 15)
        bus.WriteByte(X68000Bus.MfpBase + 0x13, 0x80, M68kFunctionCode.SupervisorData); // IMRA: GPIP7 (channel 15)
        bus.Mfp.GpipInput = 0x7F; // Falling edge on GPIP7 (H-SYNC input).
        bus.Advance(1);

        X68000BusSnapshot snapshot = bus.Capture();
        X68000Bus restored = CreateBus();
        restored.Restore(snapshot);

        Assert.Equal(6, restored.InterruptLevel);
        Assert.Equal(0x4F, restored.AcknowledgeInterrupt(6));
    }

    [Fact]
    public void SccChannelBIsMappedToOddControlAndDataLanes()
    {
        X68000Bus bus = CreateBus();
        bus.WriteByte(X68000Bus.SccBase + 1, 0x09, M68kFunctionCode.SupervisorData); // WR9 pointer
        bus.WriteByte(X68000Bus.SccBase + 1, 0x08, M68kFunctionCode.SupervisorData); // Master interrupt enable
        bus.WriteByte(X68000Bus.SccBase + 1, 0x01, M68kFunctionCode.SupervisorData); // WR1 pointer
        bus.WriteByte(X68000Bus.SccBase + 1, 0x10, M68kFunctionCode.SupervisorData); // RX interrupt, all characters
        bus.WriteByte(X68000Bus.SccBase + 1, 0x03, M68kFunctionCode.SupervisorData); // WR3 pointer
        bus.WriteByte(X68000Bus.SccBase + 1, 0x01, M68kFunctionCode.SupervisorData); // Receiver enable
        bus.Scc.Receive(1, 0x5A);

        Assert.Equal(0xFF, bus.ReadByte(X68000Bus.SccBase + 2, M68kFunctionCode.SupervisorData)); // even lane unmapped
        Assert.Equal(0x5A, bus.ReadByte(X68000Bus.SccBase + 3, M68kFunctionCode.SupervisorData));
        Assert.Equal(0, bus.Scc.ReadData(0)); // Channel A is separate.
    }

    [Fact]
    public void SccInterruptUsesLevelFiveAutovectorAndSnapshotRestore()
    {
        X68000Bus bus = CreateBus();
        bus.WriteByte(X68000Bus.SccBase + 1, 0x09, M68kFunctionCode.SupervisorData);
        bus.WriteByte(X68000Bus.SccBase + 1, 0x08, M68kFunctionCode.SupervisorData); // MIE
        bus.WriteByte(X68000Bus.SccBase + 1, 0x01, M68kFunctionCode.SupervisorData);
        bus.WriteByte(X68000Bus.SccBase + 1, 0x10, M68kFunctionCode.SupervisorData); // RX interrupt
        bus.WriteByte(X68000Bus.SccBase + 1, 0x03, M68kFunctionCode.SupervisorData);
        bus.WriteByte(X68000Bus.SccBase + 1, 0x01, M68kFunctionCode.SupervisorData); // RX enable
        bus.Scc.Receive(1, 0x41);

        X68000BusSnapshot snapshot = bus.Capture();
        X68000Bus restored = CreateBus();
        restored.Restore(snapshot);

        Assert.Equal(5, restored.InterruptLevel);
        Assert.Equal(0x1D, restored.AcknowledgeInterrupt(5));
        Assert.Equal(0x41, restored.ReadByte(X68000Bus.SccBase + 3, M68kFunctionCode.SupervisorData));
        Assert.Equal(0, restored.InterruptLevel);
    }

    [Fact]
    public void ResetClearsSccAndKeepsMfpAtHigherInterruptLevel()
    {
        X68000Bus bus = CreateBus();
        bus.WriteByte(X68000Bus.MfpBase + 0x17, 0x50, M68kFunctionCode.SupervisorData); // VR
        bus.WriteByte(X68000Bus.MfpBase + 0x07, 0x01, M68kFunctionCode.SupervisorData); // IERA: Timer B (channel 8)
        bus.WriteByte(X68000Bus.MfpBase + 0x1B, 0x01, M68kFunctionCode.SupervisorData); // TBC: /4
        bus.WriteByte(X68000Bus.MfpBase + 0x13, 0x01, M68kFunctionCode.SupervisorData); // IMRA: Timer B (channel 8)
        bus.WriteByte(X68000Bus.MfpBase + 0x21, 0x01, M68kFunctionCode.SupervisorData);
        bus.Scc.WriteControl(1, 0x09); bus.Scc.WriteControl(1, 0x08);
        bus.Scc.WriteControl(1, 0x01); bus.Scc.WriteControl(1, 0x10);
        bus.Scc.WriteControl(1, 0x03); bus.Scc.WriteControl(1, 0x01);
        bus.Scc.Receive(1, 0x42);
        bus.Advance(100);
        Assert.Equal(6, bus.InterruptLevel);
        Assert.Equal(0x58, bus.AcknowledgeInterrupt(6));
        Assert.Equal(5, bus.InterruptLevel);
        bus.Reset();

        Assert.False(bus.Scc.Irq);
        Assert.Equal(0, bus.InterruptLevel);
        Assert.Equal(0, bus.Scc.ReadData(1));
    }

    [Fact]
    public void SramRequiresExactSystemPortUnlockAndResetProtectsItAgain()
    {
        X68000Bus bus = CreateBus();
        bus.WriteByte(X68000Bus.SramBase, 0xA1, M68kFunctionCode.SupervisorData);
        Assert.Equal(0, bus.ReadByte(X68000Bus.SramBase, M68kFunctionCode.SupervisorData));

        bus.WriteByte(0xE8E00D, 0x30, M68kFunctionCode.SupervisorData);
        bus.WriteByte(X68000Bus.SramBase, 0xA2, M68kFunctionCode.SupervisorData);
        Assert.Equal(0, bus.ReadByte(X68000Bus.SramBase, M68kFunctionCode.SupervisorData));

        bus.WriteByte(0xE8E00C, 0x31, M68kFunctionCode.SupervisorData); // Even lane does not reach Port #7.
        bus.WriteByte(X68000Bus.SramBase, 0xA2, M68kFunctionCode.SupervisorData);
        Assert.Equal(0, bus.ReadByte(X68000Bus.SramBase, M68kFunctionCode.SupervisorData));

        bus.WriteWordBigEndian(0xE8E00C, 0x0031, M68kFunctionCode.SupervisorData); // Low byte lane is Port #7.
        bus.WriteByte(X68000Bus.SramBase, 0xA3, M68kFunctionCode.SupervisorData);
        Assert.Equal(0xA3, bus.ReadByte(X68000Bus.SramBase, M68kFunctionCode.SupervisorData));

        bus.WriteByte(0xE8E00D, 0, M68kFunctionCode.SupervisorData);
        bus.WriteByte(X68000Bus.SramBase, 0xA4, M68kFunctionCode.SupervisorData);
        Assert.Equal(0xA3, bus.ReadByte(X68000Bus.SramBase, M68kFunctionCode.SupervisorData));

        bus.Reset();
        bus.WriteByte(X68000Bus.SramBase, 0xA5, M68kFunctionCode.SupervisorData);
        Assert.Equal(0xA3, bus.ReadByte(X68000Bus.SramBase, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void SramWritePermissionIsSavedAndOldSnapshotsDefaultToProtected()
    {
        X68000Bus bus = CreateBus();
        bus.WriteByte(0xE8E00D, 0x31, M68kFunctionCode.SupervisorData);
        X68000BusSnapshot snapshot = bus.Capture();
        X68000Bus restored = CreateBus();
        restored.Restore(snapshot);
        restored.WriteByte(X68000Bus.SramBase, 0xB1, M68kFunctionCode.SupervisorData);
        Assert.Equal(0xB1, restored.ReadByte(X68000Bus.SramBase, M68kFunctionCode.SupervisorData));

        JsonObject oldSnapshotJson = JsonNode.Parse(JsonSerializer.Serialize(snapshot))!.AsObject();
        oldSnapshotJson.Remove(nameof(X68000BusSnapshot.SramWriteEnabled));
        X68000BusSnapshot oldSnapshot = oldSnapshotJson.Deserialize<X68000BusSnapshot>()!;
        restored.Restore(oldSnapshot);
        restored.WriteByte(X68000Bus.SramBase + 1, 0xB2, M68kFunctionCode.SupervisorData);
        Assert.Equal(0, restored.ReadByte(X68000Bus.SramBase + 1, M68kFunctionCode.SupervisorData));
    }

    private static X68000Bus CreateBus(byte[]? ipl = null, byte[]? cgRom = null) =>
        new(X68000Profile.All[0], ipl ?? new byte[X68000Profile.IplRomBytes], cgRom ?? new byte[X68000Profile.CgRomBytes]);
}

