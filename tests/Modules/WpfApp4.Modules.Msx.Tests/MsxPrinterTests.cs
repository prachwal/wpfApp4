using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Msx;
using Xunit;

namespace WpfApp4.Modules.Msx.Tests;

public sealed class MsxPrinterTests
{
    [Fact]
    public void Bus_PrinterPortsCaptureByteOnFallingStrobeAndExposeBusyStatus()
    {
        MsxPrinter printer = new();
        MsxBus bus = new(new MsxMemory(new byte[32_768]), new MsxKeyboard(MsxKeyboard.ForBios(new byte[32_768])), printer: printer);
        PrintCapture capture = new(1);

        Assert.Equal(0xFF, bus.In(0x90));
        Assert.Equal(0xFF, bus.In(0x91));
        printer.Attach(capture);
        Assert.Equal(0xFD, bus.In(0x90));

        bus.Out(0x91, 0x41);
        bus.Out(0x90, 0xFE); // active-low STROBE falls
        bus.Out(0x90, 0xFE); // held low, no duplicate
        bus.Out(0x90, 0xFF); // return to idle
        bus.Out(0x91, 0x42);
        bus.Out(0x90, 0xFE);

        Assert.Equal([0x41], capture.ToArray());
        Assert.True(capture.Overflowed);
        Assert.Equal(0xFF, bus.In(0x92));
    }
}
