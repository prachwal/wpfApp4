using WpfApp4.Emu.Devices.Via6522;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.Macintosh;

namespace WpfApp4.Emu.Machines.Macintosh.Tests;

public sealed class MacintoshHardwareTests
{
    private static Via6522 CreateVia() => new();

    private static MacintoshMachine CreateNopMachine()
    {
        byte[] rom = new byte[64 * 1024];
        Array.Fill(rom, (byte)0x4E);
        for (int i = 0; i < rom.Length; i += 2) rom[i + 1] = 0x71;
        rom[3] = 0x80;
        rom[7] = 0x20;
        return MacintoshMachine.Create(MacintoshProfile.All[0], rom);
    }

    private static void ViaWrite(MacintoshMachine machine, int register, byte value)
        => machine.Bus.Write(MacintoshBus.ViaBase + (uint)(register * 0x200), value);

    private static void KeyboardCommand(MacintoshMachine machine, byte command, long responseDelayCycles = 0)
    {
        ViaWrite(machine, 11, 0x1C); // SR shift-out, external CB1 clock.
        ViaWrite(machine, 10, command);
        machine.Machine.Idle((int)(MacintoshProfile.CpuClockHz * 400L * 8 / 1_000_000));
        ViaWrite(machine, 11, 0x0C); // SR shift-in, external CB1 clock.
        if (responseDelayCycles > 0) machine.Machine.Idle((int)responseDelayCycles);
        machine.Machine.Idle((int)(MacintoshProfile.CpuClockHz * 330L * 8 / 1_000_000));
    }

    private static void SendRtcByte(MacintoshMachine machine, byte value)
    {
        for (int bit = 7; bit >= 0; bit--)
        {
            ViaWrite(machine, 0, (byte)((value >> bit) & 1));
            ViaWrite(machine, 0, (byte)(0x02 | ((value >> bit) & 1)));
            ViaWrite(machine, 0, (byte)((value >> bit) & 1));
        }
    }

    private static void BeginRtcWrite(MacintoshMachine machine, byte command, byte value)
    {
        ViaWrite(machine, 2, 0x07);
        ViaWrite(machine, 0, 0x00);
        SendRtcByte(machine, command);
        SendRtcByte(machine, value);
        ViaWrite(machine, 0, 0x04);
    }

    private static byte ReadRtcByte(MacintoshMachine machine, byte command)
    {
        ViaWrite(machine, 2, 0x07);
        ViaWrite(machine, 0, 0x00);
        SendRtcByte(machine, command);
        ViaWrite(machine, 2, 0x06);
        ViaWrite(machine, 0, 0x00);
        byte result = 0;
        for (int bit = 7; bit >= 0; bit--)
        {
            result |= (byte)((machine.Via.Read(0) & 1) << bit);
            if (bit != 0)
            {
                ViaWrite(machine, 0, 0x02);
                ViaWrite(machine, 0, 0x00);
            }
        }
        ViaWrite(machine, 0, 0x04);
        return result;
    }

    private static void WriteExtendedRtcPram(MacintoshMachine machine, int address, byte value)
    {
        ViaWrite(machine, 2, 0x07);
        ViaWrite(machine, 0, 0x00);
        SendRtcByte(machine, (byte)(0x38 | ((address >> 5) & 7)));
        SendRtcByte(machine, (byte)((address & 0x1F) << 2));
        SendRtcByte(machine, value);
        ViaWrite(machine, 0, 0x04);
    }

    private static byte ReadExtendedRtcPram(MacintoshMachine machine, int address)
    {
        ViaWrite(machine, 2, 0x07);
        ViaWrite(machine, 0, 0x00);
        SendRtcByte(machine, (byte)(0xB8 | ((address >> 5) & 7)));
        SendRtcByte(machine, (byte)((address & 0x1F) << 2));
        ViaWrite(machine, 2, 0x06);
        ViaWrite(machine, 0, 0x00);
        byte result = 0;
        for (int bit = 7; bit >= 0; bit--)
        {
            result |= (byte)((machine.Via.Read(0) & 1) << bit);
            if (bit != 0)
            {
                ViaWrite(machine, 0, 0x02);
                ViaWrite(machine, 0, 0x00);
            }
        }
        ViaWrite(machine, 0, 0x04);
        return result;
    }

