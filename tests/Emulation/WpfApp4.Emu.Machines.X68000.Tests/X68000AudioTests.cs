using WpfApp4.Emu.Machines.X68000;

namespace WpfApp4.Emu.Machines.X68000.Tests;

public sealed class X68000AudioTests
{
    [Fact]
    public void TimerAInterruptReachesMfpAndClearsOnRegisterWrite()
    {
        X68000Bus bus = CreateBus();
        bus.Mfp.Write(1, 0); bus.Mfp.Write(4, 8); bus.Mfp.Write(10, 8);
        WriteOpm(bus, 0x10, 0xFF); WriteOpm(bus, 0x11, 3); WriteOpm(bus, 0x14, 5);
        bus.Advance(160);
        Assert.Equal(1, bus.Read(0xE90001) & 1);
        Assert.Equal(0, bus.Mfp.GpipInput & 8);
        Assert.Equal(6, bus.InterruptLevel);
        WriteOpm(bus, 0x14, 0x10);
        Assert.Equal(0, bus.Read(0xE90001) & 1);
        Assert.NotEqual(0, bus.Mfp.GpipInput & 8);
    }

    [Fact]
    public void AdpcmDmaProducesAudioAndRestoresPlaybackPhase()
    {
        X68000Bus bus = CreateBus();
        bus.Write(0x20000, 0x77); bus.Write(0x20001, 0x88);
        bus.Write(0xE9A005, 0x08); // fastest rate, both channels
        uint dma = 0xE840C0;
        bus.Write(dma + 5, 2); bus.Write(dma + 6, 4);
        bus.Write(dma + 10, 0); bus.Write(dma + 11, 2);
        bus.Write(dma + 13, 2);
        bus.Write(dma + 7, 0x88);
        bus.Write(0xE92001, 2);
        bus.Advance(1000);
        X68000BusSnapshot snapshot = bus.Capture();
        bus.Advance(10000);
        short[] expected = new short[32]; Assert.Equal(32, bus.ReadAudioSamples(expected));
        Assert.Contains(expected, sample => sample != 0);
        Assert.Equal(3, bus.InterruptLevel);
        X68000Bus restored = CreateBus(); restored.Restore(snapshot); restored.Advance(10000);
        short[] actual = new short[32]; Assert.Equal(32, restored.ReadAudioSamples(actual));
        Assert.Equal(expected, actual);
        restored.Write(0xE92001, 1); Assert.Equal(0x80, restored.Read(0xE92001));
    }

    private static void WriteOpm(X68000Bus bus, byte register, byte value)
    { bus.Write(0xE90001, register); bus.Write(0xE90003, value); }
    private static X68000Bus CreateBus() => new(X68000Profile.All[0], new byte[X68000Profile.IplRomBytes], new byte[X68000Profile.CgRomBytes]);
}
