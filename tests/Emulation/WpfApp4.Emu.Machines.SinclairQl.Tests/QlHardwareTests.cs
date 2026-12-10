using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Machines.SinclairQl;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.SinclairQl.Tests;

public sealed class QlHardwareTests
{
    [Fact]
    public void BusMapsReadOnlyRomAndProfileRam()
    {
        byte[] rom = new byte[SinclairQlBus.RomLength];
        rom[0] = 0x12;
        Zx8301Video video = new();
        Zx8302Peripheral io = new(video, _ => { });
        SinclairQlBus bus = new(rom, 640 * 1024, io);
        bus.Write(0, 0x34);
        bus.Write(0x20000, 0x56);
        Assert.Equal(0x12, bus.Read(0));
        Assert.Equal(0x56, bus.Read(0x20000));
        Assert.Equal(0xFF, bus.Read(0xC0000));
        Assert.Equal(0x12, bus.Read(0x100000)); // 20-bit address bus wraps
    }

    [Fact]
    public void FourColorPixelsUseEvenGreenAndOddRedPlanes()
    {
        byte[] ram = new byte[0x100000];
        uint[] pixels = new uint[512 * 256];
        ram[0x20000] = 0b0100_0000;
        ram[0x20001] = 0b1100_0000;
        new Zx8301Video().Render(ram, 0, pixels);
        Assert.Equal(0xFFFF0000u, pixels[0]); // odd red only
        Assert.Equal(0xFFFFFFFFu, pixels[1]); // even green + odd red
        Assert.Equal(0xFF000000u, pixels[2]);
    }

    [Fact]
    public void EightColorModeUsesFourTwoPixelGroupsAndSelectedBase()
    {
        byte[] ram = new byte[0x100000];
        uint[] pixels = new uint[512 * 256];
        ram[0x28000] = 0b1000_0000; // green at first group
        ram[0x28001] = 0b1000_0000; // red at first group
        ram[0x20000] = 0xFF;
        new Zx8301Video().Render(ram, 0x88, pixels);
        Assert.Equal(0xFFFFFF00u, pixels[0]);
        Assert.Equal(pixels[0], pixels[1]);
        Assert.Equal(0xFF000000u, pixels[2]);
        new Zx8301Video().Render(ram, 0x82, pixels);
        Assert.All(pixels, pixel => Assert.Equal(0xFF000000u, pixel));
    }

    [Fact]
    public void FlashPhaseAdvancesAndResetsAtTwentyFiveFrames()
    {
        Zx8301Video video = new();
        byte[] ram = new byte[0x100000];
        uint[] pixels = new uint[512 * 256];
        ram[0x20000] = 0x40; // F bit
        video.Render(ram, 0x08, pixels);
        Assert.Equal(0xFF000000u, pixels[0]);
        for (int i = 0; i < 25; i++) video.AdvanceFrame();
        video.Render(ram, 0x08, pixels);
        Assert.Equal(0xFFFFFFFFu, pixels[0]);
        video.ResetFlashPhase();
        video.Render(ram, 0x08, pixels);
        Assert.Equal(0xFF000000u, pixels[0]);
    }

    [Fact]
    public void FlashMarkDoesNotCarryAcrossRasterLines()
    {
        Zx8301Video video = new();
        byte[] ram = new byte[0x100000];
        uint[] pixels = new uint[512 * 256];
        ram[0x20000] = 0x40; // flash mark on line 0 only
        for (int i = 0; i < 25; i++) video.AdvanceFrame();
        video.Render(ram, 0x08, pixels);
        Assert.Equal(0xFFFFFFFFu, pixels[0]);
        Assert.Equal(0xFF000000u, pixels[512]);
    }

