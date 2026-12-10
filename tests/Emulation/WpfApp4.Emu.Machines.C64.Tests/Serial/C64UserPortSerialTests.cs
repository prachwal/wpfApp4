using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Chips.C64.Cia;
using WpfApp4.Emu.Machines.C64.Cycle;
using Xunit;

namespace WpfApp4.Emu.Machines.C64.Tests.Serial;

public sealed class C64UserPortSerialTests
{
    private const int Clock = 985_248;

    private sealed class Rig
    {
        public Rig(bool up9600 = false)
        {
            Cia1 = new Cia6526();
            Cia2 = new Cia6526();
            Port = new C64CycleUserPortAdapter(Cia2);
            Serial = new C64UserPortSerial(Port, Cia1, Cia2, Clock, up9600);
        }

        public Cia6526 Cia1 { get; }
        public Cia6526 Cia2 { get; }
        public C64CycleUserPortAdapter Port { get; }
        public C64UserPortSerial Serial { get; }

        /// <summary>Advances one machine cycle the way the cycle loop does: both CIAs tick, then the port.</summary>
        public void Cycle()
        {
            Cia1.Tick();
            Cia2.Tick();
            Serial.Advance(1);
        }
    }

    [Theory]
    [InlineData(0x40, true, false, false, false)]
    [InlineData(0x80, false, true, false, false)]
    [InlineData(0x10, false, false, true, false)]
    [InlineData(0x08, false, false, false, true)]
    public void DeviceLines_ReachTheirPins(int expected, bool cts, bool dsr, bool dcd, bool ri)
    {
        var rig = new Rig();
        rig.Serial.SetDeviceLines(new SerialDeviceLines(cts, dsr, dcd, ri));

        rig.Serial.Advance(1);

        Assert.Equal(expected, rig.Port.PortBPins & 0xD8);
    }

    [Fact]
    public void OpenConnector_ReadsHigh()
    {
        var rig = new Rig();
        rig.Serial.SetDeviceLines(new SerialDeviceLines(false, false, false, false));
        rig.Serial.Advance(1);
        Assert.Equal(0, rig.Port.PortBPins & 0xD8);

        rig.Serial.SetDeviceLines(null);
        rig.Serial.Advance(1);

        Assert.Equal(0xD9, rig.Port.PortBPins & 0xD9);
    }

    [Fact]
    public void ComputerLines_ComeFromPb1AndPb2()
    {
        var rig = new Rig();
        rig.Cia2.Write(3, 0x06);
        rig.Cia2.Write(1, 0x04);
        Assert.Equal(new SerialControlLines(Dtr: true, Rts: false), rig.Serial.ComputerLines);

        rig.Cia2.Write(1, 0x02);
        Assert.Equal(new SerialControlLines(Dtr: false, Rts: true), rig.Serial.ComputerLines);
    }

    [Fact]
    public void Pa2_IsTransmittedAtTheDeviceSpeed()
    {
        var rig = new Rig();
        rig.Serial.FarSettings = new SerialLineSettings(2400);
        var received = new List<SerialByte>();
        rig.Serial.FarReceived += received.Add;
        rig.Cia2.Write(0, 0x04); // idle high before the pin becomes an output
        rig.Cia2.Write(2, 0x04);

        foreach (var bit in SerialFrameCodec.Encode(0x41, new SerialLineSettings(2400)))
        {
            rig.Cia2.Write(0, (byte)(bit ? 0x04 : 0x00));
            for (var i = 0; i < Clock / 2400; i++) rig.Cycle();
        }

        for (var i = 0; i < Clock / 2400; i++) rig.Cycle();
        var result = Assert.Single(received);
        Assert.Equal(new SerialByte(0x41, FramingError: false, ParityError: false), result);
    }

    [Fact]
    public void ByteToTheComputer_DrivesPb0AndFlag()
    {
        var rig = new Rig();
        Assert.True(rig.Serial.TrySendToComputer(0x00));

        rig.Serial.Advance(1);

        Assert.Equal(0, rig.Port.PortBPins & 0x01);
        Assert.NotEqual(0, rig.Cia2.InterruptLatch & 0x10);
    }