    /// <summary>The way the Macintosh ROM clocks a byte: the next data bit is put on the line while the clock is still high, and the chip takes the bit at the rising edge.</summary>
    private static void SendRtcByteLikeTheRom(MacintoshMachine machine, byte value)
    {
        for (int bit = 7; bit >= 0; bit--)
        {
            byte now = (byte)((value >> bit) & 1), next = bit > 0 ? (byte)((value >> (bit - 1)) & 1) : (byte)0;
            ViaWrite(machine, 0, now);
            ViaWrite(machine, 0, (byte)(0x02 | now));
            ViaWrite(machine, 0, (byte)(0x02 | next)); // data changes before the clock falls
            ViaWrite(machine, 0, next);
        }
    }

    [Fact]
    public void RtcTakesTheDataBitAtTheRisingClockEdgeAsTheRomClocksIt()
    {
        MacintoshMachine machine = CreateNopMachine();
        foreach ((byte command, byte value) in new (byte, byte)[] { (0x35, 0x55), (0x49, 0xA6), (0x35, 0xD5) })
        {
            ViaWrite(machine, 2, 0x07);
            ViaWrite(machine, 0, 0x00);
            SendRtcByteLikeTheRom(machine, command);
            SendRtcByteLikeTheRom(machine, value);
            ViaWrite(machine, 0, 0x04);
        }
        Assert.Equal(0xA6, ReadRtcByte(machine, 0xC9)); // PRAM address 2 was written although every data bit changed before the clock fell
    }

    [Fact]
    public void RtcSecondsAreAlsoReadableThroughTheSecondRegisterSetTheRomComparesWithTheFirst()
    {
        MacintoshMachine machine = CreateNopMachine();
        machine.Rtc.SetSeconds(0x12345678);
        foreach ((byte alternate, byte first) in new (byte, byte)[] { (0x91, 0x81), (0x95, 0x85), (0x99, 0x89), (0x9D, 0x8D) })
            Assert.Equal(ReadRtcByte(machine, first), ReadRtcByte(machine, alternate));
        Assert.Equal(0x12, ReadRtcByte(machine, 0x9D));
        Assert.Equal(0x78, ReadRtcByte(machine, 0x91));
    }