    [Fact]
    public void VsyncRetainsCycleRemainderAndStaysPendingUntilSoftwareClearsIt()
    {
        int level = 0;
        Zx8301Video video = new();
        Zx8302Peripheral io = new(video, value => level = value);
        io.Advance(150_007);
        Assert.Equal(7, io.CyclesIntoFrame);
        Assert.Equal(0x08, io.PendingInterrupts);
        Assert.Equal(2, level);
        Assert.Equal(0xFF, io.AcknowledgeInterrupt(2));
        Assert.Equal(0x08, io.Read(0x21));
        Assert.Equal(2, level);
        level = 0; // Cpu68000 consumes its latched level when it accepts the interrupt.
        io.Advance(44);
        Assert.Equal(2, level);
        io.Write(0x21, 0x08);
        Assert.Equal(0, io.Read(0x21));
        Assert.Equal(0, level);
    }

    [Theory]
    [InlineData(0x01, 0x20)]
    [InlineData(0x02, 0x40)]
    [InlineData(0x04, 0x80)]
    public void MaskBitsEnableTheirMatchingPendingSources(byte source, byte mask)
    {
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.SignalInterrupt(source);
        Assert.Equal(0, io.InterruptLevel);
        io.Write(0x21, mask);
        Assert.Equal(2, io.InterruptLevel);
        Assert.Equal(source | mask, io.Read(0x21));
        io.Write(0x21, 0);
        Assert.Equal(0, io.InterruptLevel);
        Assert.Equal(source, io.PendingInterrupts);
    }

    [Fact]
    public void IpcCommandAndReplyAdvanceOnlyOnWrites()
    {
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.Ipc.SetMatrixRow(0, 0x02); // F1.
        io.Ipc.SetMatrixRow(0, 0);
        WriteIpcBits(io, 4, 3); // First three bits of command 8.
        Assert.Equal(1, io.Ipc.PendingKeys);
        io.Write(0x03, 0x0C);
        Assert.Equal(0, io.Ipc.PendingKeys);
        Assert.Equal(0x1039, ReadIpcResponse(io, 16));
    }

    [Fact]
    public void IpcReportsHeldKeyAndModifiersWithoutGeneratingItsOwnRepeat()
    {
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.Ipc.SetHostMatrixRows([0, 0, 0, 0, 0x10, 0, 0, 0x01]); // Shift+A.
        WriteIpcBits(io, 1, 4);
        Assert.Equal(0x09, ReadIpcResponse(io, 8));
        WriteIpcBits(io, 8, 4);
        Assert.Equal(0x941C, ReadIpcResponse(io, 16));
        WriteIpcBits(io, 8, 4);
        Assert.Equal(0x08, ReadIpcResponse(io, 4));
        io.Ipc.SetHostMatrixRows([0, 0, 0, 0, 0x10, 0, 0, 0]); // Release Shift first.
        WriteIpcBits(io, 1, 4);
        Assert.Equal(0x04, ReadIpcResponse(io, 8));
        io.Ipc.SetHostMatrixRows([0, 0, 0, 0, 0, 0, 0, 0]);
        WriteIpcBits(io, 8, 4);
        Assert.Equal(0, ReadIpcResponse(io, 4));
        WriteIpcBits(io, 1, 4);
        Assert.Equal(0, ReadIpcResponse(io, 8));
    }

    [Fact]
    public void IpcPreservesAllSevenRecordsAndFlagsOverflowAcrossSnapshot()
    {
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        for (int bit = 0; bit < 8; bit++)
        {
            io.Ipc.SetMatrixRow(0, (byte)(1 << bit));
            io.Ipc.SetMatrixRow(0, 0);
        }

        WriteIpcBits(io, 8, 4);
        Assert.Equal(7, ReadIpcResponse(io, 4));
        Assert.Equal(0x38, ReadIpcResponse(io, 12));
        Assert.Equal(0, ReadIpcResponse(io, 5));
        Zx8302Snapshot snapshot = io.Capture();
        io.Reset();
        io.Restore(snapshot);
        Assert.Equal(0x39, ReadIpcResponse(io, 7));
        for (int expected = 0x3A; expected <= 0x3D; expected++)
            Assert.Equal(expected, ReadIpcResponse(io, 12));
        Assert.Equal(0x83E, ReadIpcResponse(io, 12));
    }

