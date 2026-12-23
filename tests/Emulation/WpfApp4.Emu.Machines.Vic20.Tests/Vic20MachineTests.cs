using WpfApp4.Emu.Machines.Commodore;
using System.Buffers.Binary;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Console;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Via6522;
using WpfApp4.Emu.Devices.Vic6560;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.Vic20;
using WpfApp4.Emu.Runtime;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace WpfApp4.Emu.Machines.Vic20.Tests;

/// <summary>VIC-20 z prawdziwymi ROM-ami (roms/vic20-*.bin); pomijany, gdy ich brak.</summary>
public sealed class Vic20MachineTests(ITestOutputHelper output)
{
    private static readonly int[] TapBlocks31 = [3, 1];

    [Fact]
    public void Tape_RewindWhileRecordingFlushesAndStartsAtBeginning()
    {
        var path = Path.Combine(Path.GetTempPath(), $"vic20-rewind-{Guid.NewGuid():N}.tap");
        try
        {
            var via1 = new Via6522();
            var via2 = new Via6522();
            via1.Write(12, 0x0C);
            via2.Write(2, 0x08);
            via2.Write(0, 0x08);
            var deck = new Vic20TapeDeck(via1, via2, clockHz: 1000);
            File.WriteAllBytes(path, TapDeckBase.CreateTap([], c16: false, platform: 1));
            deck.Insert(path, writable: true);
            deck.Record();
            deck.Advance(3);
            via2.Write(0, 0);
            deck.Advance(1);
            via2.Write(0, 0x08);
            deck.Advance(1);
            deck.Rewind();
            Assert.Equal(TapBlocks31, Vic20TapeDeck.ParseTap(File.ReadAllBytes(path)));
            Assert.Equal(TimeSpan.Zero, deck.Position);
            deck.Play();
            Assert.Equal(CassetteMode.Playing, deck.Mode);
        }
        finally { File.Delete(path); }
    }
    [Fact]
    public void Tape_RecordSamplesVia2Pb3AndWritesPlatformOneTap()
    {
        var path = Path.Combine(Path.GetTempPath(), $"vic20-record-{Guid.NewGuid():N}.tap");
        try
        {
            var via1 = new Via6522();
            var via2 = new Via6522();
            via1.Write(12, 0x0C); // CA2 ręcznie nisko: silnik włączony
            via2.Write(2, 0x08);  // PB3 jako wyjście
            via2.Write(0, 0x08);  // PB3 wysoko
            var deck = new Vic20TapeDeck(via1, via2, clockHz: 1000);
            File.WriteAllBytes(path, TapDeckBase.CreateTap([], c16: false, platform: 1));
            deck.Insert(path, writable: true);
            deck.Record();
            deck.Advance(3);
            via2.Write(0, 0x00);
            deck.Advance(1);
            via2.Write(0, 0x08);
            deck.Advance(1);
            deck.Stop();

            var bytes = File.ReadAllBytes(path);
            Assert.Equal(1, bytes[13]);
            Assert.Equal(TapBlocks31, Vic20TapeDeck.ParseTap(bytes));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    internal static string? RomDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var romDirectory = Path.Combine(dir.FullName, "roms", "vic20");
            if (File.Exists(Path.Combine(romDirectory, "vic20-kernal.901486-07.bin"))
                && File.Exists(Path.Combine(romDirectory, "vic20-basic.901486-01.bin"))
                && File.Exists(Path.Combine(romDirectory, "vic20-characters.901460-03.bin"))) return romDirectory;
        }
        return null;
    }

    private static Vic20RomSet LoadRoms(string dir, string kernal = "vic20-kernal.901486-07.bin") => new(
        File.ReadAllBytes(Path.Combine(dir, "vic20-basic.901486-01.bin")),
        File.ReadAllBytes(Path.Combine(dir, kernal)),
        File.ReadAllBytes(Path.Combine(dir, "vic20-characters.901460-03.bin")));

