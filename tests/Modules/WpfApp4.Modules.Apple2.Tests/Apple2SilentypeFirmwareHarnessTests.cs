using System.Collections.Generic;
using System.IO;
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

    [Apple2FixtureFact(
        "Apple II ROM Pages E0-E7 - 341-0001 - Integer BASIC.bin",
        "Apple II ROM Pages E8-EF - 341-0002 - Integer BASIC.bin",
        "Apple II ROM Pages F0-F7 - 341-0003 - Integer BASIC.bin",
        "Apple II ROM Pages F8-FF - 341-0004 - Original Monitor.bin",
        "Apple Silentype Printer Interface Card ROM - 341-0039-00.bin")]
    public void TraceSilentypeFirmwareFromMonitor()
    {
        string[] names =
        [
            "Apple II ROM Pages E0-E7 - 341-0001 - Integer BASIC.bin",
            "Apple II ROM Pages E8-EF - 341-0002 - Integer BASIC.bin",
            "Apple II ROM Pages F0-F7 - 341-0003 - Integer BASIC.bin",
            "Apple II ROM Pages F8-FF - 341-0004 - Original Monitor.bin",
        ];
        string directory = Apple2RealFirmwareTests.FindFixtures([.. names, "Apple Silentype Printer Interface Card ROM - 341-0039-00.bin"])!;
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
            machine.Bus.Expansions.Insert(1, card);

            for (int i = 0; i < 10; i++) session.StepFrame();
            // The original monitor can enter the card ROM directly. Integer BASIC lacks PR#.
            Assert.True(session.TypeText("C100G\r"));
            for (int i = 0; i < 120; i++) session.StepFrame();
            _output.WriteLine($"Slot reads={card.SlotReads}; expansion reads={card.ExpansionReads}");
            Assert.True(card.SlotReads > 0);
            Assert.Contains(0x24Cu, card.ExpansionReadOffsets);
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    private sealed class TraceCard(byte[] rom) : IApple2ExpansionCard
    {
        private readonly Apple2SilentypeCard _card = new(rom);
        public HashSet<uint> ExpansionReadOffsets { get; } = [];
        public int SlotReads { get; private set; }
        public int ExpansionReads { get; private set; }
        public string Name => "Trace Silentype";
        public bool HasSlotRom => true;
        public bool HasExpansionRom => true;
        public byte ReadIo(uint offset) => _card.ReadIo(offset);
        public void WriteIo(uint offset, byte value) => _card.WriteIo(offset, value);
        public byte ReadRom(uint offset) { SlotReads++; return _card.ReadRom(offset); }
        public byte ReadExpansionRom(uint offset)
        {
            ExpansionReads++;
            ExpansionReadOffsets.Add(offset);
            return _card.ReadExpansionRom(offset);
        }
        public void WriteExpansion(uint offset, byte value) => _card.WriteExpansion(offset, value);
        public void Reset() => _card.Reset();
        public void Advance(long cycles) => _card.Advance(cycles);
    }
}
