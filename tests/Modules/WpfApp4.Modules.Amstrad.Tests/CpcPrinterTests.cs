using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Cpc;
using Xunit;

namespace WpfApp4.Modules.Amstrad.Tests;

public sealed class CpcPrinterTests
{
    [Fact]
    public void Printer_ShouldReportReadyOnlyWhenAttachedAndCaptureOneSevenBitBytePerRisingStrobe()
    {
        CpcPrinter printer = new();
        PrintCapture capture = new(1);

        Assert.True(printer.IsBusy);
        printer.Attach(capture);
        Assert.False(printer.IsBusy);

        printer.Write(0x41);
        printer.Write(0xC1); // bit 7 rises: inverted /STROBE falls
        printer.Write(0xC1); // no new edge
        printer.Write(0x41); // strobe released
        printer.Write(0xC2);

        Assert.Equal([0x41], capture.ToArray());
        Assert.True(capture.Overflowed);
    }

    [Fact]
    public void Bus_ShouldRoutePrinterPortAndReflectBusyOnPpiPortBBitSix()
    {
        CpcPrinter printer = new();
        CpcBus bus = new(new CpcMemory(new byte[0x8000], 64), new CpcKeyboard(), printer: printer);
        PrintCapture capture = new();
        printer.Attach(capture);

        int readyPortB = bus.In(0xF57F);
        Assert.Equal(0, readyPortB & 0x40);
        bus.Out(0xEF7F, 0x48);
        bus.Out(0xEF7F, 0xC8);
        bus.Out(0xEF7F, 0x48);
        Assert.Equal([0x48], capture.ToArray());

        Assert.Equal(readyPortB & ~0x40, bus.In(0xF57F) & ~0x40);

        printer.Attach(null);
        Assert.Equal(0x40, bus.In(0xF57F) & 0x40);
    }
}
