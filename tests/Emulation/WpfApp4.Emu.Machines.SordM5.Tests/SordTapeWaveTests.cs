using WpfApp4.Emu.Machines.SordM5;
using WpfApp4.Emu.Runtime;
using Xunit;

namespace WpfApp4.Emu.Machines.SordM5.Tests;

public sealed class SordTapeWaveTests
{
    [Fact]
    public void CassetteTimingCounterRestoresWithoutSerialExpansion()
    {
        var bus = new SordM5Bus();
        bus.Out(1, 0x07);
        bus.Out(1, 80);
        bus.Advance(320);
        var state = bus.CaptureState();
        byte before = bus.In(1);
        bus.Advance(160);
        byte after = bus.In(1);
        Assert.NotEqual(before, after);
        bus.RestoreState(state);
        Assert.Equal(before, bus.In(1));
        bus.Advance(160);
        Assert.Equal(after, bus.In(1));
    }

    [Fact]
    public void CpuExecutesProgramRecoveredFromRecordedWave()
    {
        byte[] payload = [0x3e, 0x42, 0x32, 0x00, 0x70, 0x76];
        List<byte> writerCode = [];
        foreach (byte value in payload)
        {
            for (int bit = 0; bit < 8; bit++)
            {
                bool highFrequency = (value & (1 << bit)) != 0;
                int pulses = highFrequency ? 4 : 2;
                for (int pulse = 0; pulse < pulses; pulse++)
                {
                    // OUT edges are 568 or 1136 Z80 cycles apart (one 1575 Hz bit).
                    writerCode.AddRange([0x3e, (byte)(2 | (pulse % 2 == 0 ? 1 : 0)), 0xd3, 0x50,
                        0x06, (byte)(highFrequency ? 40 : 84), 0x10, 0xfe]);
                    for (int nop = 0; nop < (highFrequency ? 7 : 6); nop++) writerCode.Add(0);
                }
            }
        }
        writerCode.Add(0x76);
        byte[] writerRom = new byte[8192];
        writerCode.CopyTo(writerRom);
        var writer = SordM5Machine.Create(writerRom);
        writer.Bus.Out(0x50, 2);
        writer.Bus.TapeRecorder.Start();
        for (int step = 0; step < 100_000 && !writer.Cpu.Halted; step++) writer.Bus.Advance(writer.Cpu.Step().Cycles);
        Assert.True(writer.Cpu.Halted);
        writer.Bus.Advance(7);
        writer.Bus.TapeRecorder.Stop();

        List<byte> readerCode = [];
        for (int index = 0; index < payload.Length; index++)
        {
            readerCode.AddRange([0x16, 0]); // LD D,0
            for (int bit = 0; bit < 8; bit++)
                readerCode.AddRange([0xdb, 0x50, 0xe6, 1, 0xee, 0, 0x0f, 0xcb, 0x1a]);
            readerCode.AddRange([0x7a, 0x32, (byte)index, 0x71]);
        }
        readerCode.AddRange([0xc3, 0x00, 0x71]);
        byte[] readerRom = new byte[8192];
        readerCode.CopyTo(readerRom);
        var reader = SordM5Machine.Create(readerRom);
        reader.Bus.Cassette.Load(writer.Bus.TapeRecorder.ToWave(SordM5Bus.ClockHz));
        reader.Bus.Cassette.Play();
        reader.Bus.Out(0x50, 2);
        long elapsed = 0;
        void Step()
        {
            int cycles = reader.Cpu.Step().Cycles;
            reader.Bus.Advance(cycles);
            elapsed += cycles;
        }
        for (int bit = 0; bit < payload.Length * 8; bit++)
        {
            if (bit % 8 == 0) Step();
            // Sample between the first high-frequency and low-frequency transitions.
            long sample = bit * 2272L + 807;
            reader.Bus.Advance(sample - elapsed);
            elapsed = sample;
            for (int instruction = 0; instruction < 5; instruction++) Step();
            if (bit % 8 == 7) { Step(); Step(); }
        }
        Assert.Equal(payload, Enumerable.Range(0x7100, payload.Length).Select(address => reader.Bus.Read((ushort)address)));
        for (int step = 0; step < 100 && !reader.Cpu.Halted; step++) Step();
        Assert.True(reader.Cpu.Halted);
        Assert.Equal(0x42, reader.Bus.Read(0x7000));
    }

