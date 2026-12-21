using WpfApp4.Emu.Machines.Mtx;
using WpfApp4.Emu.Devices.Fdc;
using Xunit;

namespace WpfApp4.Emu.Machines.Mtx.Tests;

public sealed class MtxPeripheralTests
{
    [Fact]
    public void TextPulsesMatrixAndRejectsUnsupportedInputAtomically()
    {
        MtxBus bus = new();
        bus.Out(0x05, 0xdf); // Row 5: A.
        Assert.False(bus.TypeText("A\u0001"));
        bus.Advance(MtxBus.CyclesPerFrame);
        Assert.Equal(0xff, bus.In(0x05));
        Assert.True(bus.TypeText("A\""));
        bus.Advance(MtxBus.CyclesPerFrame);
        Assert.Equal(0xfe, bus.In(0x05));
        bus.Advance(2L * MtxBus.CyclesPerFrame);
        Assert.Equal(0xff, bus.In(0x05));
        bus.Advance(2L * MtxBus.CyclesPerFrame);
        bus.Out(0x05, 0xfd); // Row 1: shifted 2.
        Assert.Equal(0xfd, bus.In(0x05));
        bus.Out(0x05, 0xbf); // Row 6: shift.
        Assert.Equal(0xfe, bus.In(0x05));
        bus.Reset();
        Assert.Equal(0xff, bus.In(0x05));
    }

    [Fact]
    public void SerialChannelsAndRecordedMotorIntervalsAreIndependent()
    {
        MtxBus bus = new();
        List<byte> a = [], b = [];
        bus.SerialTransmitted += a.Add;
        bus.SerialTransmittedB += b.Add;
        bus.Out(0x0e, 5); bus.Out(0x0e, 8);
        bus.Out(0x0f, 5); bus.Out(0x0f, 8);
        bus.Out(0x0c, 0x41); bus.Out(0x0d, 0x42);
        Assert.Equal(0x41, Assert.Single(a));
        Assert.Equal(0x42, Assert.Single(b));
        Assert.True(bus.ReceiveSerial(0x11));
        Assert.True(bus.ReceiveSerialB(0x22));
        Assert.Equal(0x11, bus.In(0x0c));
        Assert.Equal(0x22, bus.In(0x0d));

        bus.TapeRecorder.Start();
        bus.Out(0x03, 1); bus.Advance(1000);
        bus.Out(0x1f, 0xaa); bus.Advance(1000);
        bus.Out(0x03, 0); bus.Advance(1000);
        bus.Out(0x1f, 0x55); bus.Advance(1000);
        var state = bus.CaptureState();
        Assert.Equal(2000, state.Recording!.Cycles);
        Assert.Equal(2, state.Recording.Edges.Length);
        bus.TapeRecorder.Stop();
        bus.RestoreState(state);
        Assert.True(bus.TapeRecorder.IsRecording);
    }
    private sealed class TestDisk(byte[] sector, bool writable = false) : IDiskImage
    {
        public int Tracks => 40;
        public int Sides => 1;
        public int SectorsPerTrack => 10;
        public int SectorSize => 256;
        public bool IsWritable => writable;
        public ReadOnlyMemory<byte> ReadSector(int track, int side, int number) =>
            track == 0 && side == 0 && number == 1 ? sector : throw new ArgumentOutOfRangeException(nameof(number));
        public void WriteSector(int track, int side, int number, ReadOnlySpan<byte> data)
        {
            if (!writable || track != 0 || side != 0 || number != 1) throw new InvalidOperationException();
            data.CopyTo(sector);
        }
    }

