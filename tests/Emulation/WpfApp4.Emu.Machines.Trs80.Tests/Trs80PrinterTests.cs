using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Machines.Trs80.Tests;

public sealed class Trs80PrinterTests
{
    [Fact]
    public void StatusAndOutput_ShouldReflectTheAttachedPrinter()
    {
        Trs80Printer printer = new();
        PrintCapture capture = new(2);

        Assert.Equal(0xFF, printer.ReadStatus());
        printer.Attach(capture);
        Assert.Equal(0x30, printer.ReadStatus());
        printer.Write(0x41);
        printer.Write(0x42);
        printer.Write(0x43);

        Assert.Equal([0x41, 0x42], capture.ToArray());
        Assert.True(capture.Overflowed);
    }

    [Fact]
    public void ExpansionInterface_ShouldRouteOnlyPrinterRegisterToPrinter()
    {
        Trs80Printer printer = new();
        PrintCapture capture = new();
        printer.Attach(capture);
        Trs80ExpansionInterface expansion = new(printer: printer);

        Assert.Equal(0x30, expansion.Read(8));
        expansion.Write(8, 0x58);

        Assert.Equal([0x58], capture.ToArray());
        Assert.Equal(0xFF, expansion.Read(9));
    }

    [Fact]
    public void ExpansionInterfaceWithoutPrinter_ShouldKeepPrinterNotReady()
    {
        Trs80ExpansionInterface expansion = new();

        Assert.Equal(0xFF, expansion.Read(8));
        expansion.Write(8, 0x41);
        Assert.Equal(0xFF, expansion.Read(8));
    }

    [Fact]
    public void MachineBus_ShouldExposePrinterOnlyWhenExpansionInterfaceIsPresent()
    {
        Trs80Printer printer = new();
        PrintCapture capture = new();
        printer.Attach(capture);
        Trs80ExpansionInterface expansion = new(printer: printer);
        Trs80Machine withInterface = Trs80Machine.Create(Trs80DemoRom.Create(), disk: expansion);
        Trs80Machine withoutInterface = Trs80Machine.Create(Trs80DemoRom.Create(), 16, disk: expansion, expansionInterface: false);

        withInterface.Machine.Bus.Write(0x37E8, 0x5A);
        withoutInterface.Machine.Bus.Write(0x37E8, 0x59);

        Assert.Equal([0x5A], capture.ToArray());
        Assert.Equal(0xFF, withoutInterface.Machine.Bus.Read(0x37E8));
    }
}
