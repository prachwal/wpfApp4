using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Chips.C64.Cia;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cycle;
using Xunit;

namespace WpfApp4.Emu.Machines.C64.Tests.Serial;

/// <summary>
/// UP9600 receive path on the chips alone: CIA2 timer B clocks the shift register through the PB7-CNT2 bridge, and the
/// PB0-SP2 bridge feeds the received bit into SP2.
/// </summary>
public sealed class Up9600Tests
{
    private const int Clock = 985_248;

    private static (Cia6526 Cia1, Cia6526 Cia2, C64UserPortSerial Serial, C64CycleUserPortAdapter Port) Build()
    {
        var cia1 = new Cia6526();
        var cia2 = new Cia6526();
        var port = new C64CycleUserPortAdapter(cia2);
        var serial = new C64UserPortSerial(port, cia1, cia2, Clock, up9600: true);
        return (cia1, cia2, serial, port);
    }

    private static void Cycle(Cia6526 cia1, Cia6526 cia2, C64UserPortSerial serial)
    {
        cia1.Tick();
        cia2.Tick();
        serial.Advance(1);
    }

    [Fact]
    public void Receive_ByteOnPb0_ShiftsIntoSerialDataThroughTheBridges()
    {
        var (cia1, cia2, serial, _) = Build();
        serial.FarSettings = new SerialLineSettings(9600);

        // Timer B latch = one 9600-baud bit (985248 / 9600 = 103). Only the latch is loaded here; the counter starts with CRB.
        cia2.Write(6, 103);
        cia2.Write(7, 0);
        Assert.True(serial.TrySendToComputer(0x41));

        // The start bit pulls /FLAG low, which is the moment the driver starts timer B: CRB = start, PBON, load, pulse, continuous.
        var flagCycle = -1;
        for (var i = 0; i < 200 && flagCycle < 0; i++)
        {
            Cycle(cia1, cia2, serial);
            if ((cia2.InterruptLatch & (byte)Cia6526IrqFlags.Flag) != 0) flagCycle = i;
        }

        Assert.True(flagCycle >= 0, "the start bit must reach FLAG2");
        cia2.Write(15, 0x13);

        // Each underflow pulses PB7; that rising edge on CNT2 shifts SP2 (the received bit) in. Eight of them fill SDR.
        for (var i = 0; i < 1_000 && (cia2.InterruptLatch & (byte)Cia6526IrqFlags.SerialData) == 0; i++)
            Cycle(cia1, cia2, serial);

        Assert.NotEqual(0, cia2.InterruptLatch & (byte)Cia6526IrqFlags.SerialData);

        // The shift register takes the least significant bit first, so the byte comes out bit-reversed.
        Assert.Equal(0x82, cia2.SerialData);
    }

    [Fact]
    public void Send_TwoSdrBytesLeaveAsA9600FrameOnTxd()
    {
        var (cia1, cia2, serial, _) = Build();
        serial.FarSettings = new SerialLineSettings(9600);
        var received = new List<SerialByte>();
        serial.FarReceived += received.Add;
        cia2.Write(0, 0x04); // PA2 high
        cia2.Write(2, 0x04); // PA2 output

        // Timer A = half a 9600-baud bit (985248 / 19200 = 51); the serial port shifts one bit per two underflows.
        cia1.Write(4, 51);
        cia1.Write(5, 0);
        cia1.Write(14, 0x41); // start timer A, serial port output

        // SDR is shifted MSB first, so the wire order is set by bit position. Byte 1 is the start bit (0) and d0..d6 with d0
        // at bit 6 and d6 at bit 0. Byte 2 is d7 followed by the stop bit and idle ones. For 0x41, d0 and d6 are set and d7 is clear.
        cia1.Write(12, 0x41); // 0 | d0 d1 d2 d3 d4 d5 d6 = 0 1 0 0 0 0 0 1
        cia1.Write(12, 0x7F); // d7 | 1 1 1 1 1 1 1 = 0 1 1 1 1 1 1 1

        for (var i = 0; i < 3_000 && received.Count == 0; i++)
            Cycle(cia1, cia2, serial);

        var result = Assert.Single(received);
        Assert.Equal(new SerialByte(0x41, FramingError: false, ParityError: false), result);
    }

