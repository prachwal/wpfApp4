using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Cpc;

namespace WpfApp4.Emu.Machines.Cpc.Tests;

public sealed class CpcPrinterTests
{
    private static readonly byte[] ExpectedCapturedBytes = [0x41, 0x42];

    [Fact]
    public void CpcPrinter_Captures7BitDataOnRisingBit7StrobeOnce()
    {
        var printer = new CpcPrinter();
        var capture = new PrintCapture();
        printer.Attach(capture);

        printer.Write(0x41);       // data setup, strobe idle (bit 7 = 0)
        printer.Write(0x80 | 0x41); // rising bit 7 latches 7-bit data
        printer.Write(0x80 | 0x41); // held high does not duplicate
        printer.Write(0x00);       // return strobe idle
        printer.Write(0x80 | 0xC2); // bit 7 high with bit 7 masked off in data -> 0x42

        Assert.Equal(ExpectedCapturedBytes, capture.ToArray());

        printer.Reset();
        printer.Write(0x80 | 0x43);
        Assert.Equal((byte)0x43, capture.ToArray()[^1]);
    }

    [Fact]
    public void CpcBus_PrinterPortAndPpiBusyReflectAttachment()
    {
        var bus = new CpcBus(new CpcMemory(new byte[0x8000], 64), new CpcKeyboard());

        // PPI Port B (register 1 at 0xF5FF) bit 6 is 1 when printer is busy/detached.
        Assert.NotEqual(0, bus.In(0xF5FF) & 0x40);

        var capture = new PrintCapture();
        bus.Printer.Attach(capture);
        Assert.Equal(0, bus.In(0xF5FF) & 0x40);

        // A12 = 0 (0xEF7F) writes to the Centronics printer latch.
        bus.Out(0xEF7F, 0x41);
        bus.Out(0xEF7F, 0x80 | 0x41);
        Assert.Equal((byte)0x41, Assert.Single(capture.ToArray()));

        bus.Printer.Attach(null);
        Assert.NotEqual(0, bus.In(0xF5FF) & 0x40);
    }
}
