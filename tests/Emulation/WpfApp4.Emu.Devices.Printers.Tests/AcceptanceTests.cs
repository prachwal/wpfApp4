using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Devices.Printers.Tests;

public class AcceptanceTests
{
    private static RenderResult Render(PrinterKind kind, params byte[] bytes) =>
        PrinterInterpreter.Render(new MemoryStream(bytes), new RenderOptions(kind, Dpi: 216));

    private static (int X, int Y)[] Ink(PageBitmap bitmap)
    {
        var ink = new List<(int, int)>();
        for (var y = 0; y < bitmap.Height; y++)
            for (var x = 0; x < bitmap.Width; x++)
            {
                var c = bitmap.GetPixel(x, y);
                if (c.Red < 128 && c.Green < 128 && c.Blue < 128) ink.Add((x, y));
            }
        return ink.ToArray();
    }

    [Theory]
    [InlineData(PrinterKind.Mps801)]
    [InlineData(PrinterKind.Fx80)]
    public void EmptyInputProducesNoPage(PrinterKind kind)
    {
        using var result = Render(kind);
        Assert.Empty(result.Pages);
    }

    [Fact]
    public void FxFormFeedDoesNotAppendEmptyEofPage()
    {
        using var result = Render(PrinterKind.Fx80, (byte)'A', 12);
        Assert.Single(result.Pages);
        Assert.NotEmpty(Ink(result.Pages[0]));
    }

    [Fact]
    public void FxCancelRemovesPendingText()
    {
        using var result = Render(PrinterKind.Fx80, (byte)'A', 24);
        Assert.All(result.Pages, page => Assert.Empty(Ink(page)));
    }

    [Fact]
    public void FxDc1ResumesAfterDc3()
    {
        using var actual = Render(PrinterKind.Fx80, 19, (byte)'B', 17, (byte)'A');
        using var expected = Render(PrinterKind.Fx80, (byte)'A');
        Assert.Single(actual.Pages);
        Assert.Equal(Ink(expected.Pages[0]), Ink(actual.Pages[0]));
    }

    [Fact]
    public void FxGraphicsUsesMostSignificantBitAtTop()
    {
        using var top = Render(PrinterKind.Fx80, 27, (byte)'K', 1, 0, 128);
        using var bottom = Render(PrinterKind.Fx80, 27, (byte)'K', 1, 0, 1);
        var a = Ink(Assert.Single(top.Pages));
        var b = Ink(Assert.Single(bottom.Pages));
        Assert.NotEmpty(a);
        Assert.NotEmpty(b);
        // Seven pin steps at 1/72 inch, rendered at 216 DPI.
        Assert.InRange(b.Min(p => p.Y) - a.Min(p => p.Y), 20, 22);
    }

    [Fact]
    public void MpsGraphicsUsesLeastSignificantBitAtTop()
    {
        using var top = Render(PrinterKind.Mps801, 8, 129);
        using var bottom = Render(PrinterKind.Mps801, 8, 192);
        var a = Ink(Assert.Single(top.Pages));
        var b = Ink(Assert.Single(bottom.Pages));
        Assert.NotEmpty(a);
        Assert.NotEmpty(b);
        Assert.True(b.Min(p => p.Y) > a.Min(p => p.Y));
    }

    [Fact]
    public void MpsRepeatIsEquivalentToRepeatedGraphicsColumns()
    {
        using var actual = Render(PrinterKind.Mps801, 8, 26, 3, 129);
        using var expected = Render(PrinterKind.Mps801, 8, 129, 129, 129);
        Assert.NotEmpty(Ink(Assert.Single(expected.Pages)));
        Assert.Equal(Ink(Assert.Single(expected.Pages)), Ink(Assert.Single(actual.Pages)));
    }

    [Fact]
    public void MpsAbsolutePositionIsMeasuredInDots()
    {
        using var actual = Render(PrinterKind.Mps801, 8, 27, 16, 0, 60, 129);
        using var expected = Render(PrinterKind.Mps801, 8, 129);
        var a = Ink(Assert.Single(actual.Pages));
        var b = Ink(Assert.Single(expected.Pages));
        Assert.NotEmpty(a);
        Assert.NotEmpty(b);
        Assert.InRange(a.Min(p => p.X) - b.Min(p => p.X), 215, 217);
    }

    [Fact]
    public void FxLineFeedPreservesHorizontalPosition()
    {
        using var actual = Render(PrinterKind.Fx80, 27, (byte)'K', 1, 0, 128, 10,
            27, (byte)'K', 1, 0, 128);
        var ink = Ink(Assert.Single(actual.Pages));
        Assert.NotEmpty(ink);
        var topY = ink.Min(p => p.Y);
        var bottomY = ink.Max(p => p.Y);
        Assert.True(bottomY > topY + 20);
        var upper = ink.Where(p => p.Y < topY + 10).Min(p => p.X);
        var lower = ink.Where(p => p.Y > bottomY - 10).Min(p => p.X);
        Assert.InRange(lower - upper, 3, 4);
    }
}
