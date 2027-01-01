using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Msx;

namespace WpfApp4.Emu.Machines.Msx.Tests;

public sealed class MsxPrinterTests
{
    private static readonly byte[] ExpectedCapturedBytes = [0xC1, 0x42];
    private static readonly byte[] ExpectedBusCapturedBytes = [0x41, 0x42];

    [Fact]
    public void MsxPrinter_Captures8BitDataOnFallingStrobeOnce()
    {
        var printer = new MsxPrinter();
        var capture = new PrintCapture();
        printer.Attach(capture);

        printer.WriteData(0xC1);
        printer.WriteStrobe(0x00); // falling edge 1 -> 0 latches full 8-bit byte
        printer.WriteStrobe(0x00); // held low does not duplicate
        printer.WriteStrobe(0x01); // return strobe high
        printer.WriteData(0x42);
        printer.WriteStrobe(0x00);

        Assert.Equal(ExpectedCapturedBytes, capture.ToArray());

        printer.Reset();
        printer.WriteData(0x43);
        printer.WriteStrobe(0x00);
        Assert.Equal((byte)0x43, capture.ToArray()[^1]);
    }

    [Fact]
    public void MsxBus_PrinterPorts90And91_StatusDataStrobeAndUnmappedRead()
    {
        var bus = new MsxBus(new MsxMemory(new byte[0x8000]), new MsxKeyboard(MsxKeyboard.International));

        Assert.Equal(0xFF, bus.In(0x0090)); // detached -> BUSY (bit 1 = 1)
        Assert.Equal(0xFF, bus.In(0x0091)); // write-only data port reads 0xFF

        var capture = new PrintCapture();
        bus.Printer.Attach(capture);
        Assert.Equal(0xFD, bus.In(0x0090)); // attached -> ready (bit 1 = 0)

        bus.Out(0x0091, 0x41);
        bus.Out(0x0090, 0x00);
        Assert.Equal((byte)0x41, Assert.Single(capture.ToArray()));

        bus.Reset();
        bus.Out(0x0091, 0x42);
        bus.Out(0x0090, 0x00);
        Assert.Equal(ExpectedBusCapturedBytes, capture.ToArray());
    }
}
