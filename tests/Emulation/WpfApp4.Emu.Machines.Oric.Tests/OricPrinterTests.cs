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
}