    private static string Screen(IMachineFrameDisplay display)
    {
        var cells = display.TextCells;
        var columns = display.Columns;
        var text = new StringBuilder();
        for (var index = 0; index < cells.Length; index++)
        {
            var code = cells[index] & 0x7F;
            text.Append(code switch { 0 => '@', >= 1 and <= 26 => (char)('A' + code - 1), >= 32 and <= 63 => (char)code, _ => '.' });
            if ((index + 1) % columns == 0) text.AppendLine();
        }
        return text.ToString();
    }

    private static void Type(Machine machine, IConsoleEndpoint keys, string text)
    {
        foreach (var c in text)
        {
            while (!keys.TryEnqueueInput((byte)c)) machine.Run(20_000, CancellationToken.None);
            machine.Run(60_000, CancellationToken.None);
        }
    }

    private static void Dump(IMachineFrameDisplay display, string name)
    {
        if (Environment.GetEnvironmentVariable("C64_DUMP_DIR") is not { Length: > 0 } dir) return;
        var size = display.FrameSize;
        var pixels = new uint[size.Width * size.Height];
        display.CopyFrameTo(pixels);
        var bytes = new byte[pixels.Length * 4];
        Buffer.BlockCopy(pixels, 0, bytes, 0, bytes.Length);
        File.WriteAllBytes(Path.Combine(dir, name + ".argb"), bytes);
    }

    [Vic20RomFact]
    public void Boots_ToBasicReady_AndDrawsFrame()
    {
        var dir = RomDirectory()!;
        var built = Vic20Machine.Create(LoadRoms(dir));
        built.Machine.Run(3_000_000, CancellationToken.None);
        var display = (IMachineFrameDisplay)built.Machine.Bus;
        var screen = Screen(display);
        output.WriteLine(screen);
        Dump(display, "vic20_boot");
        Assert.Contains("CBM BASIC V2", screen);
        Assert.Contains("3583 BYTES FREE", screen);
        Assert.Contains("READY.", screen);
        Assert.True(display.FrameVersion > 1);
    }

    [Trait("Category", "Slow")]
    [Vic20RomFact]
    public void Typing_RunsBasicProgram()
    {
        var dir = RomDirectory()!;
        var built = Vic20Machine.Create(LoadRoms(dir));
        var keys = (IConsoleEndpoint)built.Devices["keyboard"];
        built.Machine.Run(3_000_000, CancellationToken.None);
        Type(built.Machine, keys, "print 6*7\r");
        built.Machine.Run(3_000_000, CancellationToken.None);
        var screen = Screen((IMachineFrameDisplay)built.Machine.Bus);
        output.WriteLine(screen);
        Assert.Contains("42", screen);
    }

    [Vic20RomFact]
    public void Expanded_Ram_ReportsMoreFreeBytes()
    {
        var dir = RomDirectory()!;
        var built = Vic20Machine.Create(LoadRoms(dir), Vic6560Standard.Pal, ramKb: 32);
        built.Machine.Run(3_000_000, CancellationToken.None);
        var screen = Screen((IMachineFrameDisplay)built.Machine.Bus);
        output.WriteLine(screen);
        Assert.Contains("BYTES FREE", screen);
        Assert.DoesNotContain("3583 BYTES FREE", screen);
    }

