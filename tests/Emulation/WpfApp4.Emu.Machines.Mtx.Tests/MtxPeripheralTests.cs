using WpfApp4.Emu.Machines.Mtx;
using Xunit;

namespace WpfApp4.Emu.Machines.Mtx.Tests;

public sealed class MtxPeripheralTests
{
    [Fact]
    public void CassetteStopsAndRestoresPulsePosition()
    {
        MtxTape tape = new([0x48, 0x03, 0x90, 0x06], true);
        int pulses = 0;
        tape.Advance(1, () => pulses++);
        Assert.Equal(1, pulses);
        MtxTapeSnapshot state = tape.Capture();
        tape.Playing = false;
        tape.Advance(10000, () => pulses++);
        Assert.Equal(1, pulses);
        tape.Restore(state);
        tape.Advance(0x348, () => pulses++);
        Assert.Equal(2, pulses);
    }

    [Fact]
    public void WaveCassetteClocksTransitionsAndRestoresPosition()
    {
        byte[] wave = [
            0x52, 0x49, 0x46, 0x46, 40, 0, 0, 0, 0x57, 0x41, 0x56, 0x45,
            0x66, 0x6d, 0x74, 0x20, 16, 0, 0, 0, 1, 0, 1, 0,
            0xa0, 0x0f, 0, 0, 0xa0, 0x0f, 0, 0, 1, 0, 8, 0,
            0x64, 0x61, 0x74, 0x61, 4, 0, 0, 0, 0, 255, 0, 255];
        MtxTape tape = new(wave, false, true);
        int pulses = 0;
        tape.Advance(1000, () => pulses++);
        Assert.Equal(1, pulses);
        MtxTapeSnapshot state = tape.Capture();
        tape.Advance(2000, () => pulses++);
        Assert.Equal(3, pulses);
        tape.Restore(state);
        tape.Advance(2000, () => pulses++);
        Assert.Equal(5, pulses);
    }

    [Fact]
    public void DartTransmitsThroughChannelARegisters()
    {
        MtxBus bus = new();
        List<byte> bytes = [];
        bus.SerialTransmitted += bytes.Add;
        bus.Out(0x0e, 5);
        bus.Out(0x0e, 0x08);
        bus.Out(0x0c, 0x41);
        Assert.Equal(0x41, Assert.Single(bytes));
    }

    [Fact]
    public void SdxExposesDriveControlOnlyWhenInstalled()
    {
        MtxBus bus = new();
        Assert.Equal(0xff, bus.In(0x14));
        bus.SetSdxRom(new byte[8192]);
        bus.Out(0x14, 0x0f);
        Assert.Equal(0x10, bus.In(0x14) & 0x1f);
        bus.Out(0, 0x50);
        Assert.Equal(0, bus.Read(0x2000));
    }
}
