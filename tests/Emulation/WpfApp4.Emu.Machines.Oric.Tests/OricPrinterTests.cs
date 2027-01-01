using WpfApp4.Emu.Machines.Oric;
using Xunit;

namespace WpfApp4.Emu.Machines.Oric.Tests;

public sealed class OricPrinterTests
{
    [Fact]
    public void FallingStrobeCapturesPortAOnce()
    {
        OricBus bus = new();
        List<byte> bytes = [];
        bus.PrinterByte = bytes.Add;
        bus.Write(0x0303, 0xFF);
        bus.Write(0x0301, 0x41);
        bus.Write(0x0300, 0x10);
        bus.Write(0x0302, 0x10);
        bus.Write(0x0300, 0x00);
        bus.Write(0x0300, 0x00);
        Assert.Equal(0x41, Assert.Single(bytes));
    }

    [Fact]
    public void StrobePulsesCa1AckLowThenHighForBothEdgePolarities()
    {
        OricBus bus = new();
        List<byte> bytes = [];
        bus.PrinterByte = bytes.Add;

        // PCR bit 0 = 0 (negative edge active on CA1): IFR1 triggers immediately on falling /ACK.
        bus.Write(0x030C, 0x00);
        bus.Write(0x0303, 0xFF);
        bus.Write(0x0302, 0x10);
        bus.Write(0x0300, 0x10);
        bus.Write(0x0301, 0x41);
        bus.Write(0x0300, 0x00);
        Assert.NotEqual(0, bus.Read(0x030D) & 0x02);
        bus.Advance(1); // returns CA1 /ACK idle high
        _ = bus.Read(0x0301); // clears IFR1

        // PCR bit 0 = 1 (positive edge active on CA1): IFR1 triggers when /ACK returns high.
        bus.Write(0x030C, 0x01);
        bus.Write(0x0300, 0x10);
        bus.Write(0x0301, 0x42);
        bus.Write(0x0300, 0x00);
        Assert.Equal(0, bus.Read(0x030D) & 0x02);
        bus.Advance(1);
        Assert.NotEqual(0, bus.Read(0x030D) & 0x02);
    }

    [Fact]
    public void ResetClearsPrinterAckPhaseAndRestoresIdleHighCa1()
    {
        OricBus bus = new();
        List<byte> bytes = [];
        bus.PrinterByte = bytes.Add;

        bus.Write(0x0303, 0xFF);
        bus.Write(0x0300, 0x10);
        bus.Write(0x0302, 0x10);
        bus.Write(0x0301, 0x41);
        bus.Write(0x0300, 0x00); // triggers ACK low and sets _printerAckPhase = 1

        bus.Reset();
        bus.Advance(1); // must not fire a stale CA1 edge from before Reset()
        Assert.Equal(0, bus.Read(0x030D) & 0x02);

        bus.Write(0x0303, 0xFF);
        bus.Write(0x0300, 0x10);
        bus.Write(0x0302, 0x10);
        bus.Write(0x0301, 0x42);
        bus.Write(0x0300, 0x00);

        Assert.Equal((byte)0x42, bytes[^1]);
        Assert.NotEqual(0, bus.Read(0x030D) & 0x02);
    }
}