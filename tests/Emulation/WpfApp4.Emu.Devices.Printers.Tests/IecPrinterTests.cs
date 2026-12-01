namespace WpfApp4.Emu.Devices.Printers.Tests;

public sealed class IecPrinterTests
{
    private static void Print(IecPrinter printer, byte secondary, params byte[] data)
    {
        // OPEN 4,4,sa sends LISTEN, OPEN sa and UNLISTEN without a name; PRINT# sends LISTEN, sa and the data.
        printer.OpenForHostWrite(secondary, openCommand: true);
        printer.CloseChannel();
        printer.OpenForHostWrite(secondary, openCommand: false);
        foreach (byte value in data) printer.Write(value);
        printer.CloseChannel();
    }

    [Fact]
    public void ReportsItsDeviceNumberAndNeverTalks()
    {
        var printer = new IecPrinter(6, PrinterKind.Commodore1520);

        Assert.Equal(6, printer.PrimaryAddress);
        Assert.False(printer.DataAvailable);
        Assert.False(printer.TryRead(out _));
    }

    [Fact]
    public void TextWrittenToTheOpenChannelIsRendered()
    {
        var printer = new IecPrinter(4, PrinterKind.Mps801);
        Print(printer, 0, (byte)'H', (byte)'I', 13);

        using var result = printer.Render();

        Assert.Equal(3, printer.BytesReceived);
        Assert.True(Assert.Single(result.Pages).HasInk);
    }

    [Fact]
    public void ANameSentWithOpenIsNotPrinted()
    {
        var printer = new IecPrinter(4, PrinterKind.Mps801);
        printer.OpenForHostWrite(0, openCommand: true);
        foreach (byte value in "NAME"u8) printer.Write(value);
        printer.CloseChannel();

        Assert.Equal(0, printer.BytesReceived);
        using var result = printer.Render();
        Assert.Empty(result.Pages);
    }

    [Fact]
    public void SecondaryAddress7SelectsTheBusinessCharacterSet()
    {
        var upperGraphics = new IecPrinter(4, PrinterKind.Mps801);
        var business = new IecPrinter(4, PrinterKind.Mps801);
        Print(upperGraphics, 0, 65);
        Print(business, 7, 97);

        // Shifted A in business mode is the same glyph as unshifted A in the graphics set (see MpsConformanceTests).
        using var a = upperGraphics.Render(dpi: 72);
        using var b = business.Render(dpi: 72);
        Assert.Equal(Assert.Single(a.Pages).ToPng(), Assert.Single(b.Pages).ToPng());
    }

    [Fact]
    public void ThePlotterKeepsTheSecondaryAddressOfEachCommand()
    {
        var plotter = new IecPrinter(6, PrinterKind.Commodore1520);
        Print(plotter, 2, (byte)'3', 13);                                    // select the red pen
        Print(plotter, 1, [.. "D40,-40"u8, 13]);                            // draw

        using var result = plotter.Render(dpi: 72);

        Assert.Equal("#cc0000", Assert.Single(Assert.Single(result.VectorPages).Strokes).Color);
    }

    [Fact]
    public void AJobLargerThanTheLimitIsCutAndReported()
    {
        var printer = new IecPrinter(4, PrinterKind.Mps801, maxBytes: 8);
        Print(printer, 0, [.. new byte[20].Select(_ => (byte)'A')]);

        Assert.Equal(8, printer.BytesReceived);
        Assert.True(printer.Overflowed);
    }

    [Fact]
    public void ClearStartsANewJob()
    {
        var printer = new IecPrinter(4, PrinterKind.Mps801, maxBytes: 4);
        Print(printer, 0, 65, 65, 65, 65, 65);

        printer.Clear();

        Assert.Equal(0, printer.BytesReceived);
        Assert.False(printer.Overflowed);
        using var result = printer.Render();
        Assert.Empty(result.Pages);
    }
}

public sealed class IecPrinterPagesTests
{
    private static IecPrinter Printed(PrinterKind kind, int device, byte secondary, params byte[] data)
    {
        var printer = new IecPrinter(device, kind);
        printer.OpenForHostWrite(secondary, openCommand: false);
        foreach (byte value in data) printer.Write(value);
        printer.CloseChannel();
        return printer;
    }

    [Fact]
    public void RenderPagesGivesPngPagesWithTheirSizeAndDpi()
    {
        IecPrinter printer = Printed(PrinterKind.Mps801, 4, 0, [.. "HELLO\r"u8]);

        var page = Assert.Single(printer.RenderPages(PaperKind.A4, dpi: 72));

        Assert.Equal(72, page.Dpi);
        Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, page.Png[..4]);
        using var rendered = printer.Render(dpi: 72);
        Assert.Equal(rendered.Pages[0].Width, page.Width);
        Assert.Equal(rendered.Pages[0].Height, page.Height);
    }

    [Fact]
    public void ANewJobHasNoPages()
    {
        Assert.Empty(new IecPrinter(4, PrinterKind.Mps801).RenderPages(PaperKind.A4));
    }

    [Fact]
    public void RawDataIsEverythingThePrinterReceivedInOrder()
    {
        var printer = new IecPrinter(6, PrinterKind.Commodore1520);
        printer.OpenForHostWrite(2, openCommand: false);
        printer.Write((byte)'3');
        printer.Write(13);
        printer.CloseChannel();
        printer.OpenForHostWrite(1, openCommand: false);
        foreach (byte value in "D1,1\r"u8) printer.Write(value);
        printer.CloseChannel();

        Assert.Equal([(byte)'3', 13, .. "D1,1\r"u8], printer.RawData());
        printer.Clear();
        Assert.Empty(printer.RawData());
    }
}
