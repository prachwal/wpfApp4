using Xunit;

namespace WpfApp4.Emu.Machines.SordM5.Tests;

public sealed class SordM5PeripheralTests
{
    [Fact]
    public void PrinterStrobeCapturesLatchedData()
    {
        SordM5Bus bus = new();
        byte? printed = null;
        bus.PrinterByteWritten = b => printed = b;
        bus.Out(0x40, 0x41);
        bus.Out(0x50, 1);
        Assert.Null(printed);
        bus.Out(0x50, 0);
        Assert.Equal((byte)0x41, printed);
    }

    [Fact]
    public void CassetteResumesFromSnapshot()
    {
        SordM5CassetteDeck deck = new();
        byte[] image = new byte[20];
        "SORDM5"u8.CopyTo(image);
        image[16] = (byte)'D';
        image[17] = 1;
        deck.Load(image);
        deck.Play();
        deck.Advance(SordM5Bus.ClockHz + 1000);
        SordM5CassetteDeck restored = new();
        restored.Restore(deck.Capture());
        deck.Advance(1000);
        restored.Advance(1000);
        Assert.Equal(deck.Capture().PulseIndex, restored.Capture().PulseIndex);
        Assert.Equal(deck.Level, restored.Level);
    }
}
