namespace WpfApp4.Emu.Devices.Printers.Tests;

public sealed class PrintCaptureTests
{
    [Fact]
    public void AddsBytesAndReturnsACopy()
    {
        var capture = new PrintCapture(2);

        capture.Add(0x41);
        capture.Add([0x42, 0x43]);
        byte[] data = capture.ToArray();
        data[0] = 0;

        Assert.Equal(2, capture.Count);
        Assert.True(capture.Overflowed);
        Assert.Equal(new byte[] { 0x41, 0x42 }, capture.ToArray());
    }

    [Fact]
    public void ClearResetsDataAndOverflow()
    {
        var capture = new PrintCapture(1);
        capture.Add([1, 2]);

        capture.Clear();

        Assert.Equal(0, capture.Count);
        Assert.False(capture.Overflowed);
        Assert.Empty(capture.ToArray());
    }

    [Fact]
    public async Task ConcurrentAddsRespectTheLimit()
    {
        var capture = new PrintCapture(500);

        await Parallel.ForEachAsync(Enumerable.Range(0, 1000), (value, _) =>
        {
            capture.Add((byte)value);
            return ValueTask.CompletedTask;
        });

        Assert.Equal(500, capture.Count);
        Assert.True(capture.Overflowed);
    }

    [Fact]
    public void RenderPagesMatchesIecPrinterForACharacterPrinter()
    {
        byte[] data = "HELLO\r"u8.ToArray();
        var capture = new PrintCapture();
        capture.Add(data);
        var iec = new IecPrinter(4, PrinterKind.Mps801);
        iec.OpenForHostWrite(0, openCommand: false);
        foreach (byte value in data) iec.Write(value);
        iec.CloseChannel();

        var fromCapture = Assert.Single(capture.RenderPages(PrinterProfiles.Find("mps801")!, dpi: 72));
        var fromIec = Assert.Single(iec.RenderPages(dpi: 72));

        Assert.Equal(fromIec.Png, fromCapture.Png);
    }

    [Fact]
    public void RenderingCanFilterInputWithoutChangingRawBytes()
    {
        var capture = new PrintCapture();
        capture.Add("A\rB\r"u8);

        Assert.NotEmpty(capture.RenderPages(PrinterProfiles.Find("fx80")!, dpi: 72, filter: new LineEndingFilter()));
        Assert.Equal("A\rB\r"u8.ToArray(), capture.ToArray());
    }
}
