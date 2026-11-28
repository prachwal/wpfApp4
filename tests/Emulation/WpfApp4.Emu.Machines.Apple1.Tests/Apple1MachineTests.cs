using System.Text;
using WpfApp4.Emu.Devices.Cassette;

namespace WpfApp4.Emu.Machines.Apple1.Tests;

public sealed class Apple1MachineTests
{
    [Fact]
    public void Video_ShouldWrapScrollAndBlinkAtCursor()
    {
        ApplePiaTerminal pia = CreateReadyPia();
        byte[] cells = new byte[ApplePiaTerminal.Columns * ApplePiaTerminal.Rows];
        foreach (byte value in Enumerable.Repeat((byte)'A', 41))
        {
            pia.Write(2, value);
            pia.Advance(8);
        }

        pia.CopyTextCellsTo(cells);
        Assert.Equal((byte)'A', cells[39]);
        Assert.Equal((byte)'A', cells[40]);
        Assert.Equal((byte)'@', cells[41]);

        pia.Advance(511_364);
        pia.CopyTextCellsTo(cells);
        Assert.Equal((byte)' ', cells[41]);

        for (int line = 0; line < 23; line++)
        {
            pia.Write(2, 0x0D);
            pia.Advance(8);
        }

        pia.CopyTextCellsTo(cells);
        Assert.Equal((byte)'A', cells[0]);
        Assert.Equal((byte)' ', cells[1]);
    }

    [Fact]
    public void Keyboard_ShouldSetFlagAndClearItWhenKeyIsRead()
    {
        ApplePiaTerminal pia = new(8);
        pia.Write(1, 0xA7);

        Assert.True(pia.TryEnqueueInput((byte)'A'));

        Assert.Equal(0x80, pia.Read(1) & 0x80);
        Assert.Equal(0xC1, pia.Read(0));
        Assert.Equal(0, pia.Read(1) & 0x80);
    }

    [Theory]
    [InlineData('a', 'A')]
    [InlineData('\b', '_')]
    [InlineData('\u007F', '_')]
    [InlineData('\u001B', '\u001B')]
    public void Keyboard_ShouldHaveCapitalsOnly(char typed, char received)
    {
        ApplePiaTerminal pia = new(8);
        pia.Write(1, 0xA7);

        Assert.True(pia.TryEnqueueInput((byte)typed));

        Assert.Equal((byte)(received | 0x80), pia.Read(0));
    }

    [Fact]
    public void Keyboard_ShouldRefuseInput_WhenQueueIsFull()
    {
        ApplePiaTerminal pia = new(8);
        for (int i = 0; i < ApplePiaTerminal.InputCapacity; i++)
        {
            Assert.True(pia.TryEnqueueInput((byte)'A'));
        }

        Assert.False(pia.TryEnqueueInput((byte)'A'));
    }

    [Fact]
    public void Display_ShouldMaskBitSeven()
    {
        ApplePiaTerminal pia = CreateReadyPia();
        List<byte> output = [];
        pia.OutputByte += output.Add;

        pia.Write(2, 0xC1);
        pia.Write(2, 0x8D);
        pia.Advance(8);

        Assert.Equal([(byte)'A', (byte)'\r'], output);
        Assert.Equal("A", pia.ReadText());
    }

    [Fact]
    public void Display_ShouldReportBusyAndQueueOutput()
    {
        ApplePiaTerminal pia = CreateReadyPia();
        List<byte> output = [];
        pia.OutputByte += output.Add;

        pia.Write(2, (byte)'A');
        pia.Write(2, (byte)'B');
        Assert.Equal([(byte)'A'], output);
        Assert.Equal(0x80, pia.Read(2) & 0x80);

        pia.Advance(8);
        Assert.Equal([(byte)'A', (byte)'B'], output);

        pia.Advance(8);
        Assert.Equal(0, pia.Read(2) & 0x80);
    }

    [Fact]
    public void Reset_ShouldKeepScreenAndRam_AndClearScreenShouldOnlyClearVideo()
    {
        Apple1Machine apple = CreateMiniMonitorMachine();
        Run(apple, 200_000);
        apple.Machine.Bus.Write(0x0300, 0x42);

        apple.Reset();
        Run(apple, 200_000);

        Assert.Equal("\\FF00\n\\FF00", apple.Terminal.ReadText());
        Assert.Equal(0x42, apple.Machine.Bus.Read(0x0300));

        apple.Terminal.ClearScreen();
        Assert.Equal(string.Empty, apple.Terminal.ReadText());
        Assert.Equal(0x42, apple.Machine.Bus.Read(0x0300));
    }

    [Fact]
    public void MiniMonitor_ShouldPrintPromptAndEchoInput()
    {
        Apple1Machine apple = CreateMiniMonitorMachine();
        Run(apple, 200_000);
        Assert.Equal("\\FF00", apple.Terminal.ReadText());

        Type(apple, "AB\r");

        Assert.Equal("\\FF00\nAB\\FF00", apple.Terminal.ReadText());
    }