    [Fact]
    public void CasStartBitsUseOneCycleAtTheirRespectiveFrequencies()
    {
        byte[] image = new byte[20];
        "SORDM5"u8.CopyTo(image);
        image[16] = (byte)'D';
        image[17] = 1;
        var deck = new SordM5CassetteDeck();
        deck.Load(image);
        deck.Play();

        int highCycles = SordM5Bus.ClockHz / 3150;
        int lowCycles = SordM5Bus.ClockHz / 1575;
        deck.Advance(SordM5Bus.ClockHz + 59L * 8 * highCycles);
        int start = deck.Capture().PulseIndex;
        deck.Advance(highCycles);
        Assert.Equal(start + 2, deck.Capture().PulseIndex);
        deck.Advance(lowCycles);
        Assert.Equal(start + 4, deck.Capture().PulseIndex);
    }

    [Fact]
    public void RestoringEmptyDeckEjectsCurrentTape()
    {
        var deck = new SordM5CassetteDeck();
        var empty = deck.Capture();
        var recorder = new CassetteSignalRecorder();
        recorder.Start();
        recorder.Advance(5000, true, true);
        deck.Load(recorder.ToWave(SordM5Bus.ClockHz));
        deck.Play();

        deck.Restore(empty);

        Assert.Empty(deck.Capture().Data);
        Assert.False(deck.Playing);
        Assert.False(deck.Level);
    }

    [Fact]
    public void RecordedWaveCanBeMountedAndRestored()
    {
        var recorder = new CassetteSignalRecorder();
        recorder.Start();
        recorder.Advance(1000, false, true);
        recorder.Advance(5000, true, true);
        recorder.Advance(5000, false, true);
        recorder.Stop();
        var bus = new SordM5Bus();
        bus.Cassette.Load(recorder.ToWave(SordM5Bus.ClockHz));
        bus.Cassette.Play();
        bus.Out(0x50, 2);
        bus.Advance(2000);
        Assert.Equal(1, bus.In(0x50) & 1);
        var state = bus.CaptureState();
        bus.Out(0x50, 0);
        bus.Advance(6000);
        Assert.Equal(1, bus.In(0x50) & 1);
        bus.Out(0x50, 2);
        bus.Advance(5000);
        Assert.Equal(0, bus.In(0x50) & 1);
        bus.RestoreState(state);
        Assert.Equal(1, bus.In(0x50) & 1);
        bus.Advance(5000);
        Assert.Equal(0, bus.In(0x50) & 1);
    }

    [Fact]
    public void RejectsTruncatedWave()
    {
        var deck = new SordM5CassetteDeck();
        Assert.Throws<InvalidDataException>(() => deck.Load("RIFFxxxxWAVEdata"u8));
    }

    [Fact]
    public void CpuReadsRecordedWaveIntoRam()
    {
        byte[] writerRom = new byte[8192];
        byte[] writerProgram = [0x3e, 2, 0xd3, 0x50, 0x3e, 3, 0xd3, 0x50, 0x3e, 2, 0xd3, 0x50, 0x76];
        writerProgram.CopyTo(writerRom, 0);
        var writer = SordM5Machine.Create(writerRom);
        writer.Bus.TapeRecorder.Start();
        void WriteStep() => writer.Bus.Advance(writer.Cpu.Step().Cycles);
        WriteStep(); WriteStep();
        writer.Bus.Advance(1000);
        WriteStep(); WriteStep();
        writer.Bus.Advance(5000);
        WriteStep(); WriteStep();
        writer.Bus.Advance(5000);
        writer.Bus.TapeRecorder.Stop();
        byte[] rom = new byte[8192];
        // Enable motor, read port bit into RAM, then read the next level.
        byte[] program = [0x3e, 2, 0xd3, 0x50, 0xdb, 0x50, 0xe6, 1, 0x32, 0x00, 0x70,
            0xdb, 0x50, 0xe6, 1, 0x32, 0x01, 0x70, 0x76];
        program.CopyTo(rom, 0);
        var machine = SordM5Machine.Create(rom);
        machine.Bus.Cassette.Load(writer.Bus.TapeRecorder.ToWave(SordM5Bus.ClockHz));
        machine.Bus.Cassette.Play();
        void Step()
        {
            var result = machine.Cpu.Step();
            machine.Bus.Advance(result.Cycles);
        }
        Step(); Step();
        machine.Bus.Advance(2000);
        Step(); Step(); Step();
        machine.Bus.Advance(5000);
        Step(); Step(); Step();
        Assert.Equal(0, machine.Bus.Read(0x7000));
        Assert.Equal(1, machine.Bus.Read(0x7001));
    }
}