    [Fact]
    public void Create_Up9600_AttachesTheUp9600Serial()
    {
        var built = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms(), serialInterface: C64SerialInterface.Up9600);

        var serial = Assert.IsType<C64UserPortSerial>(built.Devices["serial-line"]);
        Assert.Equal("C64 user port serial (UP9600)", serial.Name);
    }

    [Fact]
    public void Create_None_AttachesNoSerialPort()
    {
        var built = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms(), serialInterface: C64SerialInterface.None);

        Assert.False(built.Devices.ContainsKey("serial-line"));
    }

    [Fact]
    public void Cnt2_FollowsAGpioOutputOnPb7WhenTimerBIsNotThere()
    {
        var (cia1, cia2, serial, _) = Build();
        cia2.Write(3, 0x80); // PB7 is an output
        cia2.Write(1, 0x00); // driven low
        Cycle(cia1, cia2, serial);
        Assert.False(cia2.CntPinHigh);

        cia2.Write(1, 0x80);
        Cycle(cia1, cia2, serial);
        Assert.True(cia2.CntPinHigh);
    }

    [Fact]
    public void Cnt2_FollowsDsrWhenPb7IsAnInput()
    {
        var (cia1, cia2, serial, _) = Build();
        serial.SetDeviceLines(new SerialDeviceLines(Cts: false, Dsr: false, Dcd: false, Ri: false));
        Cycle(cia1, cia2, serial);
        Assert.False(cia2.CntPinHigh);

        serial.SetDeviceLines(new SerialDeviceLines(Cts: false, Dsr: true, Dcd: false, Ri: false));
        Cycle(cia1, cia2, serial);
        Assert.True(cia2.CntPinHigh);
    }

    /// <summary>
    /// The CCGMS driver's receive timing: timer B latch 102 (985248 / 9600 is 102.6, so the bits drift a little), and the
    /// timer is started about 35 cycles after the FLAG of the start bit. Every sample still falls within its bit cell.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(35)]
    public void Receive_WithTheDriverLatch102_AndAStartDelayAfterFlag(int startDelay)
    {
        var (cia1, cia2, serial, _) = Build();
        serial.FarSettings = new SerialLineSettings(9600);
        cia2.Write(6, 102);
        cia2.Write(7, 0);
        Assert.True(serial.TrySendToComputer(0x41));

        var flagCycle = -1;
        for (var i = 0; i < 200 && flagCycle < 0; i++)
        {
            Cycle(cia1, cia2, serial);
            if ((cia2.InterruptLatch & (byte)Cia6526IrqFlags.Flag) != 0) flagCycle = i;
        }

        Assert.True(flagCycle >= 0, "the start bit must reach FLAG2");
        for (var i = 0; i < startDelay; i++) Cycle(cia1, cia2, serial);
        cia2.Write(15, 0x13);

        for (var i = 0; i < 1_000 && (cia2.InterruptLatch & (byte)Cia6526IrqFlags.SerialData) == 0; i++)
            Cycle(cia1, cia2, serial);

        Assert.NotEqual(0, cia2.InterruptLatch & (byte)Cia6526IrqFlags.SerialData);
        Assert.Equal(0x82, cia2.SerialData);
    }

    /// <summary>The same two-byte frame as the test above, with the second SDR write at several offsets after the first.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Send_SecondSdrWriteAtSeveralOffsets_LeavesTheSameFrame(int secondWriteOffset)
    {
        var (cia1, cia2, serial, _) = Build();
        serial.FarSettings = new SerialLineSettings(9600);
        var received = new List<SerialByte>();
        serial.FarReceived += received.Add;
        cia2.Write(0, 0x04);
        cia2.Write(2, 0x04);

        cia1.Write(4, 51);
        cia1.Write(5, 0);
        cia1.Write(14, 0x41);
        cia1.Write(12, 0x41); // 0 | d0 .. d6 for 0x41
        for (var i = 0; i < secondWriteOffset; i++) Cycle(cia1, cia2, serial);
        cia1.Write(12, 0x7F); // d7 | stop and idle ones

        for (var i = 0; i < 3_000 && received.Count == 0; i++)
            Cycle(cia1, cia2, serial);

        var result = Assert.Single(received);
        Assert.Equal(new SerialByte(0x41, FramingError: false, ParityError: false), result);
    }
}