    [Fact]
    public void IpcWaitsForSingleContactAcrossKeyboardAndJoystickRows()
    {
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.Ipc.SetMatrixRow(1, 0x18);
        WriteIpcBits(io, 8, 4);
        Assert.Equal(0, ReadIpcResponse(io, 4));
        io.Ipc.SetMatrixRow(1, 0x10);
        io.Ipc.SetJoystick(1, up: true, down: false, left: false, right: false, fire: false);
        WriteIpcBits(io, 9, 4);
        WriteIpcBits(io, 9, 4); // The high bit of the command parameter is ignored.
        Assert.Equal(0x10, ReadIpcResponse(io, 8));
        WriteIpcBits(io, 8, 4);
        Assert.Equal(0x1034, ReadIpcResponse(io, 16));
    }

    [Fact]
    public void IpcSerialCommandsKeepTwoReceiveQueuesSeparate()
    {
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        WriteIpcBits(io, 2, 4);
        Assert.True(io.Ipc.IsSerialChannelOpen(0));
        Assert.Equal(0, io.Ipc.SelectedSerialChannel);
        Assert.True(io.Ipc.EnqueueSerialByte(0, 0x41));
        Assert.False(io.Ipc.EnqueueSerialByte(1, 0x42));
        WriteIpcBits(io, 3, 4);
        Assert.Equal(1, io.Ipc.SelectedSerialChannel);
        Assert.True(io.Ipc.EnqueueSerialByte(1, 0x52));
        WriteIpcBits(io, 6, 4);
        Assert.Equal(1, ReadIpcResponse(io, 8)); // bits 4-0: one byte follows
        Assert.Equal(0x41, ReadIpcResponse(io, 8));
        WriteIpcBits(io, 7, 4);
        Assert.Equal(1, ReadIpcResponse(io, 8));
        Assert.Equal(0x52, ReadIpcResponse(io, 8));
        WriteIpcBits(io, 6, 4);
        Assert.Equal(0, ReadIpcResponse(io, 8)); // empty queue: count 0, no data
        WriteIpcBits(io, 4, 4);
        Assert.False(io.Ipc.IsSerialChannelOpen(0));
        Assert.Equal(1, io.Ipc.SelectedSerialChannel);
    }

    [Fact]
    public void IpcSerialInputQueueIsBoundedAndSurvivesSnapshots()
    {
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        WriteIpcBits(io, 2, 4);
        for (byte value = 0; value < QlIpcHle.SerialQueueCapacity; value++)
            Assert.True(io.Ipc.EnqueueSerialByte(0, value));
        Assert.False(io.Ipc.EnqueueSerialByte(0, 0xFF));
        Zx8302Snapshot snapshot = io.Capture();
        io.Reset();
        io.Restore(snapshot);
        Assert.Equal(QlIpcHle.SerialQueueCapacity, io.Ipc.PendingSerialBytes(0));
        WriteIpcBits(io, 6, 4);
        Assert.Equal(QlIpcHle.SerialQueueCapacity, ReadIpcResponse(io, 8));
        for (int value = 0; value < QlIpcHle.SerialQueueCapacity; value++)
            Assert.Equal(value, ReadIpcResponse(io, 8));
        Assert.Equal(0, io.Ipc.PendingSerialBytes(0));
    }

