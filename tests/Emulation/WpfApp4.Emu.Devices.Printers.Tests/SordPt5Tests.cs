namespace WpfApp4.Emu.Devices.Printers.Tests;

public class SordPt5Tests
{
    private static RenderResult Render(byte[] bytes, bool strict = false) =>
        PrinterInterpreter.Render(new MemoryStream(bytes), new(PrinterKind.SordPt5, Dpi: 216, Strict: strict));

    [Fact]
    public void GraphicsBytesAreColumnsEvenWhenTheyContainControls()
    {
        using var r = Render([27, (byte)'K', 3, 0, 128, 13, 27, 13, 10, 65]);
        var bitmap = Assert.Single(r.Pages);
        Assert.True(bitmap.GetPixel(22, 22).Red < 128);
        Assert.True(bitmap.GetPixel(22, 50).Red > 128);
        Assert.True(bitmap.GetPixel(22, 22 + 7 * 3).Red > 128);
        Assert.True(bitmap.GetPixel(22 + 3, 22 + 4 * 3).Red < 128);
        Assert.DoesNotContain(r.Diagnostics, d => d.IsError);
        Assert.Contains(r.Diagnostics, d => d.Code == "PT5_PREVIEW");
    }

    [Fact]
    public void TruncatedGraphicsAreReportedAtCommandOffset()
    {
        using var r = Render([65, 27, (byte)'K', 2, 0, 128]);
        Assert.Contains(r.Diagnostics, d => d.Code == "PT5_STREAM" && d.IsError && d.Offset == 1);
        Assert.Throws<InvalidDataException>(() => Render([27, (byte)'K', 2, 0, 128], true));
    }

    [Fact]
    public void LengthUsesBothBytes()
    {
        var bytes = new byte[260];
        bytes[0] = 27; bytes[1] = (byte)'K'; bytes[3] = 1;
        using var r = Render(bytes);
        Assert.Single(r.Pages);
        Assert.DoesNotContain(r.Diagnostics, d => d.IsError);
    }
}
