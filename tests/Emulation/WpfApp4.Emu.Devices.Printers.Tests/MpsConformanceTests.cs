using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Devices.Printers.Tests;

public class MpsConformanceTests
{
    private static byte[] Image(int sa, params byte[] bytes)
    {
        using var result = PrinterInterpreter.Render(new MemoryStream(bytes), new(PrinterKind.Mps801, Dpi: 72, SecondaryAddress: sa));
        return Assert.Single(result.Pages).ToPng();
    }
    [Theory]
    [InlineData(97)]
    [InlineData(193)]
    public void BusinessShiftedAEqualsGraphicsUnshiftedA(int code)
    {
        Assert.Equal(Image(0, 65), Image(7, (byte)code));
    }
    [Fact]
    public void LocalBusinessSelectionMatchesAddressSeven()
    {
        Assert.Equal(Image(7, 65), Image(0, 17, 65));
    }
    [Fact]
    public void LongListingPaginatesRatherThanClips()
    {
        byte[] data = Enumerable.Range(0, 180).SelectMany(_ => new byte[] { 65, 13 }).ToArray();
        using var result = PrinterInterpreter.Render(new MemoryStream(data), new(PrinterKind.Mps801, Dpi: 36));
        Assert.True(result.Pages.Count >= 3);
    }
    [Fact]
    public void StrictRejectsIncompletePositionCommand()
    {
        Assert.Throws<InvalidDataException>(() => PrinterInterpreter.Render(new MemoryStream([27, 16, 0]), new(PrinterKind.Mps801, Strict: true)));
    }
    [Fact]
    public void ReverseModeMakesGlyphWhiteAndBackgroundBlack()
    {
        var options = new RenderOptions(PrinterKind.Mps801, Dpi: 216);
        using var normal = PrinterInterpreter.Render(new MemoryStream([65]), options);
        using var reverse = PrinterInterpreter.Render(new MemoryStream([18, 65]), options);
        var a = Assert.Single(normal.Pages);
        var b = Assert.Single(reverse.Pages);
        // First row of authored A is 01110; sample centers of column 2 and column 0.
        Assert.True(a.GetPixel(30, 23).Red < 128);
        Assert.True(b.GetPixel(30, 23).Red > 128);
        Assert.True(a.GetPixel(23, 23).Red > 128);
        Assert.True(b.GetPixel(23, 23).Red < 128);
    }
}