    [Fact]
    public void RtcPramRequiresWriteUnlockAndUsesCorrectAddressPattern()
    {
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All[0], new byte[64 * 1024]);
        BeginRtcWrite(machine, 0x35, 0x55);
        BeginRtcWrite(machine, 0x49, 0xA6); // PRAM address 2: 01aaaa01
        Assert.Equal(0xA6, ReadRtcByte(machine, 0xC9));
        Assert.Equal(0x40, machine.Via.PortBInput & 0x40); // RTC must not disturb raster PB6.
        BeginRtcWrite(machine, 0x2D, 0x39);
        Assert.Equal(0x39, ReadRtcByte(machine, 0xAD));
        BeginRtcWrite(machine, 0x35, 0xD5);
        BeginRtcWrite(machine, 0x49, 0x5A);
        Assert.Equal(0xA6, ReadRtcByte(machine, 0xC9));
    }

    [Theory]
    [InlineData(0x14, 0x7B)]
    [InlineData(0x16, 0x09)]
    [InlineData(0x36, 0x7D)]
    public void KeyboardRespondsToInstantModelAndTestThroughViaShiftRegister(byte command, byte response)
    {
        // The keyboard sends its reply MSB first and the VIA shifts left with CB2 entering at bit 0, so SR holds the byte as sent
        // (VICE viacore.c `SR << 1 | cb2_in`, MAME 6522via.cpp shift_in); $7B is the keyboard's 'null' reply the Mac ROM looks for.
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All[0], new byte[64 * 1024]);
        KeyboardCommand(machine, command);
        Assert.Equal(0x04, machine.Via.Read(13) & 0x04);
        Assert.Equal(response, machine.Via.Peek(10));
    }

    [Fact]
    public void PlusKeyboardReportsM0110AModelNumber()
    {
        MacintoshMachine plus = MacintoshMachine.Create(MacintoshProfile.All[2], new byte[128 * 1024]);
        KeyboardCommand(plus, 0x16);
        Assert.Equal(0x0B, plus.Via.Peek(10));
    }

    [Fact]
    public void KeyboardInquiryReturnsQueuedDownAndUpTransitionsAndEmptyInquiryTimesOut()
    {
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All[0], new byte[64 * 1024]);
        Assert.True(machine.Keyboard.TypeText("a"));
        KeyboardCommand(machine, 0x10);
        Assert.Equal(0x01, machine.Via.Peek(10));

        KeyboardCommand(machine, 0x10);
        Assert.Equal(0x81, machine.Via.Peek(10));

        KeyboardCommand(machine, 0x10, MacintoshProfile.CpuClockHz / 4);
        Assert.Equal(0x7B, machine.Via.Peek(10));
    }

    [Fact]
    public void KeyboardTextMappingRejectsUnsupportedInputWithoutEnqueuingPartialText()
    {
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All[0], new byte[64 * 1024]);
        Assert.False(machine.Keyboard.TypeText("a🙂"));
        KeyboardCommand(machine, 0x14);
        Assert.Equal(0x7B, machine.Via.Peek(10));
    }

    [Fact]
    public void KeyboardQueueAndViaClockStateSurviveMachineSnapshotAndResetClearsQueue()
    {
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All[0], new byte[64 * 1024]);
        Assert.True(machine.Keyboard.TypeText("a"));
        MacintoshMachineSnapshot snapshot = machine.Capture();
        KeyboardCommand(machine, 0x14);
        Assert.Equal(0x01, machine.Via.Peek(10));

        machine.Restore(snapshot);
        KeyboardCommand(machine, 0x14);
        Assert.Equal(0x01, machine.Via.Peek(10));

        machine.Reset();
        KeyboardCommand(machine, 0x14);
        Assert.Equal(0x7B, machine.Via.Peek(10));
    }

    [Fact]
    public void KeyboardInFlightCommandAndCb1Cb2LinesSurviveSnapshotRestore()
    {
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All[0], new byte[64 * 1024]);
        ViaWrite(machine, 11, 0x1C);
        ViaWrite(machine, 10, 0x36);
        machine.Machine.Idle(1_000);
        MacintoshMachineSnapshot snapshot = machine.Capture();

        static byte FinishTestCommand(MacintoshMachine target)
        {
            target.Machine.Idle(24_064); // remaining seven host-command clock periods
            ViaWrite(target, 11, 0x0C);
            target.Machine.Idle(20_680); // eight keyboard response bits
            return target.Via.Peek(10);
        }

        byte expected = FinishTestCommand(machine);
        machine.Restore(snapshot);
        Assert.Equal(expected, FinishTestCommand(machine));
        Assert.Equal(0x7D, expected);
    }

    [Fact]
    public void RtcSecondsAreLittleEndianAndAdvanceAtExistingOneSecondTick()
    {
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All[0], new byte[64 * 1024]);
        BeginRtcWrite(machine, 0x35, 0x55);
        BeginRtcWrite(machine, 0x01, 0x78);
        BeginRtcWrite(machine, 0x05, 0x56);
        BeginRtcWrite(machine, 0x09, 0x34);
        BeginRtcWrite(machine, 0x0D, 0x12);
        Assert.Equal(0x12345678u, machine.Rtc.Seconds);
        Assert.Equal(0x78, ReadRtcByte(machine, 0x81));
        Assert.Equal(0x56, ReadRtcByte(machine, 0x85));
        machine.Machine.Idle(MacintoshProfile.CpuClockHz);
        Assert.Equal(0x12345679u, machine.Rtc.Seconds);
    }

    [Fact]
    public void RtcProfileCapacityAndStateSurviveResetAndSnapshotRestore()
    {
        MacintoshMachine original = MacintoshMachine.Create(MacintoshProfile.All[0], new byte[64 * 1024]);
        MacintoshMachine plus = MacintoshMachine.Create(MacintoshProfile.All[2], new byte[128 * 1024]);
        Assert.Equal(20, original.Rtc.Pram.Length);
        Assert.Equal(256, plus.Rtc.Pram.Length);
        BeginRtcWrite(original, 0x35, 0x55);
        BeginRtcWrite(original, 0x49, 0xA6);
        MacintoshMachineSnapshot snapshot = original.Capture();
        original.Machine.Idle(MacintoshProfile.CpuClockHz);
        original.Reset();
        Assert.Equal(1u, original.Rtc.Seconds);
        Assert.Equal(0xA6, ReadRtcByte(original, 0xC9));
        original.Restore(snapshot);
        Assert.Equal(0u, original.Rtc.Seconds);
        Assert.Equal(0xA6, ReadRtcByte(original, 0xC9));
    }

    [Fact]
    public void PlusRtcExtendedAddressProtocolReachesAllPramBytes()
    {
        MacintoshMachine plus = MacintoshMachine.Create(MacintoshProfile.All[2], new byte[128 * 1024]);
        WriteExtendedRtcPram(plus, 200, 0xB7);
        Assert.Equal(0xB7, ReadExtendedRtcPram(plus, 200));
    }

    [Fact]
    public void OverlayResetVectorsAndPersistentRomAliasWork()
    {
        byte[] rom = new byte[64 * 1024];
        rom[0] = 0x12; rom[1] = 0x34; rom[2] = 0x56; rom[3] = 0x78;
        MacintoshBus bus = new(rom, 128 * 1024, CreateVia());
        Assert.Equal(0x1234, bus.ReadWordBigEndian(0, WpfApp4.Emu.Abstractions.M68kFunctionCode.SupervisorData));
        Assert.Equal(0x12, bus.ReadByte(MacintoshBus.RomAlias, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData));
        bus.WriteByte(0, 0xAA, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        Assert.Equal(0x12, bus.Read(0));
        bus.WriteByte(MacintoshBus.ViaBase + 0x600, 0x10, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        bus.WriteByte(MacintoshBus.ViaBase + 0x200, 0, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        Assert.False(bus.Overlay);
        bus.WriteByte(0, 0xAA, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        Assert.Equal(0xAA, bus.Read(0));
        bus.Write(0x0002_0100, 0x5A);
        Assert.Equal(0x5A, bus.Read(0x100));
        Assert.Equal(0x12, bus.ReadByte(MacintoshBus.RomAlias, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData));
    }

    [Fact]
    public void CpuResetFetchesStackAndProgramVectorsFromOverlayRom()
    {
        byte[] rom = new byte[64 * 1024];
        rom[3] = 0x80;
        rom[6] = 0x80;
        rom[7] = 0x20;
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All[0], rom);
        Assert.True(machine.Bus.Overlay);
        Assert.Equal(0x00008020u, machine.Machine.Cpu.ProgramCounter);
        machine.Bus.SetOverlay(false);
        machine.Reset();
        Assert.Equal(0x00008020u, machine.Machine.Cpu.ProgramCounter);
        Assert.True(machine.Bus.Overlay);
    }

    [Fact]
    public void ViaOnlyRespondsOnEvenByteLane()
    {
        Via6522 via = CreateVia();
        MacintoshBus bus = new(new byte[64 * 1024], 128 * 1024, via);
        bus.Write(MacintoshBus.ViaBase + 0x200 + 1, 0x10);
        Assert.True(bus.Overlay);
        bus.Write(MacintoshBus.ViaBase + 0x600, 0x10);
        bus.Write(MacintoshBus.ViaBase + 0x200, 0x10);
        Assert.True(bus.Overlay);
        bus.Write(MacintoshBus.ViaBase + 0x200, 0);
        Assert.False(bus.Overlay);
    }

    [Fact]
    public void SccUsesMacintoshReadWriteLanesAndLevelTwoAutovector()
    {
        byte[] rom = new byte[64 * 1024];
        rom[3] = 0x80;
        rom[4] = 0x00;
        rom[5] = 0x00;
        rom[6] = 0x80;
        rom[7] = 0x20;
        rom[26 * 4 + 0] = 0x00;
        rom[26 * 4 + 1] = 0x00;
        rom[26 * 4 + 2] = 0x90;
        rom[26 * 4 + 3] = 0x00;
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All[0], rom);

        Assert.Equal(0x44, machine.Bus.ReadByte(0x009F_FFF8, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData));
        Assert.Equal(0xFF, machine.Bus.ReadByte(0x009F_FFF9, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData));
        machine.Bus.WriteByte(0x00BF_FFFC, 0xA5, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        Assert.False(machine.Scc.Irq);

        // Channel B: enable transmit interrupts and the SCC master interrupt.
        machine.Bus.WriteByte(0x00BF_FFF9, 0x01, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        machine.Bus.WriteByte(0x00BF_FFF9, 0x02, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        machine.Bus.WriteByte(0x00BF_FFF9, 0x05, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        machine.Bus.WriteByte(0x00BF_FFF9, 0x08, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        machine.Bus.WriteByte(0x00BF_FFF9, 0x09, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        machine.Bus.WriteByte(0x00BF_FFF9, 0x08, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        ((Cpu68000)machine.Machine.Cpu).SetRegister("SR", 0x2000);
        machine.Bus.WriteByte(0x00BF_FFFD, 0xA5, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        machine.Machine.Cpu.Step();
        Assert.Equal(0x0000_9000u, machine.Machine.Cpu.ProgramCounter);
    }

    [Fact]
    public void MouseEdgeMovesOnePixelAndX2Y2PolarityMatchesWhatTheSystemExpects()
    {
        MacintoshMachine machine = CreateNopMachine();
        EnableDcdInterrupt(machine, 0);
        EnableDcdInterrupt(machine, 1);

        machine.Mouse.Move(2, -2); // two pixels right and two up: one DCD edge each pixel
        machine.Mouse.Advance(8_000);
        Assert.Equal(0, machine.Via.PortBInput & 0x30); // Rising X1/Y1 with low X2/Y2 = right/up (measured with the Plus ROM and System 4.1, see MacMouse).
        Assert.True(machine.Scc.Capture().ChannelA.Dcd);
        Assert.True(machine.Scc.Capture().ChannelB.Dcd);
        Assert.True(machine.Scc.Irq);

        MacintoshMachineSnapshot pending = machine.Capture();
        machine.Restore(pending);
        machine.Mouse.Advance(8_000);
        Assert.Equal(0x30, machine.Via.PortBInput & 0x30); // Falling edges reverse quadrature phase.
        Assert.False(machine.Scc.Capture().ChannelA.Dcd);
        Assert.False(machine.Scc.Capture().ChannelB.Dcd);
        Assert.False(machine.Mouse.HasPendingMotion); // two edges, two pixels

        machine.Mouse.Move(-1, 1); // left and down
        machine.Mouse.Advance(8_000);
        Assert.Equal(0x30, machine.Via.PortBInput & 0x30); // Rising edge high = left/down.
        Assert.False(machine.Mouse.HasPendingMotion);
    }

    [Fact]
    public void MouseButtonIsActiveLowOnViaPb3AndResetReleasesIt()
    {
        MacintoshMachine machine = CreateNopMachine();
        machine.Mouse.SetButtons(true);
        Assert.Equal(0, machine.Via.PortBInput & 0x08);
        MacintoshMachineSnapshot snapshot = machine.Capture();
        machine.Mouse.SetButtons(false);
        machine.Restore(snapshot);
        Assert.Equal(0, machine.Via.PortBInput & 0x08);
        machine.Reset();
        Assert.Equal(0x08, machine.Via.PortBInput & 0x08);
    }

    private static void EnableDcdInterrupt(MacintoshMachine machine, int channel)
    {
        machine.Scc.WriteControl(channel, 9); machine.Scc.WriteControl(channel, 0x08); // MIE.
        machine.Scc.WriteControl(channel, 1); machine.Scc.WriteControl(channel, 0x01); // External/status IRQ.
        machine.Scc.WriteControl(channel, 15); machine.Scc.WriteControl(channel, 0x08); // DCD IRQ.
    }

    [Fact]
    public void SccResetClearsStateAndMachineSnapshotRestoresIt()
    {
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All[0], new byte[64 * 1024]);
        machine.Bus.WriteByte(0x00BF_FFF9, 0x01, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        machine.Bus.WriteByte(0x00BF_FFF9, 0x02, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        machine.Bus.WriteByte(0x00BF_FFF9, 0x05, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        machine.Bus.WriteByte(0x00BF_FFF9, 0x08, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        machine.Bus.WriteByte(0x00BF_FFF9, 0x09, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        machine.Bus.WriteByte(0x00BF_FFF9, 0x08, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        MacintoshMachineSnapshot snapshot = machine.Capture();

        machine.Reset();
        machine.Bus.WriteByte(0x00BF_FFFD, 0x5A, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        Assert.False(machine.Scc.Irq);

        machine.Restore(snapshot);
        machine.Bus.WriteByte(0x00BF_FFFD, 0x5A, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        Assert.True(machine.Scc.Irq);
    }

    [Fact]
    public void SccDataRegistersSelectChannelAAndBOnEvenReadLane()
    {
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All[0], new byte[64 * 1024]);
        machine.Bus.WriteByte(0x00BF_FFFB, 0x03, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        machine.Bus.WriteByte(0x00BF_FFFB, 0x01, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        machine.Bus.WriteByte(0x00BF_FFF9, 0x03, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        machine.Bus.WriteByte(0x00BF_FFF9, 0x01, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData);
        machine.Scc.Receive(0, 0xA1);
        machine.Scc.Receive(1, 0xB2);

        Assert.Equal(0xA1, machine.Bus.ReadByte(0x009F_FFFE, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData));
        Assert.Equal(0xB2, machine.Bus.ReadByte(0x009F_FFFC, WpfApp4.Emu.Abstractions.M68kFunctionCode.UserData));
    }

    [Fact]
    public void OneSecondClockRaisesViaCa2OnSelectedRisingEdge()
    {
        MacintoshMachine machine = CreateNopMachine();
        machine.Via.Write(12, 0x04); // CA2 input, rising-edge interrupt.
        machine.Via.Write(14, 0x81); // Enable CA2 interrupt.

        machine.Machine.Idle(MacintoshProfile.CpuClockHz - 4);
        Assert.False(machine.Via.Irq);
        machine.Machine.Idle(4);

        Assert.True(machine.Via.Irq);
        Assert.Equal(0x01, (byte)(machine.Via.Read(13) & 0x01));
    }

    [Fact]
    public void OneSecondClockRaisesViaCa2OnSelectedFallingEdgeAndHonorsIer()
    {
        MacintoshMachine machine = CreateNopMachine();
        machine.Via.Write(12, 0x00); // CA2 input, falling-edge interrupt.
        machine.Machine.Idle(MacintoshProfile.CpuClockHz);
        Assert.Equal(0x01, (byte)(machine.Via.Read(13) & 0x01));
        Assert.False(machine.Via.Irq);

        machine.Via.Write(13, 0x01); // Clear IFR before enabling the source.
        machine.Via.Write(14, 0x81);
        machine.Machine.Idle(MacintoshProfile.CpuClockHz);
        Assert.True(machine.Via.Irq);
    }

    [Fact]
    public void OneSecondClockRemainderIsRestoredWithMachineSnapshot()
    {
        MacintoshMachine machine = CreateNopMachine();
        machine.Via.Write(12, 0x04);
        machine.Via.Write(14, 0x81);
        machine.Machine.Idle(MacintoshProfile.CpuClockHz / 2);
        MacintoshMachineSnapshot snapshot = machine.Capture();

        Assert.Equal(MacintoshProfile.CpuClockHz / 2, snapshot.Ca2ClockRemainder);
        machine.Machine.Idle(MacintoshProfile.CpuClockHz / 2);
        Assert.True(machine.Via.Irq);

        machine.Restore(snapshot);
        Assert.False(machine.Via.Irq);
        machine.Machine.Idle(MacintoshProfile.CpuClockHz / 2);
        Assert.True(machine.Via.Irq);
    }

    [Fact]
    public void MonochromeVideoUsesMsbFirstAndAudioMuteIsPb7()
    {
        byte[] ram = new byte[128 * 1024];
        int videoStart = ram.Length - 0x5900;
        ram[videoStart] = 0xAA;
        uint[] pixels = new uint[MacVideoAudio.Width * MacVideoAudio.Height];
        MacVideoAudio video = new();
        MacVideoAudio.Render(ram, alternatePage: false, pixels);
        Assert.Equal(0xFF000000, pixels[0]);
        Assert.Equal(0xFFFFFFFF, pixels[1]);
        Assert.Equal(0xFF000000, pixels[2]);

        int audioStart = ram.Length - 0x300;
        ram[audioStart] = 255;
        ram[audioStart + 1] = 0;
        video.ExtractAudio(ram, alternatePage: false, muted: false);
        Span<short> samples = stackalloc short[MacVideoAudio.SamplesPerFrame];
        Assert.Equal(370, video.ReadSamples(samples));
        Assert.Equal(32512, samples[0]);
        Via6522 via = new();
        via.Write(2, 0x80);
        via.Write(0, 0x80);
        video.ExtractAudio(ram, alternatePage: false, muted: (via.PortBOutput & 0x80) != 0);
        Assert.Equal(370, video.ReadSamples(samples));
        Assert.All(samples.ToArray(), sample => Assert.Equal(0, sample));

        int alternateAudioStart = ram.Length - 0x5F00;
        ram[alternateAudioStart] = 0xFE;
        video.ExtractAudio(ram, alternatePage: true, muted: false);
        Assert.Equal(370, video.ReadSamples(samples));
        Assert.Equal(32256, samples[0]);
    }

    [Fact]
    public void EffectivePa3LowSelectsAlternateAudioPageAndPb7MutesIt()
    {
        // PA3 = 1 is the main sound buffer, PA3 = 0 the alternate one (MAME mac128.cpp m_main_buffer = BIT(data, 3)).
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All[0], new byte[64 * 1024]);
        int alternateAudioStart = machine.Bus.Ram.Length - 0x5F00;
        machine.Bus.Ram[alternateAudioStart] = 0xFF;
        machine.Via.Write(3, 0x0F);
        machine.Via.Write(2, 0x80); // PB7 an output, low: sound enabled (as an input the pin is pulled up and the sound is off)
        machine.Via.Write(1, 0x03);
        machine.RefreshFrame();
        Span<short> samples = stackalloc short[MacVideoAudio.SamplesPerFrame];
        Assert.Equal(370, machine.VideoAudio.ReadSamples(samples));
        Assert.Equal(13_933, samples[0]);

        machine.Via.Write(1, 0x07);
        machine.RefreshFrame();
        Assert.Equal(370, machine.VideoAudio.ReadSamples(samples));
        Assert.Equal(32_512, samples[0]);

        machine.Via.Write(1, 0x0F); // PA3 high: the main buffer (all zero), not the alternate one.
        machine.RefreshFrame();
        Assert.Equal(370, machine.VideoAudio.ReadSamples(samples));
        Assert.NotEqual(32_512, samples[0]);

        machine.Via.Write(1, 0x07);
        machine.Via.Write(2, 0x80);
        machine.Via.Write(0, 0x80);
        machine.RefreshFrame();
        Assert.Equal(370, machine.VideoAudio.ReadSamples(samples));
        Assert.All(samples.ToArray(), sample => Assert.Equal(0, sample));
    }

    [Fact]
    public void Pa6HighShowsTheMainScreenAndLowTheAlternateOne()
    {
        // PA6 = 1 is the main screen buffer, PA6 = 0 the alternate one (MAME mac128.cpp m_screen_buffer = BIT(data, 6)).
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All[0], new byte[64 * 1024]);
        machine.Bus.Ram[machine.Bus.Ram.Length - 0x5900] = 0x80; // main: first pixel black
        uint[] pixels = new uint[MacVideoAudio.Width * MacVideoAudio.Height];
        machine.RefreshFrame(); machine.CopyFrameTo(pixels);
        Assert.Equal(0xFF000000, pixels[0]); // PA6 reads high after reset
        machine.Via.Write(3, 0x40);
        machine.Via.Write(1, 0x00);
        machine.RefreshFrame(); machine.CopyFrameTo(pixels);
        Assert.Equal(0xFFFFFFFF, pixels[0]); // alternate buffer is empty
        machine.Via.Write(1, 0x40);
        machine.RefreshFrame(); machine.CopyFrameTo(pixels);
        Assert.Equal(0xFF000000, pixels[0]);
    }

    [Fact]
    public void ViaVolumeBitsScaleSamplesAcrossEightLevels()
    {
        byte[] ram = new byte[128 * 1024];
        int audioStart = ram.Length - 0x300;
        ram[audioStart] = 255;
        MacVideoAudio audio = new();
        Span<short> samples = stackalloc short[MacVideoAudio.SamplesPerFrame];

        audio.ExtractAudio(ram, alternatePage: false, muted: false, volume: 0);
        Assert.Equal(370, audio.ReadSamples(samples));
        Assert.Equal(0, samples[0]);
        audio.ExtractAudio(ram, alternatePage: false, muted: false, volume: 3);
        Assert.Equal(370, audio.ReadSamples(samples));
        Assert.Equal(13_933, samples[0]);
        audio.ExtractAudio(ram, alternatePage: false, muted: false, volume: 7);
        Assert.Equal(370, audio.ReadSamples(samples));
        Assert.Equal(32_512, samples[0]);
    }

    [Fact]
    public void MachineSnapshotRestoresRamViaOverlayAndCpu()
    {
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All[0], new byte[64 * 1024]);
        machine.Bus.SetOverlay(false);
        machine.Bus.Write(0x100, 0xA5);
        MacintoshMachineSnapshot snapshot = machine.Capture();
        machine.Bus.Write(0x100, 0x55);
        machine.Bus.SetOverlay(true);
        machine.Restore(snapshot);
        Assert.False(machine.Bus.Overlay);
        Assert.Equal(0xA5, machine.Bus.Read(0x100));
    }

    [Fact]
    public void RasterDrivesPb6AndVblankCa1ViaIrq()
    {
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All[0], new byte[64 * 1024]);
        machine.Machine.Reset();
        machine.Via.Write(14, 0x82); // enable CA1 interrupt
        machine.Machine.Idle(347);
        Assert.Equal(0, machine.Via.PortBInput & 0x40);
        machine.Machine.Idle(1);
        Assert.Equal(0x40, machine.Via.PortBInput & 0x40);
        machine.Machine.Idle(4);
        Assert.Equal(0, machine.Via.PortBInput & 0x40);
        machine.Machine.Idle(130_240); // cross a complete frame and enter vertical blank
        Assert.Equal(0x02, machine.Via.Read(13) & 0x02);
        Assert.True(machine.Via.Irq);
        machine.Via.Write(13, 0x02);
        Assert.Equal(0, machine.Via.Read(13) & 0x02);
    }

    [Fact]
    public void SnapshotRestoresRasterPhase()
    {
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All[0], new byte[64 * 1024]);
        machine.Machine.Idle(120_000);
        MacintoshMachineSnapshot snapshot = machine.Capture();
        machine.Machine.Idle(1_000);
        machine.Restore(snapshot);
        Assert.Equal(snapshot.RasterLine, machine.Capture().RasterLine);
        Assert.Equal(snapshot.RasterCycle, machine.Capture().RasterCycle);
    }
}
