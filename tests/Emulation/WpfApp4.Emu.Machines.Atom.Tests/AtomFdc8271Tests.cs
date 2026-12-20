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
    public void FormatTrackConsumesIdsAndResumesFromSnapshot()
    {
        AtomSsdImage disk = new(new byte[102400], true);
        AtomFdc8271 fdc = new();
        fdc.Insert(0, disk);
        SendCommand(fdc, 0x63, 1, 21, 0x2A, 0, 16);
        SendData(fdc, 1, 0);
        AtomFdc8271 restored = new();
        restored.Insert(0, disk);
        restored.RestoreState(fdc.CaptureState());
        SendData(restored, 9, 1);
        for (byte sector = 0; sector < 9; sector++)
            SendData(restored, 1, 0, sector, 1);
        Assert.Equal(0x18, restored.Read(0));
        Assert.Equal(0, restored.Read(1));
        for (int sector = 0; sector < 10; sector++)
            Assert.All(disk.ReadSector(1, 0, sector).ToArray(), value => Assert.Equal(0xE5, value));
        Assert.Equal(0, disk.ReadSector(0, 0, 0).Span[0]);
    }

    [Fact]
    public void FormatTrackRejectsWriteProtectedDiskBeforeRequestingData()
    {
        AtomFdc8271 fdc = new();
        fdc.Insert(0, new AtomSsdImage(new byte[102400], false));
        SendCommand(fdc, 0x63, 0, 21, 0x2A, 0, 16);
        Assert.Equal(0x18, fdc.Read(0));
        Assert.Equal(0x12, fdc.Read(1));
    }

    [Theory]
    [InlineData(0x40, 0x02, 0xA5, 2)]
    [InlineData(0x44, 0x42, 0xA4, 4)]
    [InlineData(0x40, 0x82, 0xA6, 4)]
    [InlineData(0x40, 0x02, 0xA6, 0)]
    public void ScanResumesRepeatedKeyFieldsAndUsesSectorStep(byte opcode, byte mode, byte key, int result)
    {
        byte[] bytes = new byte[102400];
        if (mode == 0x82) Array.Fill(bytes, (byte)0xFE);
        bytes[256] = key;
        bytes[257] = 0xBC;
        bytes[514] = 0xA5;
        bytes[515] = 0xBC;
        AtomFdc8271 fdc = new();
        AtomSsdImage disk = new(bytes, false);
        fdc.Insert(0, disk);
        SendCommand(fdc, opcode, 0, 0, 0x22, mode, 2);
        SendData(fdc, key);
        AtomFdcState state = fdc.CaptureState();
        fdc = new();
        fdc.Insert(0, disk);
        fdc.RestoreState(state);
        SendData(fdc, 0xBC);
        for (int i = 1; i < 256 && (fdc.Read(0) & 0x80) != 0; i++)
            SendData(fdc, key, 0xBC);
        Assert.Equal(0x18, fdc.Read(0));
        Assert.Equal(result, fdc.Read(1));
        if (result == 0) return;
        SendCommand(fdc, 0x7D, 0x06);
        Assert.Equal(2, fdc.Read(1));
        SendCommand(fdc, 0x7D, 0x13);
        Assert.Equal(125, fdc.Read(1));
        SendCommand(fdc, 0x7D, 0x14);
        Assert.Equal(1, fdc.Read(1));
    }

    [Theory]
    [InlineData(0, 256, 1, 0)]
    [InlineData(1, 1, 128, 1)]
    [InlineData(2, 2, 127, 1)]
    public void ScanLatchesCountersBeforeTheFinalMatchedByte(byte parameter, int length, int lsb, int msb)
    {
        AtomFdc8271 fdc = new();
        fdc.Insert(0, new AtomSsdImage(new byte[102400], false));
        SendCommand(fdc, 0x40, 0, 0, 0x21, 1, parameter);
        SendData(fdc, new byte[length]);
        Assert.Equal(2, fdc.Read(1));
        SendCommand(fdc, 0x7D, 0x13);
        Assert.Equal(lsb, fdc.Read(1));
        SendCommand(fdc, 0x7D, 0x14);
        Assert.Equal(msb, fdc.Read(1));
    }

    [Fact]
    public void ScanDiscardsIncompleteFieldsAtSectorBoundaries()
    {
        byte[] bytes = new byte[102400];
        bytes[255] = bytes[256] = bytes[257] = 0xA5;
        bytes[259] = bytes[260] = bytes[261] = 0xA5;
        AtomFdc8271 fdc = new();
        fdc.Insert(0, new AtomSsdImage(bytes, false));
        SendCommand(fdc, 0x40, 0, 0, 0x22, 1, 3);
        SendData(fdc, Enumerable.Repeat((byte)0xA5, 262).ToArray());
        Assert.Equal(2, fdc.Read(1));
        SendCommand(fdc, 0x7D, 0x06);
        Assert.Equal(1, fdc.Read(1));
        SendCommand(fdc, 0x7D, 0x13);
        Assert.Equal(123, fdc.Read(1));
    }

    private static void SendCommand(AtomFdc8271 fdc, byte command, params byte[] parameters)
    {
        fdc.Write(0, command);
        foreach (byte value in parameters) fdc.Write(1, value);
    }

    private static void SendData(AtomFdc8271 fdc, params byte[] data)
    {
        foreach (byte value in data)
        {
            fdc.Advance(64);
            Assert.Equal(0x8C, fdc.Read(0));
            fdc.Write(4, value);
        }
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
