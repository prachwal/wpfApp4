using WpfApp4.Emu.Machines.Atom;
using Xunit;

namespace WpfApp4.Emu.Machines.Atom.Tests;

public sealed class AtomTapeRecordingTests
{
    [Fact]
    public void RecordsGateAndCarrierAndRestoresPosition()
    {
        AtomBus bus = new();
        bus.TapeRecorder.Start();
        bus.Write(0xb002, 0);
        bus.Advance(1000);
        Assert.False(bus.TapeRecorder.Capture().Edges[0].Level);
        bus.Write(0xb002, 1);
        bus.Advance(1000);
        Assert.True(bus.TapeRecorder.Capture().Edges[1].Level);
        var snapshot = bus.CaptureState();
        bus.Write(0xb002, 3);
        bus.Advance(1000);
        Assert.True(bus.TapeRecorder.Capture().Edges.Length > 3);
        bus.RestoreState(snapshot);
        Assert.Equal(2000, bus.TapeRecorder.Capture().Cycles);
        bus.TapeRecorder.Stop();
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(bus.TapeRecorder.ToWave(AtomBus.ClockHz), 0, 4));
    }

    [Fact]
    public void PpiBitSetResetControlsCassetteGate()
    {
        AtomBus bus = new();
        bus.TapeRecorder.Start();
        bus.Write(0xb003, 0x01);
        bus.Advance(1000);
        bus.Write(0xb003, 0x00);
        bus.Advance(1000);
        var edges = bus.TapeRecorder.Capture().Edges;
        Assert.True(edges[0].Level);
        Assert.False(edges[1].Level);
    }
}