    [Fact]
    public void CpuWritesSelectedSdxSector()
    {
        byte[] program = [
            0x3e, 0x0c, 0xd3, 0x14, 0x3e, 0x01, 0xd3, 0x12,
            0x21, 0x00, 0xc0, 0x06, 0x00, 0x3e, 0xa0, 0xd3, 0x10,
            0xdb, 0x14, 0x07, 0x30, 0xfb, 0x7e, 0xd3, 0x13, 0x23, 0x10, 0xf5, 0x76];
        MtxMachine machine = MtxMachine.Create(osRom: program);
        machine.Bus.SetSdxRom(new byte[8192]);
        byte[] sector = new byte[256];
        machine.Bus.InsertDisk(0, new TestDisk(sector, true));
        for (int i = 0; i < 256; i++) machine.Bus.Write((ushort)(0xc000 + i), (byte)(i ^ 0xa5));
        machine.Machine.Run(2_000_000, CancellationToken.None);
        Assert.Equal(Enumerable.Range(0, 256).Select(i => (byte)(i ^ 0xa5)), sector);
    }

    [Fact]
    public void CpuReadsSelectedSdxDiskSectorThroughMappedPorts()
    {
        byte[] program = [
            0x3E, 0x0D, 0xD3, 0x14, 0x3E, 0x01, 0xD3, 0x12,
            0x21, 0x00, 0xC0, 0x06, 0x00, 0x3E, 0x80, 0xD3, 0x10,
            0xDB, 0x14, 0x07, 0x30, 0xFB, 0xDB, 0x13, 0x77, 0x23, 0x10, 0xF5,
            0xDB, 0x14, 0xE6, 0x40, 0x28, 0xFA, 0x32, 0x00, 0xC1,
            0xDB, 0x10, 0x32, 0x01, 0xC1, 0x76];
        byte[] expected = Enumerable.Range(0, 256).Select(i => (byte)(i ^ 0xA5)).ToArray();
        MtxMachine machine = MtxMachine.Create(osRom: program);
        machine.Bus.SetSdxRom(new byte[8192]);
        machine.Bus.InsertDisk(0, new TestDisk(new byte[256]));
        machine.Bus.InsertDisk(1, new TestDisk(expected));
        machine.Machine.Run(2_000_000, CancellationToken.None);
        Assert.Equal(expected, Enumerable.Range(0xC000, 256).Select(a => machine.Bus.Read((ushort)a)));
        Assert.Equal(0x40, machine.Bus.Read(0xC100));
        Assert.Equal(0, machine.Bus.Read(0xC101) & 0x1D);
        Assert.Equal(0, machine.Bus.In(0x14) & 0xC0);
    }

    [Fact]
    public void CassetteStopsAndRestoresPulsePosition()
    {
        MtxTape tape = new([0x48, 0x03, 0x90, 0x06], true);
        tape.SetMotor(true);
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
        tape.SetMotor(true);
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
    public void CpuRecordsAndReadsWaveThroughCtc()
    {
        byte[] writerProgram = [0x3e, 0xaa, 0xd3, 0x1f, 0x3e, 1, 0xd3, 3, 0x3e, 0, 0xd3, 3, 0x76];
        var writer = MtxMachine.Create(osRom: writerProgram);
        writer.Bus.TapeRecorder.Start();
        void WriteStep() => writer.Bus.Advance(writer.Cpu.Step().Cycles);
        WriteStep(); WriteStep();
        writer.Bus.Advance(1000);
        WriteStep(); WriteStep();
        writer.Bus.Advance(5000);
        WriteStep(); WriteStep();
        writer.Bus.Advance(5000);
        writer.Bus.TapeRecorder.Stop();

        byte[] readerProgram = [0x3e, 0x47, 0xd3, 0x0b, 0x3e, 0x80, 0xd3, 0x0b,
            0x3e, 0xaa, 0xd3, 0x1f, 0xdb, 0x0b, 0x32, 0x00, 0xc0, 0x76];
        var reader = MtxMachine.Create(osRom: readerProgram);
        reader.Bus.SetTape(new MtxTape(writer.Bus.TapeRecorder.ToWave(MtxBus.ClockHz), false, true));
        void ReadStep() => reader.Bus.Advance(reader.Cpu.Step().Cycles);
        for (int i = 0; i < 6; i++) ReadStep();
        reader.Bus.Advance(12000);
        ReadStep(); ReadStep();
        Assert.Equal(0x7e, reader.Bus.Read(0xc000));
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
