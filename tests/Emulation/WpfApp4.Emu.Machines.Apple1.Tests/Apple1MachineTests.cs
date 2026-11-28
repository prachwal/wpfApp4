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
