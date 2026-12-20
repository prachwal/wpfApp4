using Xunit;

namespace WpfApp4.Emu.Machines.Atom.Tests;

public sealed class AtomFdc8271Tests
{
    [Fact]
    public void ReadSectorRequestsEachByteAndCompletesWithInterrupt()
    {
        byte[] bytes = new byte[102400];
        bytes[256] = 0xA5;
        AtomFdc8271 fdc = new();
        fdc.Reset();
        fdc.Insert(0, new AtomSsdImage(bytes, true));
        fdc.Write(0, 0x53);
        fdc.Write(1, 0);
        fdc.Write(1, 1);
        fdc.Write(1, 0x21);
        Assert.Equal(0x80, fdc.Read(0));
        fdc.Advance(64);
        Assert.Equal(0x8C, fdc.Read(0));
        Assert.Equal(0xA5, fdc.Read(4));
        for (int i = 1; i < 256; i++) { fdc.Advance(64); _ = fdc.Read(4); }
        Assert.Equal(0x18, fdc.Read(0));
        Assert.Equal(0, fdc.Read(1));
        Assert.False(fdc.Interrupt);
    }

    [Fact]
    public void WriteSectorResumesFromSnapshot()
    {
        AtomSsdImage disk = new(new byte[102400], true);
        AtomFdc8271 fdc = new();
        fdc.Reset();
        fdc.Insert(0, disk);
        fdc.Write(0, 0x4B);
        fdc.Write(1, 0);
        fdc.Write(1, 0);
        fdc.Write(1, 0x21);
        fdc.Advance(64);
        fdc.Write(4, 0x11);
        AtomFdcState state = fdc.CaptureState();
        AtomFdc8271 restored = new();
        restored.Insert(0, disk);
        restored.RestoreState(state);
        for (int i = 1; i < 256; i++) { restored.Advance(64); restored.Write(4, 0x22); }
        Assert.Equal(0x11, disk.ReadSector(0, 0, 0).Span[0]);
        Assert.Equal(0x22, disk.ReadSector(0, 0, 0).Span[255]);
        Assert.True(disk.Dirty);
    }

    [Fact]
    public void BusMapsDosAndControllerOnlyWhenAttached()
    {
        AtomBus bus = new();
        bus.Write(0x0A00, 0x55);
        Assert.Equal(0x55, bus.Read(0x0A00));
        byte[] rom = new byte[4096];
        rom[0] = 0x42;
        bus.AttachDiskController(rom);
        Assert.Equal(0x42, bus.Read(0xE000));
        Assert.Equal(0, bus.Read(0x0A00));
    }
}
