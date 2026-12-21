using WpfApp4.Emu.Machines.BbcMicro;
using Xunit;

namespace WpfApp4.Emu.Machines.BbcMicro.Tests;

public sealed class BbcCassetteUefTests
{
    [Fact]
    public void RecordedBytesAndCarrierPlayBackFromUef()
    {
        BbcMicroBus bus = new();
        bus.StartTapeRecording();
        bus.Write(0xfe08, 0x15); // 8N1, divide by 16
        bus.Write(0xfe10, 0x85);
        bus.Advance(100_000);
        bus.Write(0xfe09, 0x2a);
        bus.Advance(2000);
        Assert.NotEqual(0, bus.Read(0xfe08) & 2);
        bus.Write(0xfe09, 0x41);
        Assert.Equal(0, bus.Read(0xfe08) & 2);
        bus.Advance(40_000);
        Assert.NotEqual(0, bus.Read(0xfe08) & 2);
        bus.Advance(20_000);
        bus.TapeRecorder.Stop();
        bus.UefRecorder.Stop();

        BbcUefTape tape = BbcUefTape.Parse(bus.UefRecorder.ToUef());
        List<byte> bytes = [];
        int carriers = 0;
        tape.Playing = true;
        tape.Advance(1_000_000, bytes.Add, () => carriers++);
        Assert.Equal(new byte[] { 0x2a, 0x41 }, bytes);
        Assert.Equal(2, carriers);
        Assert.False(tape.Playing);
    }

    [Fact]
    public void MotorAndSerialSelectionAndSnapshotControlRecording()
    {
        BbcMicroBus bus = new();
        bus.StartTapeRecording();
        bus.Write(0xfe08, 0x15);
        bus.Advance(1000);
        bus.Write(0xfe09, 0x11); // motor off
        bus.Write(0xfe10, 0xc5);
        bus.Advance(1000);
        bus.Write(0xfe09, 0x22); // RS-423
        Assert.Equal(0, bus.UefRecorder.Capture().Cycles);
        Assert.Empty(bus.UefRecorder.Capture().Frames);

        bus.Write(0xfe10, 0x85);
        bus.Advance(100_000);
        bus.Write(0xfe09, 0x33);
        bus.Advance(100);
        var state = bus.CaptureState();
        bus.Advance(30_000);
        byte[] first = bus.UefRecorder.ToUef();
        bus.RestoreState(state);
        Assert.Equal(0, bus.Read(0xfe08) & 2);
        bus.Advance(30_000);
        Assert.Equal(first, bus.UefRecorder.ToUef());
    }

    [Fact]
    public void TxInterruptFollowsDataRegisterAvailability()
    {
        BbcMicroBus bus = new();
        bus.Write(0xfe10, 0x85);
        bus.Write(0xfe08, 0x35);
        Assert.Equal(0x82, bus.Read(0xfe08) & 0x82);
        bus.Write(0xfe09, 0x41);
        Assert.Equal(0, bus.Read(0xfe08) & 0x82);
        bus.Advance(2000);
        Assert.Equal(0x82, bus.Read(0xfe08) & 0x82);
        bus.Write(0xfe09, 0x42);
        Assert.Equal(0, bus.Read(0xfe08) & 0x82);
        bus.Advance(17_000);
        Assert.Equal(0x82, bus.Read(0xfe08) & 0x82);
    }

    [Fact]
    public void DefinedFormatAndBaudArePreservedInUef()
    {
        BbcMicroBus bus = new();
        bus.StartTapeRecording();
        bus.Write(0xfe10, 0x86);
        bus.Write(0xfe08, 0x12); // 8N2, divide by 64
        bus.Write(0xfe09, 0x5a);
        bus.Advance(100_000);
        BbcUefTape tape = BbcUefTape.Parse(bus.UefRecorder.ToUef());
        List<byte> bytes = [];
        tape.Playing = true;
        tape.Advance(70_000, bytes.Add, () => { });
        Assert.Empty(bytes);
        tape.Advance(10_000, bytes.Add, () => { });
        Assert.Equal((byte)0x5a, Assert.Single(bytes));
    }
}