    [Fact]
    public void Machine_ShouldBeDeterministic()
    {
        Apple1Machine first = CreateMiniMonitorMachine();
        Apple1Machine second = CreateMiniMonitorMachine();
        foreach (Apple1Machine apple in new[] { first, second })
        {
            Run(apple, 200_000);
            Type(apple, "A");
        }

        Assert.Equal(first.Terminal.ReadText(), second.Terminal.ReadText());
        Assert.Equal(first.Machine.TotalCpuCycles, second.Machine.TotalCpuCycles);
    }

    [Fact]
    public void MemoryMap_ShouldHaveRamAtE000_BasicLoadedIntoIt_AndPromOnlyWhenGiven()
    {
        byte[] basic = Pattern(Apple1Machine.BasicLength, 0xA5);
        byte[] prom = Pattern(Apple1Machine.PromLength, 0x5A);

        Apple1Machine plain = CreateMiniMonitorMachine();
        plain.Machine.Bus.Write(0xE000, 0x42);
        Assert.Equal(0x42, plain.Machine.Bus.Read(0xE000));

        Apple1Machine full = Apple1Machine.Create(new Apple1Roms(Apple1MiniMonitor.CreateRom(), basic, prom));
        Assert.Equal(basic[0], full.Peek(0xE000));
        Assert.Equal(basic[^1], full.Peek(0xEFFF));
        Assert.Equal(prom[0], full.Peek(0xC100));
        Assert.Equal(prom[^1], full.Peek(0xC1FF));

        full.Machine.Bus.Write(0xC100, 0xEE);
        Assert.Equal(prom[0], full.Peek(0xC100));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(48)]
    public void RamSize_ShouldEndWhereTheCardsEnd(int ramKb)
    {
        Apple1Machine apple = Apple1Machine.Create(new Apple1Roms(Apple1MiniMonitor.CreateRom()), ramKb: ramKb);
        uint last = (uint)(ramKb * 1024) - 1;

        apple.Machine.Bus.Write(last, 0x42);
        apple.Machine.Bus.Write(last + 1, 0x42);

        Assert.Equal(0x42, apple.Machine.Bus.Read(last));
        if (ramKb < 48)
        {
            Assert.NotEqual(0x42, apple.Machine.Bus.Read(last + 1));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(64)]
    public void RamSize_ShouldRejectImpossibleValues(int ramKb) => Assert.Throws<ArgumentOutOfRangeException>(
        () => Apple1Machine.Create(new Apple1Roms(Apple1MiniMonitor.CreateRom()), ramKb: ramKb));

    [Fact]
    public void LargeMonitor_ShouldOccupyF000AndBringItsOwnVectors()
    {
        // A stand-in for a 4 KiB image: the mini monitor sits at its usual place in the top page.
        byte[] image = new byte[Apple1Machine.LargeMonitorLength];
        image[0] = 0x4B;
        Apple1MiniMonitor.CreateRom().CopyTo(image, image.Length - Apple1Machine.MonitorLength);

        Apple1Machine apple = Apple1Machine.Create(new Apple1Roms(image));
        Run(apple, 200_000);

        Assert.Equal(0x4B, apple.Peek(0xF000));
        Assert.Equal("\\FF00", apple.Terminal.ReadText());
    }

    [Theory]
    [InlineData(0x81, false, 0x80)]
    [InlineData(0x81, true, 0x81)]
    [InlineData(0xFF, false, 0xFE)]
    [InlineData(0xFF, true, 0xFF)]
    [InlineData(0x80, false, 0x80)]
    [InlineData(0x01, false, 0x01)]
    public void Cassette_InputShouldGatePromAddressBit0(int address, bool high, int promOffset)
    {
        byte[] prom = [.. Enumerable.Range(0, Apple1Machine.PromLength).Select(i => (byte)i)];
        Apple1Machine apple = Apple1Machine.Create(new Apple1Roms(Apple1MiniMonitor.CreateRom(), CassetteProm: prom));
        string path = TempWav();
        try
        {
            File.WriteAllBytes(path, ConstantWav(high ? (byte)0xF0 : (byte)0x10));
            apple.Cassette.Insert(path, writable: false);
            apple.Cassette.Play();
            apple.Cassette.Advance(Apple1Machine.ClockHz / 100);

            Assert.Equal((byte)promOffset, apple.Machine.Bus.Read((uint)(0xC000 + address)));
        }
        finally
        {
            apple.Cassette.Eject();
            File.Delete(path);
        }
    }

    [Fact]
    public void Cassette_ShouldBeReadableInAMachineWithoutProm()
    {
        Apple1Machine apple = CreateMiniMonitorMachine();

        Assert.Equal(0x00, apple.Machine.Bus.Read(0xC081));
    }

    // One second of 8-bit mono PCM held at one level.
    private static byte[] ConstantWav(byte level)
    {
        const int rate = CassetteDeck.RecordSampleRate;
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + rate);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate);
        writer.Write((short)1);
        writer.Write((short)8);
        writer.Write("data"u8);
        writer.Write(rate);
        writer.Write(Enumerable.Repeat(level, rate).ToArray());
        writer.Flush();
        return stream.ToArray();
    }

    [Theory]
    [InlineData(255)]
    [InlineData(257)]
    public void Create_ShouldRejectWrongRomSizes(int length) =>
        Assert.Throws<ArgumentException>(() => Apple1Machine.Create(new Apple1Roms(new byte[length])));

    [Fact]
    public void Peek_ShouldNotConsumeKeys()
    {
        Apple1Machine apple = CreateMiniMonitorMachine();
        Assert.True(apple.Terminal.TryEnqueueInput((byte)'Z'));
        apple.Machine.Bus.Write(0xD011, 0xA7);

        Assert.Equal(0xDA, apple.Peek(0xD010));
        Assert.Equal(0x80, apple.Peek(0xD011) & 0x80);
        Assert.Equal(0x80, apple.Peek(0xD011) & 0x80);
    }

    [Fact]
    public void TerminalState_ShouldRoundTrip_AndRejectBrokenData()
    {
        Apple1Machine apple = CreateMiniMonitorMachine();
        Run(apple, 200_000);
        ApplePiaTerminalState state = apple.Terminal.CaptureState();

        ApplePiaTerminal restored = new();
        restored.RestoreState(state);

        Assert.Equal("\\FF00", restored.ReadText());
        Assert.Throws<InvalidDataException>(() => restored.RestoreState(state with { Cursor = 960 }));
        Assert.Throws<InvalidDataException>(() => restored.RestoreState(state with { Screen = new byte[1] }));
        Assert.Throws<InvalidDataException>(() => restored.RestoreState(state with { Input = [], InputActive = true }));
    }

    [Fact]
    public void Cassette_ShouldRecordAndReplayTransitions()
    {
        Apple1CassetteInterface aci = new();
        string path = TempWav();
        try
        {
            aci.Insert(path, writable: true);
            aci.Record();
            for (int pulse = 0; pulse < 40; pulse++)
            {
                aci.Write(0, 0);
                aci.Advance(Apple1Machine.ClockHz / 1_000);
            }

            aci.Stop();
            Assert.True(new FileInfo(path).Length > 44);

            aci.Insert(path, writable: false);
            aci.Play();
            List<bool> levels = [];
            for (int step = 0; step < 80; step++)
            {
                aci.Advance(Apple1Machine.ClockHz / 2_000);
                levels.Add((aci.Read(0x81) & 0x80) != 0);
            }

            Assert.Contains(true, levels);
            Assert.Contains(false, levels);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Cassette_ShouldRoundTripBitPatternThroughWav()
    {
        const int samplesPerBit = 8;
        bool[] bits = [true, false, true, true, false, false, true, false];
        Apple1CassetteInterface aci = new(CassetteDeck.RecordSampleRate);
        string path = TempWav();
        try
        {
            aci.Insert(path, writable: true);
            aci.Record();
            bool level = false;
            foreach (bool bit in bits)
            {
                if (level != bit)
                {
                    aci.Write(0, 0);
                    level = bit;
                }

                aci.Advance(samplesPerBit);
            }

            aci.Stop();
            aci.Eject();
            aci.Insert(path, writable: false);
            aci.Play();
            bool[] replayed = new bool[bits.Length];
            for (int i = 0; i < replayed.Length; i++)
            {
                aci.Advance(samplesPerBit / 2);
                replayed[i] = (aci.Read(0x81) & 0x80) != 0;
                aci.Advance(samplesPerBit / 2);
            }

            Assert.Equal(bits, replayed);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Cassette_ShouldRefuseToRecordOnProtectedTape_AndResetShouldNotStopRecorder()
    {
        Apple1CassetteInterface aci = new();
        string path = TempWav();
        try
        {
            aci.Insert(path, writable: true);
            aci.Eject();
            aci.Insert(path, writable: false);
            Assert.Throws<InvalidOperationException>(aci.Record);

            aci.Insert(path, writable: true);
            aci.Record();
            aci.Reset();
            Assert.Equal(CassetteMode.Recording, aci.Deck.Mode);
            aci.Stop();
        }
        finally
        {
            File.Delete(path);
        }
    }

    internal static void Run(Apple1Machine apple, long cycles) => apple.Machine.Run(cycles, CancellationToken.None);

    internal static void Type(Apple1Machine apple, string text, long cyclesPerKey = 100_000)
    {
        foreach (byte value in Encoding.ASCII.GetBytes(text))
        {
            Assert.True(apple.Terminal.TryEnqueueInput(value));
            Run(apple, cyclesPerKey);
        }
    }

    internal static string TempWav() => Path.Combine(Path.GetTempPath(), $"apple1-{Guid.NewGuid():N}.wav");

    private static byte[] Pattern(int length, byte mask) => [.. Enumerable.Range(0, length).Select(i => (byte)(i ^ mask))];

    private static Apple1Machine CreateMiniMonitorMachine() => Apple1Machine.Create(new Apple1Roms(Apple1MiniMonitor.CreateRom()));

    private static ApplePiaTerminal CreateReadyPia()
    {
        ApplePiaTerminal pia = new(8);
        pia.Write(2, 0x7F);
        pia.Write(3, 0xA7);
        return pia;
    }
}
