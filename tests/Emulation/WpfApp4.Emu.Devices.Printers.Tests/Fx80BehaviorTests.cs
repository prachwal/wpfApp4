using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Devices.Printers.Tests;

public class Fx80BehaviorTests
{
    private static RenderResult Render(params byte[] data) => PrinterInterpreter.Render(new MemoryStream(data), new(PrinterKind.Fx80, Dpi: 216));
    private static (int X, int Y)[] Ink(RenderResult result)
    {
        var bitmap = Assert.Single(result.Pages);
        var points = new List<(int, int)>();
        for (int y = 0; y < bitmap.Height; y++)
            for (int x = 0; x < bitmap.Width; x++)
                if (bitmap.GetPixel(x, y).Red < 128) points.Add((x, y));
        return points.ToArray();
    }
    [Fact]
    public void NinePinGraphicsConsumesTwoBytesPerColumn()
    {
        using var r = Render(27, (byte)'^', 0, 1, 0, 0, 128);
        var ink = Ink(r);
        Assert.NotEmpty(ink);
        Assert.InRange(ink.Min(p => p.Y), 45, 47); // 0.1in origin + 8/72in ninth pin.
        Assert.DoesNotContain(r.Diagnostics, d => d.IsError);
    }
    [Fact]
    public void ReassignedGraphicsCommandUsesNewDensity()
    {
        using var r = Render(27, (byte)'?', (byte)'K', 1, 27, (byte)'K', 2, 0, 128, 128);
        var ink = Ink(r);
        Assert.InRange(ink.Max(p => p.X) - ink.Min(p => p.X), 2, 4);
    }
    [Fact]
    public void HighSpeedGraphicsSuppressesAdjacentFirings()
    {
        using var actual = Render(27, (byte)'Y', 3, 0, 128, 128, 128);
        using var expected = Render(27, (byte)'L', 3, 0, 128, 0, 128);
        Assert.Equal(Ink(expected), Ink(actual));
    }
    [Fact]
    public void DownloadedCharacterIsUsedInsteadOfRom()
    {
        var bytes = new List<byte> { 27, (byte)'&', 0, 65, 65, 128, 128 };
        bytes.AddRange(new byte[10]);
        bytes.AddRange(new byte[] { 27, (byte)'%', 1, 0, 65 });
        using var r = Render(bytes.ToArray());
        var ink = Ink(r);
        Assert.NotEmpty(ink);
        Assert.InRange(ink.Max(p => p.Y) - ink.Min(p => p.Y), 0, 2);
        Assert.DoesNotContain(r.Diagnostics, d => d.IsError);
    }
    [Fact]
    public void DeleteRemovesOnlyLastUnflushedCharacter()
    {
        using var actual = Render(65, 66, 127, 67);
        using var expected = Render(65, 67);
        Assert.Equal(Ink(expected), Ink(actual));
    }
    [Fact]
    public void CarriageReturnOverprintsWithoutAutomaticLineFeed()
    {
        using var actual = Render(65, 13, 65);
        using var expected = Render(65);
        Assert.Equal(Ink(expected), Ink(actual));
    }
    [Fact]
    public void FormLengthChangesDoNotFeedPaper()
    {
        using var actual = Render(27, (byte)'C', 20, 65);
        using var expected = Render(65);
        Assert.Equal(Ink(expected), Ink(actual));
    }
    [Fact]
    public void HorizontalTabUsesPitchAtDefinitionTime()
    {
        using var actual = Render(27, (byte)'D', 8, 0, 27, (byte)'M', 9, 27, (byte)'K', 1, 0, 128);
        var ink = Ink(actual);
        Assert.InRange(ink.Min(p => p.X), 193, 195); // 0.1in + 8 pica cells.
    }
    [Fact]
    public void UnknownCommandStopsBeforeTrailingText()
    {
        using var r = Render(27, (byte)'z', 65, 66);
        Assert.Empty(r.Pages);
        Assert.Contains(r.Diagnostics, d => d.Code == "FX_UNKNOWN_ESC" && d.IsError && d.Offset == 0);
    }
    [Fact]
    public void TruncatedGraphicsReportsCommandOffset()
    {
        using var r = Render(27, (byte)'K', 2, 0, 128);
        Assert.Contains(r.Diagnostics, d => d.Code == "FX_TRUNCATED" && d.Offset == 0);
    }
    [Fact]
    public void StylesChangeRaster()
    {
        using var normal = Render(65);
        using var emphasized = Render(27, (byte)'E', 65);
        Assert.True(Ink(emphasized).Length > Ink(normal).Length);
    }
    [Fact]
    public void StrictRejectsUnknownCommand()
    {
        Assert.Throws<InvalidDataException>(() => PrinterInterpreter.Render(new MemoryStream([27, (byte)'z']), new(PrinterKind.Fx80, Strict: true)));
    }
}
