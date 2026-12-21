using Xunit;

namespace WpfApp4.Emu.Machines.SordM5.Tests;

public sealed class SordM5PeripheralTests
{
    [Fact]
    public void CpuWaitsForReadyAndSendsTextAndHighBitData()
    {
        byte[] rom = new byte[8192];
        byte[] program = [0xdb, 0x50, 0xe6, 2, 0x28, 0xfa,
            0x3e, 0x41, 0xd3, 0x40, 0x3e, 1, 0xd3, 0x50, 0xaf, 0xd3, 0x50,
            0x3e, 0xc1, 0xd3, 0x40, 0x3e, 1, 0xd3, 0x50, 0xaf, 0xd3, 0x50, 0x76];
        program.CopyTo(rom, 0);
        var machine = SordM5Machine.Create(rom);
        List<byte> output = [];
        machine.Bus.PrinterByteWritten = output.Add;
        machine.Machine.Run(200, CancellationToken.None);
        Assert.Empty(output);
        machine.Bus.PrinterReady = true;
        machine.Machine.Run(1000, CancellationToken.None);
        Assert.Collection(output, value => Assert.Equal(0x41, value), value => Assert.Equal(0xc1, value));
    }

    [Fact]
    public void PrinterReadyAndPendingStrobeSurviveRestore()
    {
        var bus = new SordM5Bus { PrinterReady = true };
        bus.Out(0x40, 0x41);
        bus.Out(0x50, 1);
        var state = bus.CaptureState();
        bus.Out(0x40, 0x42);
        bus.PrinterReady = false;
        bus.RestoreState(state);
        Assert.Equal(2, bus.In(0x50) & 2);
        byte? printed = null;
        bus.PrinterByteWritten = value => printed = value;
        bus.Out(0x50, 0);
        Assert.Equal((byte)0x41, printed);
        bus.Reset();
        Assert.Equal(2, bus.In(0x50) & 2);
        bus.PrinterReady = false;
        Assert.Equal(0, bus.In(0x50) & 2);
    }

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