    [Vic20RomFact]
    public void Cartridge_AutostartsFromA000()
    {
        var dir = RomDirectory()!;
        var rom = new byte[0x2000];
        rom[0] = 0x09; rom[1] = 0xA0; rom[2] = 0x09; rom[3] = 0xA0;                 // wektory zimnego/cieplego startu
        new byte[] { 0x41, 0x30, 0xC3, 0xC2, 0xCD }.CopyTo(rom, 4);                // sygnatura A0CBM
        new byte[] { 0xA9, 0x18, 0x8D, 0x00, 0x1E, 0x4C, 0x0E, 0xA0 }.CopyTo(rom, 9); // LDA #24 ('X'), STA $1E00, JMP *
        var path = Path.ChangeExtension(Path.GetTempFileName(), ".bin");
        File.WriteAllBytes(path, rom);
        try
        {
            var built = Vic20Machine.Create(LoadRoms(dir));
            var bus = (Vic20Bus)built.Machine.Bus;
            bus.Insert(Vic20CartridgeLoader.Load(path));
            built.Machine.Run(3_000_000, CancellationToken.None);
            output.WriteLine(Screen(bus));
            Assert.Equal(0xA00Eu, built.Machine.Cpu.ProgramCounter); // kartridz przejal start (petla JMP *)
            Assert.DoesNotContain("CBM BASIC", Screen(bus));
            Assert.Contains("8 KB @ $A000", bus.Cartridge!.Description);
            bus.Eject();
            built.Machine.Run(3_000_000, CancellationToken.None);
            Assert.Contains("READY.", Screen(bus));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void BankedCrt_SwitchesBanksThroughIo2()
    {
        var chips = new List<(ushort Start, int Bank, byte[] Data)> { (0xA000, 0, [1]), (0xA000, 1, [2]) };
        var cartridge = new Vic20RomCartridge("banked", chips);
        Assert.True(cartridge.TryRead(0xA000, out var first));
        Assert.Equal(1, first);
        Assert.True(cartridge.TryWrite(0x9800, 1));
        Assert.True(cartridge.TryRead(0xA000, out var second));
        Assert.Equal(2, second);
        cartridge.Reset();
        Assert.True(cartridge.TryRead(0xA000, out var again));
        Assert.Equal(1, again);
    }

    [Fact]
    public void GenericCrt_MapsWritableChipRam()
    {
        var path = WriteCrt(0, 1, 0xA000, [0x12, 0x34]);
        try
        {
            var cartridge = Vic20CartridgeLoader.Load(path);
            Assert.True(cartridge.TryRead(0xA000, out var initial));
            Assert.Equal(0x12, initial);
            Assert.True(cartridge.TryWrite(0xA000, 0x56));
            Assert.True(cartridge.TryRead(0xA000, out var changed));
            Assert.Equal(0x56, changed);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void GenericCrt_MirrorsPartialRomAcrossWindowAndBlocksWrites()
    {
        var path = WriteCrt(0, 0, 0xA000, [0x12, 0x34]);
        try
        {
            var cartridge = Vic20CartridgeLoader.Load(path);
            Assert.True(cartridge.TryRead(0xA002, out var mirroredFirst));
            Assert.Equal(0x12, mirroredFirst);
            Assert.True(cartridge.TryRead(0xBFFF, out var mirroredLast));
            Assert.Equal(0x34, mirroredLast);
            Assert.True(cartridge.TryWrite(0xBFFF, 0x56));
            Assert.True(cartridge.TryRead(0xBFFF, out var unchanged));
            Assert.Equal(0x34, unchanged);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Crt_RejectsUnsupportedHardwareType()
    {
        var path = WriteCrt(1, 0, 0xA000, [0xEA]);
        try { Assert.Contains("typ kartridza", Assert.Throws<InvalidDataException>(() => Vic20CartridgeLoader.Load(path)).Message); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void SuperExpander_MapsThreeKbRamAlongsideRom()
    {
        var path = WriteCrt(7, 0, 0xA000, [0xEA]);
        try
        {
            var built = Vic20Machine.Create(TestRoms());
            var bus = (Vic20Bus)built.Machine.Bus;
            bus.Insert(Vic20CartridgeLoader.Load(path));
            Assert.Equal(0xEA, bus.Read(0xA000));
            bus.Write(0x0400, 0x5A);
            Assert.Equal(0x5A, bus.Read(0x0400));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void FinalExpansion_MapsFlashRegistersAndBankedRam()
    {
        var path = WriteFinalExpansionCrt();
        try
        {
            var built = Vic20Machine.Create(TestRoms());
            var bus = (Vic20Bus)built.Machine.Bus;
            bus.Insert(Vic20CartridgeLoader.Load(path));

            Assert.Equal(3, bus.Read(0xA000)); // tryb startowy pokazuje bank Flash 0 pod blokiem 5
            bus.Write(0xA000, 0); // odblokuj rejestry przez zapis do bloku 5
            bus.Write(0x9C02, 0xA0); // Super RAM, bank 0
            bus.Write(0x2000, 0x42);
            Assert.Equal(0x42, bus.Read(0x2000));
            bus.Write(0x9C02, 0xA1); // Super RAM, bank 1
            Assert.Equal(0, bus.Read(0x2000));
            bus.Write(0x2000, 0x24);
            bus.Write(0x9C02, 0xA0);
            Assert.Equal(0x42, bus.Read(0x2000));

            bus.Write(0x9C02, 0x20); // Flash program: AA/55/A0, program 0x2001
            bus.Write(0x7555, 0xAA);
            bus.Write(0x4AAA, 0x55);
            bus.Write(0x7555, 0xA0);
            bus.Write(0x2001, 0x5A);
            Assert.Equal(0x5A, bus.Read(0x2001));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(Vic20RamBlocks.At0400, 0x0400)]
    [InlineData(Vic20RamBlocks.At2000, 0x2000)]
    [InlineData(Vic20RamBlocks.At4000, 0x4000)]
    [InlineData(Vic20RamBlocks.AtA000, 0xA000)]
    public void IndependentRamBlock_MapsOnlySelectedWindow(Vic20RamBlocks selected, ushort address)
    {
        var built = Vic20Machine.Create(TestRoms(), ramBlocks: selected);
        var bus = (Vic20Bus)built.Machine.Bus;
        bus.Write(address, 0x5A);
        Assert.Equal(0x5A, bus.Read(address));
        var adjacent = address == 0x0400 ? (ushort)0x2000 : (ushort)0x0400;
        bus.Write(adjacent, 0xA5);
        Assert.NotEqual(0xA5, bus.Read(adjacent));
    }

    [Trait("Category", "Slow")]
    [Vic20RomFact]
    public void Kernal_PrintFreReflectsEachIndependentRamBlockCombination()
    {
        var roms = LoadRoms(RomDirectory()!);
        for (var mask = 0; mask < 16; mask++)
        {
            var blocks = (Vic20RamBlocks)mask;
            var built = Vic20Machine.Create(roms, ramBlocks: blocks);
            var keyboard = (IConsoleEndpoint)built.Devices["keyboard"];
            built.Machine.Run(3_000_000, CancellationToken.None);
            var bus = (Vic20Bus)built.Machine.Bus;
            var basicStart = (ushort)(bus.Read(0x2B) | (bus.Read(0x2C) << 8));
            var expectedStart = (blocks & Vic20RamBlocks.At2000) != 0 ? 0x1201
                : (blocks & Vic20RamBlocks.At0400) != 0 ? 0x0401 : 0x1001;
            Assert.Equal(expectedStart, basicStart);
            Type(built.Machine, keyboard, "print fre(0)\r");
            built.Machine.Run(1_000_000, CancellationToken.None);
            var screen = Screen(bus);
            var expectedFree = (blocks & Vic20RamBlocks.At2000) != 0
                ? (blocks & Vic20RamBlocks.At4000) != 0 ? 19_967 : 11_775
                : (blocks & Vic20RamBlocks.At0400) != 0 ? 6_655 : 3_583;
            Assert.Contains($"{expectedFree} BYTES FREE", screen);
            Assert.Contains((expectedFree - 2).ToString(System.Globalization.CultureInfo.InvariantCulture), screen);
        }
    }

    private static Vic20RomSet TestRoms()
    {
        var kernal = new byte[0x2000];
        new byte[] { 0x31, 0x33, 0x35, 0x37, 0x39, 0x2B, 0x5C, 0x14 }.CopyTo(kernal, 0);
        kernal[64] = 0xFF;
        return new Vic20RomSet(new byte[0x2000], kernal, new byte[0x1000]);
    }

    private static string WriteCrt(ushort hardwareType, ushort chipType, ushort loadAddress, byte[] payload)
    {
        var path = Path.ChangeExtension(Path.GetTempFileName(), ".crt");
        var image = new byte[0x50 + payload.Length];
        Encoding.ASCII.GetBytes("VIC20 CARTRIDGE ").CopyTo(image, 0);
        BinaryPrimitives.WriteUInt32BigEndian(image.AsSpan(0x10), 0x40);
        BinaryPrimitives.WriteUInt16BigEndian(image.AsSpan(0x16), hardwareType);
        Encoding.ASCII.GetBytes("CHIP").CopyTo(image, 0x40);
        BinaryPrimitives.WriteUInt32BigEndian(image.AsSpan(0x44), (uint)(0x10 + payload.Length));
        BinaryPrimitives.WriteUInt16BigEndian(image.AsSpan(0x48), chipType);
        BinaryPrimitives.WriteUInt16BigEndian(image.AsSpan(0x4C), loadAddress);
        BinaryPrimitives.WriteUInt16BigEndian(image.AsSpan(0x4E), (ushort)payload.Length);
        payload.CopyTo(image, 0x50);
        File.WriteAllBytes(path, image);
        return path;
    }

    private static string WriteFinalExpansionCrt()
    {
        const int packetLength = 0x2010;
        var image = new byte[0x40 + 64 * packetLength];
        Encoding.ASCII.GetBytes("VIC20 CARTRIDGE ").CopyTo(image, 0);
        BinaryPrimitives.WriteUInt32BigEndian(image.AsSpan(0x10), 0x40);
        BinaryPrimitives.WriteUInt16BigEndian(image.AsSpan(0x16), 5);
        Encoding.ASCII.GetBytes("Final Expansion").CopyTo(image, 0x20);
        for (var bank = 0; bank < 64; bank++)
        {
            var offset = 0x40 + bank * packetLength;
            Encoding.ASCII.GetBytes("CHIP").CopyTo(image, offset);
            BinaryPrimitives.WriteUInt32BigEndian(image.AsSpan(offset + 4), packetLength);
            BinaryPrimitives.WriteUInt16BigEndian(image.AsSpan(offset + 8), 2);
            BinaryPrimitives.WriteUInt16BigEndian(image.AsSpan(offset + 10), (ushort)bank);
            BinaryPrimitives.WriteUInt16BigEndian(image.AsSpan(offset + 12), 0xA000);
            BinaryPrimitives.WriteUInt16BigEndian(image.AsSpan(offset + 14), 0x2000);
            image.AsSpan(offset + 16, 0x2000).Fill(0xFF);
            image[offset + 16] = (byte)bank;
        }
        var path = Path.ChangeExtension(Path.GetTempFileName(), ".crt");
        File.WriteAllBytes(path, image);
        return path;
    }

    [Fact]
    public void Cartridge_RejectsDataOutsideWindows()
    {
        Assert.Throws<InvalidDataException>(() => new Vic20RomCartridge("bad", [(0x1000, 0, new byte[16])]));
    }

    [Trait("Category", "Slow")]
    [Vic20RomTheory("Alien-Blitz.PAL.prg", "Alphoids.prg")]
    [InlineData("Alien-Blitz.PAL.prg")]
    [InlineData("Alphoids.prg")]
    public void Prg_LoadsFromDriveAndRuns(string file)
    {
        var dir = RomDirectory()!;
        var prg = Vic20TestFiles.Find(file)!;
        var built = Vic20Machine.Create(LoadRoms(dir));
        var keys = (IConsoleEndpoint)built.Devices["keyboard"];
        var drive = built.Devices.Values.OfType<WpfApp4.Emu.Devices.Fdc.FloppyDriveSet>().Single().Drives[0];
        built.Machine.Run(3_000_000, CancellationToken.None);
        drive.Insert(prg, false);
        Type(built.Machine, keys, "load\"*\",8,1\r");
        built.Machine.Run(1_000_000, CancellationToken.None);
        var afterLoad = Screen((IMachineFrameDisplay)built.Machine.Bus);
        output.WriteLine(afterLoad);
        Assert.DoesNotContain("NOT FOUND", afterLoad);
        Type(built.Machine, keys, "run\r");
        built.Machine.Run(6_000_000, CancellationToken.None);
        Dump((IMachineFrameDisplay)built.Machine.Bus, file.Replace(".prg", string.Empty));
        output.WriteLine(Screen((IMachineFrameDisplay)built.Machine.Bus));
    }

    [Trait("Category", "Slow")]
    [Vic20RomFact("demodisk1.d64")]
    public void D64_DirectoryLists()
    {
        var dir = RomDirectory()!;
        var d64 = Vic20TestFiles.Find("demodisk1.d64")!;
        var built = Vic20Machine.Create(LoadRoms(dir));
        var keys = (IConsoleEndpoint)built.Devices["keyboard"];
        var drive = built.Devices.Values.OfType<WpfApp4.Emu.Devices.Fdc.FloppyDriveSet>().Single().Drives[0];
        built.Machine.Run(3_000_000, CancellationToken.None);
        drive.Insert(d64, false);
        Type(built.Machine, keys, "load\"$\",8\r");
        built.Machine.Run(500_000, CancellationToken.None);
        Type(built.Machine, keys, "list\r");
        built.Machine.Run(6_000_000, CancellationToken.None);
        var screen = Screen((IMachineFrameDisplay)built.Machine.Bus);
        output.WriteLine(screen);
        Assert.Contains("BLOCKS FREE", screen);
    }

    [Trait("Category", "Slow")]
    [Vic20RomFact]
    public void SaveAndLoad_ShouldRoundTripProgram()
    {
        var dir = RomDirectory()!;
        var disk = Path.ChangeExtension(Path.GetTempFileName(), ".d64");
        try
        {
            D64Image.CreateBlank(35, "SAVE TEST").Save(disk);
            var built = Vic20Machine.Create(LoadRoms(dir));
            var keys = (IConsoleEndpoint)built.Devices["keyboard"];
            var drive = built.Devices.Values.OfType<WpfApp4.Emu.Devices.Fdc.FloppyDriveSet>().Single().Drives[0];
            built.Machine.Run(3_000_000, CancellationToken.None);
            drive.Insert(disk, true);

            Type(built.Machine, keys, "10 print \"saved\"\r");
            built.Machine.Run(2_000_000, CancellationToken.None);
            Type(built.Machine, keys, "save \"test\",8\r");
            built.Machine.Run(3_000_000, CancellationToken.None);
            var afterSave = D64Image.Open(disk);
            Assert.NotNull(afterSave.Find("TEST"u8));

            Type(built.Machine, keys, "new\r");
            built.Machine.Run(500_000, CancellationToken.None);
            Type(built.Machine, keys, "load\"test\",8\r");
            built.Machine.Run(1_000_000, CancellationToken.None);
            Type(built.Machine, keys, "run\r");
            built.Machine.Run(3_000_000, CancellationToken.None);
            var screen = Screen((IMachineFrameDisplay)built.Machine.Bus);
            output.WriteLine(screen);
            Assert.Contains("SAVED", screen);
        }
        finally { File.Delete(disk); }
    }

    [Trait("Category", "Slow")]
    [Vic20RomFact("hello-vic.tap")]
    public void Tape_LoadsTapFileThroughCassettePort()
    {
        var dir = RomDirectory()!;
        var tap = Vic20TestFiles.Find("hello-vic.tap")!;
        var built = Vic20Machine.Create(LoadRoms(dir));
        var bus = (Vic20Bus)built.Machine.Bus;
        var keys = (IConsoleEndpoint)built.Devices["keyboard"];
        built.Machine.Run(3_000_000, CancellationToken.None);
        bus.Tape.Insert(tap, false);
        bus.Tape.Play();
        Type(built.Machine, keys, "load\r");
        built.Machine.Run(25_000_000, CancellationToken.None);
        var screen = Screen(bus);
        output.WriteLine(screen);
        Assert.Contains("FOUND", screen);
        var loaded = new string(Enumerable.Range(0x1000, 0x20).Select(address => (char)bus.Read((uint)address)).ToArray());
        Assert.Contains("HELLO", loaded); // ladunek „HELLO VIC” trafil do RAM (BASIC startuje pod $1001)
    }
}
