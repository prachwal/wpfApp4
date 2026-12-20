using WpfApp4.Emu.Machines.Mtx;
using Xunit;

namespace WpfApp4.Emu.Machines.Mtx.Tests;

public sealed class MtxPrinterTests
{
    [Fact]
    public void CentronicsReceivesByteOnStrobeRelease()
    {
        MtxBus bus = new();
        List<byte> received = [];
        bus.PrinterByte += received.Add;
        bus.PrinterReady = () => true;
        bus.Out(4, 0x41);
        Assert.Equal(0x0a, bus.In(4));
        _ = bus.In(0);
        Assert.Empty(received);
        _ = bus.In(4);
        Assert.Equal(0x41, Assert.Single(received));
        _ = bus.In(4);
        Assert.Single(received);
    }
}
