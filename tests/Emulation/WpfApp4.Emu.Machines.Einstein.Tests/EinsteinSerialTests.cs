using WpfApp4.Emu.Machines.Einstein;
using Xunit;

namespace WpfApp4.Emu.Machines.Einstein.Tests;

public sealed class EinsteinSerialTests
{
    [Fact]
    public void UsartTransmitsAfterCtcClocksAndReceivesOnChannelOne()
    {
        EinsteinBus bus = new();
        List<byte> sent = [];
        bus.SerialTransmitted += sent.Add;
        bus.Out(0x11, 0x4e); // 8N1, x16
        bus.Out(0x11, 0x05); // transmit and receive enabled
        bus.Out(0x28, 0x05); bus.Out(0x28, 1);
        bus.Out(0x29, 0x05); bus.Out(0x29, 1);
        bus.Out(0x10, 0x41);
        Assert.True(bus.ReceiveSerial(0x42));
        Assert.Empty(sent);
        bus.Advance(2560);
        Assert.Equal(0x41, Assert.Single(sent));
        Assert.NotEqual(0, bus.In(0x11) & 2);
        Assert.Equal(0x42, bus.In(0x10));
    }

    [Fact]
    public void PrinterReceivesPioPortAOutput()
    {
        EinsteinBus bus = new();
        List<byte> bytes = [];
        bus.PrinterReady = () => true;
        bus.PrinterByte += bytes.Add;
        bus.Out(0x31, 0x0f); // port A output mode
        bytes.Clear();
        bus.Out(0x30, 0x41);
        Assert.Equal(0x41, Assert.Single(bytes));
    }

    [Fact]
    public void UsartInternalResetClearsInFlightRxAndTxTiming()
    {
        EinsteinBus bus = new();
        List<byte> sent = [];
        bus.SerialTransmitted += sent.Add;
        bus.Out(0x11, 0x4e); // 8N1, x16
        bus.Out(0x11, 0x05); // TX+RX enabled
        bus.Out(0x28, 0x05); bus.Out(0x28, 1);
        bus.Out(0x29, 0x05); bus.Out(0x29, 1);
        bus.Out(0x10, 0x41);
        Assert.True(bus.ReceiveSerial(0x42));
        bus.Advance(500); // partially through frame

        bus.Out(0x11, 0x40); // internal reset
        Assert.Equal(0x85, bus.In(0x11)); // TxRDY + TxEMPTY + DSR, RxRDY clear
        Assert.Empty(sent);

        // Reconfigure mode + command; queued RX byte must take a full frame, not stale _rxTicks.
        bus.Out(0x11, 0x4e);
        bus.Out(0x11, 0x05);
        bus.Advance(2200);
        Assert.Equal(0, bus.In(0x11) & 2);
        bus.Advance(400);
        Assert.NotEqual(0, bus.In(0x11) & 2);
        Assert.Equal(0x42, bus.In(0x10));
    }
}