    [Fact]
    public void HonorRts_HoldsTheQueue()
    {
        var rig = new Rig();
        rig.Serial.HonorRts = true;
        rig.Cia2.Write(3, 0x06);
        rig.Cia2.Write(1, 0x00); // RTS inactive
        Assert.True(rig.Serial.TrySendToComputer(0x00));

        // A 2400-baud frame takes about 4106 cycles, so checking every cycle catches a frame started at any point.
        for (var i = 0; i < 10_000; i++)
        {
            rig.Serial.Advance(1);
            Assert.Equal(0x01, rig.Port.PortBPins & 0x01);
        }

        Assert.Equal(0, rig.Cia2.InterruptLatch & 0x10);

        rig.Cia2.Write(1, 0x02); // RTS active: the held byte goes out now
        rig.Serial.Advance(1);
        Assert.Equal(0, rig.Port.PortBPins & 0x01);
    }

    [Fact]
    public void Up9600_TxdIsTheAndOfPa2AndSp1()
    {
        var rig = new Rig(up9600: true);
        rig.Serial.WirePlug = true;
        rig.Cia2.Write(0, 0x04);
        rig.Cia2.Write(2, 0x04);
        rig.Cia1.Write(4, 0x10); // timer A low
        rig.Cia1.Write(5, 0x00); // timer A high, loads the counter
        rig.Cia1.Write(14, 0x41); // start timer A, serial port output
        rig.Cia1.Write(12, 0x55); // alternating SP levels; the CIA idles low, so SP high proves the AND

        var sawLow = false;
        var sawHigh = false;
        for (var i = 0; i < 400; i++)
        {
            rig.Cycle();
            var txd = (rig.Port.PortBPins & 0x01) != 0;
            Assert.Equal(rig.Cia1.SerialOutputLevel, txd);
            if (txd) sawHigh = true;
            else sawLow = true;
        }

        Assert.True(sawLow && sawHigh, "TXD must follow SP1 while PA2 is high");

        // SP1 is high now (the last bit of 0x55 is 1); pulling PA2 low must pull TXD low even so.
        Assert.True(rig.Cia1.SerialOutputLevel);
        rig.Cycle();
        Assert.Equal(0x01, rig.Port.PortBPins & 0x01);
        rig.Cia2.Write(0, 0x00);
        rig.Cycle();
        Assert.True(rig.Cia1.SerialOutputLevel);
        Assert.Equal(0, rig.Port.PortBPins & 0x01);
    }

    [Fact]
    public void WirePlug_ReturnsTxdOnPb0()
    {
        var rig = new Rig();
        rig.Serial.WirePlug = true;
        rig.Cia2.Write(0, 0x00);
        rig.Cia2.Write(2, 0x04);

        rig.Serial.Advance(1);
        Assert.Equal(0, rig.Port.PortBPins & 0x01);

        rig.Cia2.Write(0, 0x04);
        rig.Serial.Advance(1);
        Assert.Equal(0x01, rig.Port.PortBPins & 0x01);
    }

    [Fact]
    public void Queue_IsSizedForTheUserPortAndLosslessWhileRtsIsLow()
    {
        // The user port never runs above 9600 baud, so its queue holds 256 bytes (the 6551 keeps 1024). With RTS inactive
        // the computer holds the queue: every queued byte goes out once RTS becomes active, and none is lost.
        Assert.Equal(256, C64UserPortSerial.QueueCapacity);
        var rig = new Rig();
        rig.Serial.HonorRts = true;
        rig.Cia2.Write(3, 0x06);
        rig.Cia2.Write(1, 0x00); // RTS inactive
        var accepted = 0;
        while (accepted < 10_000 && rig.Serial.TrySendToComputer(0)) accepted++;
        Assert.Equal(256, accepted);

        for (var i = 0; i < 10_000; i++)
        {
            rig.Serial.Advance(1);
            Assert.Equal(0x01, rig.Port.PortBPins & 0x01);
        }

        rig.Cia2.Write(1, 0x02); // RTS active: the queue drains
        var frames = 0;
        var previous = rig.Port.PortBPins & 0x01;
        for (var i = 0; i < 1_500_000 && frames < accepted; i++)
        {
            rig.Serial.Advance(1);
            var level = rig.Port.PortBPins & 0x01;
            if (previous == 0x01 && level == 0) frames++; // each 0x00 frame begins with a falling start bit
            previous = level;
        }

        Assert.Equal(256, frames);
    }
}