    [Fact]
    public void IpcStatusReportsSerialDataInBits4And5AndSnapshotKeepsUnreadReply()
    {
        // QDOS $F4C-$FAA tests these status bits before it sends RDS1 (6) or RDS2 (7).
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        WriteIpcBits(io, 1, 4);
        Assert.Equal(0, ReadIpcResponse(io, 8) & 0x30);
        WriteIpcBits(io, 2, 4);
        WriteIpcBits(io, 3, 4);
        io.Ipc.EnqueueSerialByte(0, 0x11);
        io.Ipc.EnqueueSerialByte(1, 0x22);
        io.Ipc.EnqueueSerialByte(1, 0x33);
        WriteIpcBits(io, 1, 4);
        Assert.Equal(0x30, ReadIpcResponse(io, 8) & 0x30);
        WriteIpcBits(io, 7, 4);
        Assert.Equal(2, ReadIpcResponse(io, 8));
        Assert.Equal(0x22, ReadIpcResponse(io, 8));
        Zx8302Snapshot snapshot = io.Capture(); // the second byte is still waiting in the reply
        io.Reset();
        io.Restore(snapshot);
        Assert.Equal(0x33, ReadIpcResponse(io, 8));
        WriteIpcBits(io, 1, 4);
        Assert.Equal(0x10, ReadIpcResponse(io, 8) & 0x30);
    }

    [Theory]
    [InlineData(0, 75)]
    [InlineData(1, 300)]
    [InlineData(2, 600)]
    [InlineData(3, 1200)]
    [InlineData(4, 2400)]
    [InlineData(5, 4800)]
    [InlineData(6, 9600)]
    [InlineData(7, 19200)]
    public void Zx8302TransmitsAnElevenBitCharacterAtSelectedBaud(int baudCode, int baud)
    {
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.Write(0x02, (byte)(baudCode | 0x08)); // SER2, serial mode
        Assert.Equal(baud, io.SerialBaud);
        Assert.Equal(1, io.SerialTransmitChannel);
        List<SerialByte> received = [];
        io.FarReceived += received.Add;

        io.Write(0x22, 0x41);
        long frameCycles = (11L * SinclairQlProfile.CpuClockHz + baud - 1) / baud;
        io.Advance(frameCycles - 1);
        Assert.Empty(received);
        io.Advance(1);
        Assert.Equal(new SerialByte(0x41, false, false), Assert.Single(received));
    }

    [Fact]
    public void IpcStatusMatrixAndBeepCommandsReturnTheExpectedResponses()
    {
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.Ipc.SetMatrixRow(5, 0x01); // 9.
        io.Ipc.SetMatrixRow(5, 0);
        WriteIpcBits(io, 1, 4);
        Assert.Equal(1, ReadIpcResponse(io, 8));
        WriteIpcBits(io, 8, 4);
        Assert.Equal(0x1010, ReadIpcResponse(io, 16));
        WriteIpcBits(io, 8, 4);
        Assert.Equal(0, ReadIpcResponse(io, 4));
        io.Ipc.SetMatrixRow(3, 0x10);
        io.Ipc.SetMatrixRow(7, 0x21);
        WriteIpcBits(io, 9, 4);
        WriteIpcBits(io, 7, 4);
        Assert.Equal(0x21, ReadIpcResponse(io, 8));
        WriteIpcBits(io, 10, 4);
        WriteIpcBits(io, 0, 63);
        Assert.False(io.Ipc.BeepRequested);
        WriteIpcBits(io, 0, 1);
        Assert.True(io.Ipc.BeepRequested);
        WriteIpcBits(io, 11, 4);
        Assert.False(io.Ipc.BeepRequested);
    }

    [Fact]
    public void IpcSnapshotPreservesAnInProgressCommandAndLatchedReply()
    {
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.Ipc.SetMatrixRow(3, 0xA5);
        WriteIpcBits(io, 9, 4);
        WriteIpcBits(io, 0, 2);
        Zx8302Snapshot command = io.Capture();
        io.Reset();
        io.Restore(command);
        WriteIpcBits(io, 3, 2);
        io.Write(0x03, 0x0E);
        Zx8302Snapshot reply = io.Capture();
        io.Reset();
        io.Restore(reply);
        Assert.Equal(0x80, io.Read(0x20) & 0xC0);
        Assert.Equal(0x25, ReadIpcResponse(io, 7));
    }

