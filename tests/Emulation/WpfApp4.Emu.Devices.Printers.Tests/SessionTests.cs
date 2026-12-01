using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Devices.Printers.Tests;

public class SessionTests
{
    [Theory]
    [InlineData(PrinterKind.Fx80, 1)]
    [InlineData(PrinterKind.Fx80, 3)]
    [InlineData(PrinterKind.Fx80, 4096)]
    [InlineData(PrinterKind.Mps801, 1)]
    [InlineData(PrinterKind.Mps801, 3)]
    [InlineData(PrinterKind.Mps801, 4096)]
    public void ChunkBoundariesDoNotChangeOutput(PrinterKind kind, int size)
    {
        byte[] data = kind == PrinterKind.Fx80
            ? [65, 27, (byte)'K', 3, 0, 128, 64, 32, 13, 10, 66]
            : [65, 13, 8, 27, 16, 0, 30, 26, 3, 129, 15, 66];
        var options = new RenderOptions(kind, Dpi: 72);
        using var expected = PrinterInterpreter.Render(new MemoryStream(data), options);
        using var session = new PrinterSession(options);
        for (int i = 0; i < data.Length; i += size) session.Feed(data.AsSpan(i, Math.Min(size, data.Length - i)));
        using var actual = session.Complete();
        Assert.Equal(expected.Pages.Count, actual.Pages.Count);
        for (int i = 0; i < expected.Pages.Count; i++)
        {
            Assert.Equal(expected.Pages[i].ToPng(), actual.Pages[i].ToPng());
        }
        Assert.Equal(expected.Diagnostics, actual.Diagnostics);
        Assert.Throws<InvalidOperationException>(() => session.Complete());
    }
}
