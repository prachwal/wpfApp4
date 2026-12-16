using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Apple2.Tests;

public sealed class Apple2SilentypeRomTraceTests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public Apple2SilentypeRomTraceTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    [Fact]
    public void TraceLocalSilentypeRomPrOne()
    {
        string directory = @"C:\Users\przem\Downloads";
        string[] names =
        [
            "Apple II ROM Pages E0-E7 - 341-0001 - Integer BASIC.bin",
            "Apple II ROM Pages E8-EF - 341-0002 - Integer BASIC.bin",
            "Apple II ROM Pages F0-F7 - 341-0003 - Integer BASIC.bin",
            "Apple II ROM Pages F8-FF - 341-0004 - Original Monitor.bin",
        ];
        byte[] systemRom = new byte[Apple2Machine.RomLength];
        byte[] silentypeRom;
        try
        {
            for (int page = 0; page < names.Length; page++)
            {
                byte[] pageRom = File.ReadAllBytes(Path.Combine(directory, names[page]));
                Assert.Equal(2048, pageRom.Length);
                pageRom.CopyTo(systemRom, page * 2048);
            }
            silentypeRom = File.ReadAllBytes(Path.Combine(directory, "Apple Silentype Printer Interface Card ROM - 341-0039-00.bin"));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException)
        {
            return;
        }
        systemRom[0x1FFC] = 0x00;
        systemRom[0x1FFD] = 0xE0;
        TraceCard card = new(silentypeRom);
        Apple2ExpansionBus expansions = new();
        expansions.Insert(1, card);
        Apple2Machine apple2 = Apple2Machine.Create(systemRom, expansions);
        for (int step = 0; step < 100_000; step++) apple2.Machine.Cpu.Step();
        int basicInput = Type(apple2, "PR#1\r");
        uint afterPrCommand = apple2.Machine.Cpu.ProgramCounter;
        for (int step = 0; step < 1_000_000; step++) apple2.Machine.Cpu.Step();

        _output.WriteLine($"Input accepted: BASIC {basicInput}/5; PC=${apple2.Machine.Cpu.ProgramCounter:X4}; after PR ${afterPrCommand:X4}");
        _output.WriteLine($"Screen: {string.Join('|', Enumerable.Range(0, 24).Select(row => new string(Enumerable.Range(0, 40).Select(column => (char)(apple2.Bus.Peek((ushort)(0x400 + row * 40 + column)) & 0x7F)).ToArray())).Take(4))}");
        _output.WriteLine($"I/O trace count: {card.IoOperations.Count}; card ROM reads: {card.RomReads}");
        foreach (var operation in card.IoOperations.Take(160)) _output.WriteLine(operation);
        Assert.True(card.IoOperations.Count > 0, string.Join(Environment.NewLine, card.IoOperations));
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
        public List<string> IoOperations { get; } = [];
        public int RomReads { get; private set; }
        public string Name => "Trace Silentype";
        public bool HasSlotRom => true;
        public bool HasExpansionRom => true;
        public byte ReadIo(uint offset) { IoOperations.Add($"R {offset:X1}"); return 0xFF; }
        public void WriteIo(uint offset, byte value) => IoOperations.Add($"W {offset:X1}={value:X2}");
        public byte ReadRom(uint offset) { RomReads++; return rom[offset & 0xFF]; }
        public byte ReadExpansionRom(uint offset) { RomReads++; return rom[offset & 0x7FF]; }
        public void WriteExpansion(uint offset, byte value) { }
        public void Reset() { }
        public void Advance(long cycles) { }
    }
}
