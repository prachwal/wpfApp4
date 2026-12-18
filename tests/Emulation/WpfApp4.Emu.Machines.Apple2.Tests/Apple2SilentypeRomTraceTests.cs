using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Apple2.Tests;

public sealed class Apple2SilentypeRomTraceTests
{
    internal static string FixtureDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    internal static readonly string[] FixtureNames =
    [
        "Apple II ROM Pages E0-E7 - 341-0001 - Integer BASIC.bin",
        "Apple II ROM Pages E8-EF - 341-0002 - Integer BASIC.bin",
        "Apple II ROM Pages F0-F7 - 341-0003 - Integer BASIC.bin",
        "Apple II ROM Pages F8-FF - 341-0004 - Original Monitor.bin",
        "Apple Silentype Printer Interface Card ROM - 341-0039-00.bin",
    ];
    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public Apple2SilentypeRomTraceTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    [LocalSilentypeFact]
    public void TraceLocalSilentypeRomFromMonitor()
    {
        string directory = FixtureDirectory;
        byte[] systemRom = new byte[Apple2Machine.RomLength];
        byte[] silentypeRom;
        try
        {
            for (int page = 0; page < FixtureNames.Length - 1; page++)
            {
                byte[] pageRom = File.ReadAllBytes(Path.Combine(directory, FixtureNames[page]));
                Assert.Equal(2048, pageRom.Length);
                pageRom.CopyTo(systemRom, page * 2048);
            }
            silentypeRom = File.ReadAllBytes(Path.Combine(directory, FixtureNames[^1]));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException)
        {
            return;
        }
        TraceCard card = new(silentypeRom);
        Apple2ExpansionBus expansions = new();
        expansions.Insert(1, card);
        Apple2Machine apple2 = Apple2Machine.Create(systemRom, expansions);
        for (int step = 0; step < 100_000; step++) apple2.Machine.Cpu.Step();
        // The original monitor can enter the card ROM directly. Integer BASIC lacks PR#.
        Assert.Equal(6, Type(apple2, "C100G\r"));
        for (int step = 0; step < 1_000_000; step++) apple2.Machine.Cpu.Step();

        _output.WriteLine($"PC=${apple2.Machine.Cpu.ProgramCounter:X4}");
        _output.WriteLine($"Screen: {string.Join('|', Enumerable.Range(0, 24).Select(row => new string(Enumerable.Range(0, 40).Select(column => (char)(apple2.Bus.Peek((ushort)(0x400 + row * 40 + column)) & 0x7F)).ToArray())).Take(4))}");
        _output.WriteLine($"I/O trace count: {card.IoOperations.Count}; card ROM reads: {card.RomReads}");
        foreach (var operation in card.IoOperations.Take(160)) _output.WriteLine(operation);
        Assert.True(card.RomReads > 0);
        Assert.Contains(0x24Cu, card.ExpansionReadOffsets);
        Assert.True(card.BufferWrites > 0);
        Assert.True(card.BufferReads > 0);
    }

    private static int Type(Apple2Machine apple2, string input)
    {
        int inputIndex = 0;
        apple2.Bus.SendKey((byte)input[inputIndex++]);
        for (int step = 0; step < 2_000_000 && inputIndex < input.Length; step++)
        {
            apple2.Machine.Cpu.Step();
            if (!apple2.Bus.KeyboardStrobe) apple2.Bus.SendKey((byte)input[inputIndex++]);
        }
        for (int step = 0; step < 2_000_000 && apple2.Bus.KeyboardStrobe; step++) apple2.Machine.Cpu.Step();
        return inputIndex;
    }

    private sealed class TraceCard(byte[] rom) : IApple2ExpansionCard
    {
        private readonly Apple2SilentypeCard _card = new(rom);
        public List<string> IoOperations { get; } = [];
        public HashSet<uint> ExpansionReadOffsets { get; } = [];
        public int RomReads { get; private set; }
        public int BufferWrites { get; private set; }
        public int BufferReads { get; private set; }
        public string Name => "Trace Silentype";
        public bool HasSlotRom => true;
        public bool HasExpansionRom => true;
        public byte ReadIo(uint offset) { IoOperations.Add($"R {offset:X1}"); return _card.ReadIo(offset); }
        public void WriteIo(uint offset, byte value) { IoOperations.Add($"W {offset:X1}={value:X2}"); _card.WriteIo(offset, value); }
        public byte ReadRom(uint offset) { RomReads++; return _card.ReadRom(offset); }
        public byte ReadExpansionRom(uint offset)
        {
            RomReads++;
            ExpansionReadOffsets.Add(offset);
            if (offset >= 0x700) BufferReads++;
            return _card.ReadExpansionRom(offset);
        }
        public void WriteExpansion(uint offset, byte value)
        {
            if (offset >= 0x700) BufferWrites++;
            _card.WriteExpansion(offset, value);
        }
        public void Reset() => _card.Reset();
        public void Advance(long cycles) => _card.Advance(cycles);
    }
}

internal sealed class LocalSilentypeFactAttribute : FactAttribute
{
    public LocalSilentypeFactAttribute()
    {
        if (Apple2SilentypeRomTraceTests.FixtureNames.Any(name => !File.Exists(Path.Combine(Apple2SilentypeRomTraceTests.FixtureDirectory, name))))
            Skip = "Local Apple II Integer BASIC and Silentype ROMs are unavailable.";
    }
}