    [Fact]
    public void HostKeyboardAndBothJoysticksFeedMatrixAndSurviveSnapshots()
    {
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.Ipc.SetHostMatrixRows([0, 0x02, 0, 0, 0, 0, 0, 0]);
        io.Ipc.SetJoystick(0, up: true, down: false, left: true, right: false, fire: false);
        io.Ipc.SetJoystick(1, up: true, down: false, left: false, right: false, fire: true);
        Assert.Equal(0x06, io.Ipc.ReadMatrixRow(1));
        Assert.Equal(0x21, io.Ipc.ReadMatrixRow(0));

        Zx8302Snapshot snapshot = io.Capture();
        io.Reset();
        io.Restore(snapshot);
        Assert.Equal(0x06, io.Ipc.ReadMatrixRow(1));
        Assert.Equal(0x21, io.Ipc.ReadMatrixRow(0));

        io.Ipc.SetJoystick(0, up: false, down: false, left: false, right: false, fire: false);
        Assert.Equal(0x02, io.Ipc.ReadMatrixRow(1));
        Assert.Equal(0x21, io.Ipc.ReadMatrixRow(0));
        WriteIpcBits(io, 9, 4);
        WriteIpcBits(io, 1, 4);
        Assert.Equal(0x02, ReadIpcResponse(io, 8));
    }

    [Fact]
    public void RtcAdvancesAtExactlyOneSecondPerSevenPointFiveMillionCycles()
    {
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.Advance(SinclairQlProfile.CpuClockHz - 1);
        Assert.Equal(0u, io.RtcSeconds);
        io.Advance(1);
        Assert.Equal(1u, io.RtcSeconds);
        Assert.Equal(0, io.Read(0));
        Assert.Equal(0, io.Read(1));
        Assert.Equal(0, io.Read(2));
        Assert.Equal(1, io.Read(3));
    }

    [Fact]
    public void InterruptRegisterWriteClearsOnlySelectedSources()
    {
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.SignalInterrupt(0x1F);
        Assert.Equal(2, io.InterruptLevel);
        io.Write(0x21, 0x08);
        Assert.Equal(0x17, io.PendingInterrupts);
        Assert.Equal(2, io.InterruptLevel); // external source has no mask
        io.Write(0x21, 0x90);
        Assert.Equal(0x87, io.Read(0x21));
        Assert.Equal(2, io.InterruptLevel); // transmit enabled, gap/interface disabled
        io.Write(0x21, 0x84);
        Assert.Equal(0x83, io.Read(0x21));
        Assert.Equal(0, io.InterruptLevel);
        _ = io.Read(0x22);
        Assert.Equal(0x83, io.Read(0x21));
        io.Write(0x21, 0x03);
        Assert.Equal(0, io.PendingInterrupts);
        Assert.Equal(0, io.InterruptLevel);
    }

    [Fact]
    public void MicrodriveStreamMovesOneBytePerThreeHundredCyclesAndSnapshotsRestore()
    {
        byte[] raw = new byte[QlMicrodriveImage.StreamLength];
        raw[0] = 0x52;
        QlMicrodriveImage image = QlMicrodriveImage.Parse(raw);
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.InsertMicrodrive(0, image, writable: true);
        SelectMicrodrive(io, 0);
        io.Write(0x02, 0x10); // PC_TCTRL microdrive mode
        io.Advance(299);
        Assert.Equal(0, io.Read(0x22));
        io.Advance(1);
        Assert.NotEqual(0, io.Read(0x20) & 0x04);
        Assert.Equal(0x52, io.Read(0x22));
        Zx8302Snapshot snapshot = io.Capture();
        Assert.Equal(0, snapshot.SelectedDrive);
        io.Write(0x20, 0x0E);
        io.Write(0x22, 0xAA);
        io.Advance(300);
        Assert.Equal(0xAA, image.ReadByte(1));
        io.Restore(snapshot);
        Assert.Equal(0, io.SelectedMicrodrive);
        Assert.Equal(0x52, io.Read(0x22));
        Assert.Equal(0x52, io.Capture().DriveStreams[0]![0]);
        Assert.Equal(0, io.Capture().DriveStreams[0]![1]);
    }

