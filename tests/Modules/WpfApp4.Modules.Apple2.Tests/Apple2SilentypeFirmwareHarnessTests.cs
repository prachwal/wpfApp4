using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Apple2;
using WpfApp4.Modules.Apple2.Services;

namespace WpfApp4.Modules.Apple2.Tests;

public sealed class Apple2SilentypeFirmwareHarnessTests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public Apple2SilentypeFirmwareHarnessTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    [Fact]
    public void TraceSilentypeFirmwareAfterBasicPrOne()
    {
        string directory = @"C:\Users\przem\Downloads";
        string[] names =
        [
            "Apple II ROM Pages E0-E7 - 341-0001 - Integer BASIC.bin",
            "Apple II ROM Pages E8-EF - 341-0002 - Integer BASIC.bin",
            "Apple II ROM Pages F0-F7 - 341-0003 - Integer BASIC.bin",
            "Apple II ROM Pages F8-FF - 341-0004 - Original Monitor.bin",
        ];
        string tempDirectory = Path.Combine(Path.GetTempPath(), $"apple2-realrom-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);
        try
        {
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
            string systemPath = Path.Combine(tempDirectory, "apple2.rom");
            File.WriteAllBytes(systemPath, systemRom);

            using Apple2EmulatorSession session = new();
            Assert.True(session.ConfigureFirmware(new(MainRomPath: systemPath)));
            Assert.True(session.ConfigureSilentypeRom(silentypeRom));
            Assert.True(session.SetSilentypeCard(true));
            Apple2Machine machine = (Apple2Machine)typeof(Apple2EmulatorSession).GetField("_machine", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(session)!;
            _ = machine.Bus.Expansions.Remove(1);
            TraceCard card = new(silentypeRom);
            card.PcSource = () => machine.Machine.Cpu.ProgramCounter;
            card.StatusValue = 0x00;
            machine.Bus.Expansions.Insert(1, card);

            for (int i = 0; i < 10; i++) session.StepFrame();
            _output.WriteLine($"Initial screen: {session.ReadScreenText().Replace('\n', '|')}");
            Assert.True(session.TypeText("\u0002\r"));
            for (int i = 0; i < 10; i++) session.StepFrame();
            _output.WriteLine($"After Ctrl+B: {session.ReadScreenText().Replace('\n', '|')}");
            Assert.True(session.TypeText("PR#1\r"));
            for (int i = 0; i < 120; i++) session.StepFrame();
            _output.WriteLine($"After PR#1: {session.ReadScreenText().Replace('\n', '|')}");
            Assert.True(session.TypeText("PRINT CHR$(13);CHR$(12)\r"));
            for (int i = 0; i < 120; i++) session.StepFrame();
            _output.WriteLine($"Slot I/O: {string.Join(",", card.Operations)}; C1 reads={card.SlotReads}; C8 reads={card.ExpansionReads}");
            _output.WriteLine($"C8 writes ({card.ExpansionWriteCount}): {string.Join(",", card.ExpansionWrites)}; C8 offsets: {string.Join(",", card.ExpansionReadOffsets.Order())}");
            _output.WriteLine($"Printer data at $CF32: {string.Join(",", card.PrinterBytes.Select(value => value.ToString("X2", CultureInfo.InvariantCulture)))}");
            _output.WriteLine($"Handshake reads: {string.Join(",", card.HandshakeReads)}");
            Assert.Contains((byte)0x0C, card.PrinterBytes);
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    private sealed class TraceCard(byte[] rom) : IApple2ExpansionCard
    {
        public List<string> Operations { get; } = [];
        public List<string> ExpansionWrites { get; } = [];
        public List<byte> PrinterBytes { get; } = [];
        public List<string> HandshakeReads { get; } = [];
        public HashSet<uint> ExpansionReadOffsets { get; } = [];
        public int SlotReads { get; private set; }
        public int ExpansionReads { get; private set; }
        public int ExpansionWriteCount { get; private set; }
        public Func<uint>? PcSource { get; set; }
        public byte? StatusValue { get; set; }
        public string Name => "Trace Silentype";
        public bool HasSlotRom => true;
        public bool HasExpansionRom => true;
        public byte ReadIo(uint offset) { Operations.Add($"R {offset:X1}"); return 0xFF; }
        public void WriteIo(uint offset, byte value) => Operations.Add($"W {offset:X1}={value:X2}");
        public byte ReadRom(uint offset) { SlotReads++; return rom[offset & 0xFF]; }
        public byte ReadExpansionRom(uint offset)
        {
            ExpansionReads++;
            ExpansionReadOffsets.Add(offset);
            if (offset == 0x731 && HandshakeReads.Count < 80) HandshakeReads.Add($"${PcSource?.Invoke() ?? 0:X4}=$CF31->{StatusValue ?? 0xFF:X2}");
            return offset == 0x731 && StatusValue is { } status ? status : rom[offset & 0x7FF];
        }
        public void WriteExpansion(uint offset, byte value)
        {
            ExpansionWriteCount++;
            if (offset == 0x732) PrinterBytes.Add(value);
            if (ExpansionWrites.Count < 200) ExpansionWrites.Add($"${PcSource?.Invoke() ?? 0:X4}:${offset:X3}={value:X2}");
        }
        public void Reset() { }
        public void Advance(long cycles) { }
    }
}
