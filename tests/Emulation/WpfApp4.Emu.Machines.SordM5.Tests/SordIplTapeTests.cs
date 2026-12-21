using WpfApp4.Emu.Machines.SordM5;
using Xunit;

namespace WpfApp4.Emu.Machines.SordM5.Tests;

public sealed class SordIplTapeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BiosLoadsAndRunsGeneratedMachineCodeTape(bool wave)
    {
        string bios = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "sordm5", "bios.rom"));
        if (!File.Exists(bios)) return;

        // CAS layout follows z88dk src/appmake/m5.c. The payload is a test program.
        byte[] program = [0x3e, 0x42, 0x32, 0x00, 0x75, 0x76];
        List<byte> tape = CreateTape(program);

        var machine = SordM5Machine.Create(File.ReadAllBytes(bios));
        machine.Bus.Cassette.Load(wave ? CreateWave(tape) : tape.ToArray());
        machine.Bus.Cassette.Play();
        machine.Machine.Run(20_000_000, CancellationToken.None);
        var snapshot = machine.Capture();
        void RunUntilLoaded()
        {
            for (int i = 0; i < 130 && machine.Bus.Read(0x7500) != 0x42; i++)
                machine.Machine.Run(1_000_000, CancellationToken.None);
        }
        RunUntilLoaded();
        Assert.Equal(0x42, machine.Bus.Read(0x7500));
        machine.Restore(snapshot);
        Assert.NotEqual(0x42, machine.Bus.Read(0x7500));
        RunUntilLoaded();
        Assert.True(machine.Bus.Read(0x7500) == 0x42,
            $"PC={machine.Cpu.ProgramCounter:X4}, tape={machine.Bus.Cassette.Capture().PulseIndex}");
    }

    [Fact]
    public void MonitorRecordsTapeThatAnotherMonitorLoads()
    {
        string bios = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "sordm5", "bios.rom"));
        if (!File.Exists(bios)) return;
        byte[] rom = File.ReadAllBytes(bios);
        // Call MONITOR WTFID (15C3) and WATBL (15EB) after the host releases the wait loop.
        byte[] writerProgram = [0x3e, 1, 0x32, 0x00, 0x75, 0x3a, 0x01, 0x75, 0xb7, 0x28, 0xfa,
            0xf3, 0x21, 0x00, 0x76, 0xcd, 0xc3, 0x15, 0x21, 0x00, 0x77, 0x06, 6, 0x0e, 0x02,
            0xcd, 0xeb, 0x15, 0x3e, 0, 0xd3, 0x50, 0x3e, 0x42, 0x32, 0x02, 0x75, 0x76];
        var writer = SordM5Machine.Create(rom);
        writer.Bus.Cassette.Load(CreateTape(writerProgram).ToArray());
        writer.Bus.Cassette.Play();
        for (int i = 0; i < 150 && writer.Bus.Read(0x7500) != 1; i++)
            writer.Machine.Run(1_000_000, CancellationToken.None);
        Assert.Equal(1, writer.Bus.Read(0x7500));

        byte[] payload = [0x3e, 0x42, 0x32, 0x00, 0x79, 0x76];
        byte[] header = CreateTape(payload).Skip(18).Take(31).ToArray();
        header[11] = 0x78;
        header[15] = 0x78;
        for (int i = 0; i < header.Length; i++) writer.Bus.Write((ushort)(0x7600 + i), header[i]);
        for (int i = 0; i < payload.Length; i++) writer.Bus.Write((ushort)(0x7700 + i), payload[i]);
        writer.Bus.TapeRecorder.Start();
        writer.Bus.Write(0x7501, 1);
        for (int i = 0; i < 200 && writer.Bus.Read(0x7502) != 0x42; i++)
            writer.Machine.Run(1_000_000, CancellationToken.None);
        Assert.Equal(0x42, writer.Bus.Read(0x7502));
        writer.Bus.TapeRecorder.Stop();

        var reader = SordM5Machine.Create(rom);
        reader.Bus.Cassette.Load(writer.Bus.TapeRecorder.ToWave(SordM5Bus.ClockHz));
        reader.Bus.Cassette.Play();
        for (int i = 0; i < 150 && reader.Bus.Read(0x7900) != 0x42; i++)
            reader.Machine.Run(1_000_000, CancellationToken.None);
        Assert.True(reader.Bus.Read(0x7900) == 0x42, $"PC={reader.Cpu.ProgramCounter:X4}");
    }

    private static List<byte> CreateTape(byte[] program)
    {
        List<byte> tape = [.. "SORDM5"u8, .. new byte[10], (byte)'H', 31, 3,
            .. "TEST     "u8, 0x00, 0x74, (byte)program.Length, 0, 0x00, 0x74, .. new byte[15]];
        byte checksum = 0;
        for (int i = 18; i < tape.Count; i++) checksum = unchecked((byte)(checksum + tape[i]));
        tape.Add(checksum);
        tape.Add((byte)'D');
        tape.Add(0);
        checksum = 0;
        for (int i = 0; i < 256; i++)
        {
            byte value = i < program.Length ? program[i] : (byte)0;
            tape.Add(value);
            checksum = unchecked((byte)(checksum + value));
        }
        tape.Add(checksum);

        return tape;
    }

    private static byte[] CreateWave(List<byte> tape)
    {
        // 44.1 kHz gives exactly 14 or 28 samples per period.
        List<byte> samples = [];
        void Tone(bool bit)
        {
            int period = bit ? 14 : 28;
            for (int i = 0; i < period; i++) samples.Add(i < period / 2 ? (byte)192 : (byte)64);
        }
        samples.AddRange(Enumerable.Repeat((byte)128, 44100));
        for (int pos = 16; pos < tape.Count;)
        {
            byte type = tape[pos];
            int length = (tape[pos + 1] == 0 ? 256 : tape[pos + 1]) + 3;
            if (type == 'H') samples.AddRange(Enumerable.Repeat((byte)128, 44100));
            int filler = type == 'H' ? 945 : type == 'D' ? 59 : 315;
            for (int i = 0; i < filler * 8; i++) Tone(true);
            for (int i = 0; i < length; i++)
            {
                Tone(true); Tone(false);
                for (int bit = 0; bit < 8; bit++) Tone((tape[pos + i] & (1 << bit)) != 0);
            }
            Tone(true);
            pos += length;
        }
        samples.AddRange(Enumerable.Repeat((byte)128, 44100));
        using MemoryStream stream = new();
        using (BinaryWriter writer = new(stream, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            writer.Write("RIFF"u8); writer.Write(36 + samples.Count);
            writer.Write("WAVEfmt "u8); writer.Write(16); writer.Write((short)1); writer.Write((short)1);
            writer.Write(44100); writer.Write(44100); writer.Write((short)1); writer.Write((short)8);
            writer.Write("data"u8); writer.Write(samples.Count); writer.Write(samples.ToArray());
        }
        return stream.ToArray();
    }
}