    [Fact]
    public void MicrodriveGapIsSignaledBetweenSectors()
    {
        QlMicrodriveImage image = QlMicrodriveImage.Parse(new byte[QlMicrodriveImage.StreamLength]);
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.InsertMicrodrive(0, image, writable: true);
        SelectMicrodrive(io, 0);
        io.Write(0x02, 0x10);
        io.Advance(300L * (QlMicrodriveImage.SectorGapOffset + 1));
        Assert.Equal(QlMicrodriveImage.SectorGapOffset + 1, io.Capture().DrivePositions[0]);
        Assert.NotEqual(0, io.Read(0x20) & 0x08);
        Assert.NotEqual(0, io.PendingInterrupts & 0x01);
    }

    [Fact]
    public void MicrodriveWriteSetsAndConsumesDriveDirtyFlag()
    {
        QlMicrodriveImage image = QlMicrodriveImage.Parse(new byte[QlMicrodriveImage.StreamLength]);
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.InsertMicrodrive(0, image, writable: true);
        SelectMicrodrive(io, 0);
        io.Write(0x02, 0x10);
        io.Write(0x20, 0x0E);
        io.Write(0x22, 0xAB);
        Assert.False(io.ConsumeDriveDirty(0));
        io.Advance(300);
        Assert.Equal(0xAB, image.ReadByte(0));
        Assert.True(io.ConsumeDriveDirty(0));
        Assert.False(io.ConsumeDriveDirty(0));
    }

    [Fact]
    public void MicrodriveWriteProtectionPreservesTheRawStream()
    {
        byte[] raw = new byte[QlMicrodriveImage.StreamLength];
        raw[0] = 0x11;
        raw[0x1A] = 0xA5; // Deliberately invalid header checksum remains opaque to the transport.
        QlMicrodriveImage image = QlMicrodriveImage.Parse(raw);
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.InsertMicrodrive(0, image, writable: false);
        SelectMicrodrive(io, 0);
        io.Write(0x02, 0x10);
        io.Write(0x20, 0x0E);
        io.Write(0x22, 0xAA);
        io.Advance(300);
        Assert.Equal(raw, image.CopyStream());
        Assert.False(io.ConsumeDriveDirty(0));
    }

    [Fact]
    public void MachineSnapshotRestoresCpuMemoryRtcAndVideo()
    {
        SinclairQlMachine machine = SinclairQlMachine.Create(SinclairQlProfile.All[0], new byte[SinclairQlBus.RomLength]);
        machine.Bus.Write(0x20000, 0xAA);
        machine.Peripheral.Advance(SinclairQlProfile.CpuClockHz);
        SinclairQlMachineSnapshot state = machine.Capture();
        machine.Bus.Write(0x20000, 0x55);
        machine.Peripheral.Advance(SinclairQlProfile.CpuClockHz);
        machine.Restore(state);
        Assert.Equal(0xAA, machine.Bus.Read(0x20000));
        Assert.Equal(1u, machine.Peripheral.RtcSeconds);
    }

    [Fact]
    public void MicrodriveSelectUsesTheSerialDaisyChain()
    {
        QlMicrodriveImage first = QlMicrodriveImage.Parse(new byte[QlMicrodriveImage.StreamLength]);
        QlMicrodriveImage second = QlMicrodriveImage.Parse(new byte[QlMicrodriveImage.StreamLength]);
        first.WriteByte(0, 0x11); second.WriteByte(0, 0x22);
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.InsertMicrodrive(0, first, writable: true);
        io.InsertMicrodrive(1, second, writable: true);
        io.Write(0x02, 0x10);

        SelectMicrodrive(io, 0);
        Assert.Equal(0, io.SelectedMicrodrive);
        io.Advance(300);
        Assert.Equal(0x11, io.Read(0x22));
        Assert.Equal(1, io.Capture().DrivePositions[0]);
        Assert.Equal(0, io.Capture().DrivePositions[1]);

        SelectMicrodrive(io, 1);
        Assert.Equal(1, io.SelectedMicrodrive);
        io.Advance(300);
        Assert.Equal(0x22, io.Read(0x22));
        Assert.Equal(1, io.Capture().DrivePositions[1]);
    }

