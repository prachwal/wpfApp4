using Xunit;

namespace WpfApp4.Emu.Machines.Atom.Tests;

public sealed class AtomFdc8271Tests
{
    [Fact]
    public void CpuReadsWholeSectorThroughMappedControllerAndReceivesNmi()
    {
        byte[] mos = new byte[4096];
        mos[0] = 0x48; mos[1] = 0xA9; mos[2] = 0xA5; // PHA; LDA #$A5
        mos[3] = 0x8D; mos[4] = 0x00; mos[5] = 0x22; // STA $2200
        mos[6] = 0x68; mos[7] = 0x40; // PLA; RTI
        mos[0xFFA] = 0x00; mos[0xFFB] = 0xF0;
        mos[0xFFC] = 0x00; mos[0xFFD] = 0x10;
        var machine = AtomMachine.Create(basicRom: mos);
        machine.Bus.AttachDiskController(new byte[4096]);
        byte[] disk = new byte[102400];
        for (int i = 0; i < 256; i++) disk[i] = (byte)i;
        machine.Bus.Fdc!.Insert(0, new AtomSsdImage(disk, true));
        byte[] program = [
            0xA9, 0x53, 0x8D, 0x00, 0x0A, // READ DATA
            0xA9, 0x00, 0x8D, 0x01, 0x0A, 0x8D, 0x01, 0x0A,
            0xA9, 0x21, 0x8D, 0x01, 0x0A, 0xA2, 0x00,
            0xAD, 0x00, 0x0A, 0x29, 0x04, 0xF0, 0xF9, // wait for request
            0xAD, 0x04, 0x0A, 0x9D, 0x00, 0x20, 0xE8, 0xD0, 0xF0,
            0xAD, 0x00, 0x0A, 0x8D, 0x00, 0x21,
            0xAD, 0x01, 0x0A, 0x8D, 0x01, 0x21,
            0xA9, 0xA5, 0x8D, 0x02, 0x21, 0x4C, 0x37, 0x10];
        machine.Bus.LoadProgram(program, 0x1000);
        for (int i = 0; i < 20 && machine.Bus.Read(0x2102) != 0xA5; i++) machine.StepFrame();
        Assert.Equal(0xA5, machine.Bus.Read(0x2102));
        Assert.Equal(disk[..256], Enumerable.Range(0x2000, 256).Select(a => machine.Bus.Read((ushort)a)).ToArray());
        Assert.Equal(0x18, machine.Bus.Read(0x2100));
        Assert.Equal(0, machine.Bus.Read(0x2101));
        Assert.Equal(0xA5, machine.Bus.Read(0x2200));
    }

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