    [Fact]
    public void MicrodriveTrackRegistersReturnAlternatingStreamBytes()
    {
        byte[] raw = new byte[QlMicrodriveImage.StreamLength];
        raw[0] = 0x11;
        raw[1] = 0x22;
        QlMicrodriveImage image = QlMicrodriveImage.Parse(raw);
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.InsertMicrodrive(0, image, writable: true);
        SelectMicrodrive(io, 0);
        io.Write(0x02, 0x10);

        io.Advance(300);
        Assert.Equal(0x11, io.Read(0x22));
        Assert.Equal(0, io.Read(0x23));
        io.Advance(300);
        Assert.Equal(0x22, io.Read(0x23));
    }

    private static void SelectMicrodrive(Zx8302Peripheral io, int index)
    {
        for (int bit = 0; bit <= index; bit++)
        {
            byte data = (byte)(bit == 0 ? 1 : 0);
            io.Write(0x20, (byte)(data | 0x02)); // clock high
            io.Write(0x20, data); // clock low shifts the select chain
        }
    }

    private static void WriteIpcBits(Zx8302Peripheral io, ulong data, int length)
    {
        for (int bit = length - 1; bit >= 0; bit--)
        {
            io.Write(0x03, (data & (1UL << bit)) == 0 ? (byte)0x0C : (byte)0x0E);
            Assert.Equal(0, io.Read(0x20) & 0x40);
        }
    }

    private static int ReadIpcResponse(Zx8302Peripheral io, int length)
    {
        int response = 0;
        for (int bit = 0; bit < length; bit++)
        {
            io.Write(0x03, 0x0E);
            byte status = io.Read(0x20);
            Assert.Equal(0, status & 0x40);
            Assert.Equal(status, io.Read(0x20));
            response = (response << 1) | ((status >> 7) & 1);
        }
        return response;
    }
}

public sealed class LocalQlRomFactAttribute : FactAttribute
{
    public LocalQlRomFactAttribute(string? romName = null)
    {
        if (FindLocalRom(romName) is null) Skip = "Optional local Sinclair QL ROM is not present.";
    }

    internal static string? FindLocalRom(string? romName = null)
    {
        DirectoryInfo? root = new(Directory.GetCurrentDirectory());
        while (root is not null)
        {
            foreach (string name in romName is null ? new[] { "ql_js.rom", "ql_mg.rom" } : [romName])
            {
                string path = Path.Combine(root.FullName, "roms", "sinclairql", name);
                if (File.Exists(path) && new FileInfo(path).Length == SinclairQlBus.RomLength) return path;
            }
            root = root.Parent;
        }
        return null;
    }
}

public sealed class SinclairQlRomSmokeTests
{
    [LocalQlRomFact]
    public void LocalFirmwareExecutesAndProducesAFrame()
    {
        string romPath = LocalQlRomFactAttribute.FindLocalRom()!;
        SinclairQlProfile profile = SinclairQlProfile.All.First(p => string.Equals(p.RomFileName, Path.GetFileName(romPath), StringComparison.OrdinalIgnoreCase));
        SinclairQlMachine machine = SinclairQlMachine.Create(profile, File.ReadAllBytes(romPath));
        machine.Machine.Run(1_500_000, CancellationToken.None);
        Assert.InRange(machine.Machine.Cpu.ProgramCounter, 0u, SinclairQlBus.AddressMask);
        uint[] pixels = new uint[512 * 256];
        machine.CopyFrameTo(pixels);
        Assert.Contains(pixels, pixel => pixel != 0xFF000000);
    }
}
