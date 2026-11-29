using WpfApp4.Emu.Machines.Commodore;
using System.Globalization;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Console;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.Plus4;
using WpfApp4.Emu.Runtime;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Plus4.Tests;

/// <summary>Commodore 16 / Plus/4 z prawdziwymi ROM-ami w roms/plus4/; pomijany, gdy ich brak.</summary>
public sealed class Plus4MachineTests(ITestOutputHelper output)
{
    private static readonly int[] TapBlocks34 = [3, 4];
    private static readonly int[] TapBlocks21 = [2, 1];
    private static Plus4RomSet LoadRoms(string dir, bool includeFunctionRoms = true) => new(
        File.ReadAllBytes(Path.Combine(dir, "plus4-basic.318006-01.bin")),
        File.ReadAllBytes(Path.Combine(dir, "plus4-kernal.318005-05.bin")),
        includeFunctionRoms ? File.ReadAllBytes(Path.Combine(dir, "plus4-3plus1-lo.317053-01.bin")) : null,
        includeFunctionRoms ? File.ReadAllBytes(Path.Combine(dir, "plus4-3plus1-hi.317054-01.bin")) : null);

    private static string Screen(IMachineFrameDisplay display)
    {
        var cells = display.TextCells;
        var text = new StringBuilder();
        for (var index = 0; index < cells.Length; index++)
        {
            var code = cells[index] & 0x7F;
            text.Append(code switch { 0 => '@', >= 1 and <= 26 => (char)('A' + code - 1), >= 32 and <= 63 => (char)code, _ => '.' });
            if ((index + 1) % display.Columns == 0) text.AppendLine();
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

    [Trait("Category", "Slow")]
    [Plus4RomTheory]
    [InlineData(Plus4Model.Plus4, 64, 60671)]
    [InlineData(Plus4Model.C16, 16, 12277)]
    [InlineData(Plus4Model.C116, 16, 12277)]
    public void Boots_ToBasicReady_AndDrawsFrame(Plus4Model model, int ramKb, int freeBytes)
    {
        var dir = Plus4TestFiles.RomDirectory()!;
        var built = Plus4Machine.Create(LoadRoms(dir, model == Plus4Model.Plus4), pal: true, ramKb);
        built.Machine.Run(4_000_000, CancellationToken.None);
        var display = (IMachineFrameDisplay)built.Machine.Bus;
        var screen = Screen(display);
        output.WriteLine(screen);
        Dump(display, $"plus4_boot_{ramKb}");
        Assert.Contains("COMMODORE BASIC V3.5", screen);
        Assert.Contains($"{freeBytes} BYTES FREE", screen);
        Assert.Contains("READY.", screen);
        Assert.True(display.FrameVersion > 1);
    }

    [Trait("Category", "Slow")]
    [Plus4RomFact]
    public void Keyboard_TypesBasicProgram()
    {
        var dir = Plus4TestFiles.RomDirectory()!;
        var built = Plus4Machine.Create(LoadRoms(dir));
        var keys = (IConsoleEndpoint)built.Devices["keyboard"];
        built.Machine.Run(4_000_000, CancellationToken.None);
        Type(built.Machine, keys, "print 6*7\r");
        built.Machine.Run(1_000_000, CancellationToken.None);
        var screen = Screen((IMachineFrameDisplay)built.Machine.Bus);
        output.WriteLine(screen);
        Assert.Contains(" 42", screen);
    }

    [Trait("Category", "Slow")]
    [Plus4RomFact("ted_storm.prg")]
    public void Prg_LoadsFromDrive_RunsAndMakesSound()
    {
        var dir = Plus4TestFiles.RomDirectory()!;
        var prg = Plus4TestFiles.Find("ted_storm.prg")!;
        var built = Plus4Machine.Create(LoadRoms(dir));
        var keys = (IConsoleEndpoint)built.Devices["keyboard"];
        var drive = built.Devices.Values.OfType<WpfApp4.Emu.Devices.Fdc.FloppyDriveSet>().Single().Drives[0];
        var bus = (Plus4Bus)built.Machine.Bus;
        built.Machine.Run(4_000_000, CancellationToken.None);
        drive.Insert(prg, false);
        Type(built.Machine, keys, "load\"*\",8\r");
        built.Machine.Run(1_000_000, CancellationToken.None);
        output.WriteLine($"vec032E={bus.Read(0x32E):X2}{bus.Read(0x32F):X2} AB={bus.Read(0xAB):X2} AE={bus.Read(0xAE):X2} AD={bus.Read(0xAD):X2}");
        var afterLoad = Screen(bus);
        output.WriteLine(afterLoad);
        Assert.DoesNotContain("NOT FOUND", afterLoad);
        Assert.DoesNotContain("ERROR", afterLoad);
        Assert.True(bus.Read(0x2E) > 0x10, "BASIC powinien dostac koniec programu");
        Type(built.Machine, keys, "run\r");
        built.Machine.Run(4_000_000, CancellationToken.None);
        output.WriteLine(Screen(bus));
        var samples = new short[4096];
        bus.ReadSamples(samples);
        Assert.Contains(samples, static sample => sample != 0);
    }

    [Trait("Category", "Slow")]
    [Plus4RomTheory("t116006_strange_odyssey_317043-01.bin")]
    [InlineData("t116006_strange_odyssey_317043-01.bin")]
    public void Cartridge_BootsAndEjectsBackToBasic(string file)
    {
        var dir = Plus4TestFiles.RomDirectory()!;
        var path = Plus4TestFiles.Find(file)!;
        var built = Plus4Machine.Create(LoadRoms(dir));
        var bus = (Plus4Bus)built.Machine.Bus;
        built.Machine.Run(4_000_000, CancellationToken.None);
        bus.Insert(Plus4Cartridge.Load(path));
        built.Machine.Run(6_000_000, CancellationToken.None);
        var screen = Screen(bus);
        output.WriteLine(screen);
        Dump(bus, "plus4_cart");
        Assert.NotNull(bus.Cartridge);
        Assert.DoesNotContain("COMMODORE BASIC V3.5", screen);
        bus.Eject();
        built.Machine.Run(4_000_000, CancellationToken.None);
        Assert.Contains("COMMODORE BASIC V3.5", Screen(bus));
    }

    [Fact]
    public void ParseTap_ReadsPulses()
    {
        var data = new byte[20 + 6];
        "C16-TAPE-RAW"u8.CopyTo(data);
        data[12] = 2;
        BitConverter.GetBytes(6).CopyTo(data, 16);
        new byte[] { 0x30, 0x40, 0x00, 0x23, 0x01, 0x00 }.CopyTo(data, 20);
        Assert.Equal([0x30 * 8, 0x40 * 8, 0x123], Plus4TapeDeck.ParseTap(data));
        Assert.Throws<InvalidDataException>(() => Plus4TapeDeck.ParseTap(new byte[32]));
    }

    [Fact]
    public void ParseTap_RejectsTruncatedExtendedPulse()
    {
        var data = new byte[22];
        "C64-TAPE-RAW"u8.CopyTo(data);
        data[12] = 1;
        BitConverter.GetBytes(2).CopyTo(data, 16);
        data[20] = 0;
        Assert.Throws<InvalidDataException>(() => Plus4TapeDeck.ParseTap(data));
    }

    [Fact]
    public void TapWriter_RoundTripsShortAndExtendedPulses()
    {
        var pulses = new[] { 0x30 * 8, 0x123, 256 * 8 };

        var image = WpfApp4.Emu.Devices.Cassette.TapDeckBase.CreateTap(pulses, c16: true);

        Assert.Equal(2, image[12]);
        Assert.Equal(2, image[13]);
        Assert.Equal(pulses, Plus4TapeDeck.ParseTap(image));
    }

    [Fact]
    public void TapWriter_EmitsVic20PlatformAndRejectsMismatchedC16Platform()
    {
        var image = WpfApp4.Emu.Devices.Cassette.TapDeckBase.CreateTap([8], c16: false, platform: 1);

        Assert.Equal(1, image[13]);
        Assert.Throws<ArgumentOutOfRangeException>(() => WpfApp4.Emu.Devices.Cassette.TapDeckBase.CreateTap([8], c16: true, platform: 1));
    }

    [Fact]
    public void Tape_RecordOnBlankTap_PersistsEdgesAndCanPlayThemBack()
    {
        var path = Path.Combine(Path.GetTempPath(), $"plus4-record-{Guid.NewGuid():N}.tap");
        try
        {
            var kernal = new byte[Plus4RomSet.RomSize];
            new byte[] { 0x14, 0x0D, 0x5C, 0x8C, 0x85, 0x89, 0x86, 0x40 }.CopyTo(kernal, 0x100);
            var roms = new Plus4RomSet(new byte[Plus4RomSet.RomSize], kernal);
            var bus = (Plus4Bus)Plus4Machine.Create(roms).Machine.Bus;
            bus.Write(0x0000, 0x0A); // DDR: motor i CAS_WRITE jako wyjście
            bus.Write(0x0001, 0x02); // silnik włączony, CAS_WRITE wysoko

            bus.Tape.Insert(path, writable: true);

            Assert.True(bus.Tape.HasTape);
            Assert.True(bus.Tape.IsWritable);
            Assert.Equal(CassetteMode.Stopped, bus.Tape.Mode);
            bus.Tape.Record();
            Assert.True(bus.Tape.PlayPressed);
            bus.Advance(3);
            bus.Write(0x0001, 0x00);
            bus.Advance(4);
            bus.Write(0x0001, 0x02);
            bus.Advance(5);
            bus.Tape.Stop();

            var bytes = File.ReadAllBytes(path);
            Assert.Equal(2, bytes[12]);
            Assert.Equal(2, bytes[13]);
            Assert.Equal(TapBlocks34, Plus4TapeDeck.ParseTap(bytes));

            var playback = new Plus4TapeDeck(() => true, clockHz: 1000);
            playback.Insert(path, writable: false);
            playback.Play();
            playback.Advance(3);
            Assert.True(playback.ReadLevel);
            playback.Advance(4);
            Assert.False(playback.ReadLevel);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void Tape_EjectFlushesRecordingToExistingTap()
    {
        var path = Path.Combine(Path.GetTempPath(), $"plus4-eject-{Guid.NewGuid():N}.tap");
        try
        {
            File.WriteAllBytes(path, WpfApp4.Emu.Devices.Cassette.TapDeckBase.CreateTap([], c16: true));
            var writeHigh = false;
            var deck = new Plus4TapeDeck(() => true, clockHz: 1000, writeLevel: () => writeHigh);
            deck.Insert(path, writable: true);
            deck.Record();
            deck.Advance(2);
            writeHigh = true;
            deck.Advance(1);
            writeHigh = false;
            deck.Advance(1);
            deck.Eject();

            Assert.False(deck.HasTape);
            Assert.Equal(TapBlocks21, Plus4TapeDeck.ParseTap(File.ReadAllBytes(path)));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Theory]
    [InlineData("C64-TAPE-RAW", 0, 0x00, 1, 2048)]
    [InlineData("C64-TAPE-RAW", 1, 0x01, 4, 0x123)]
    [InlineData("C16-TAPE-RAW", 2, 0x02, 4, 0x123)]
    public void ParseTap_AcceptsSupportedVersions(string signature, byte version, byte platform, int dataLength, int expectedCycles)
    {
        var data = new byte[20 + dataLength];
        System.Text.Encoding.ASCII.GetBytes(signature).CopyTo(data, 0);
        data[12] = version;
        data[13] = platform;
        BitConverter.GetBytes(dataLength).CopyTo(data, 16);
        data[20] = 0;
        if (dataLength == 4)
        {
            data[21] = 0x23;
            data[22] = 0x01;
            data[23] = 0x00;
        }

        Assert.Equal([expectedCycles], Plus4TapeDeck.ParseTap(data));
    }

    [Theory]
    [InlineData("C64-TAPE-RAW", 2)]
    [InlineData("C16-TAPE-RAW", 1)]
    public void ParseTap_RejectsUnsupportedSignatureVersionPair(string signature, byte version)
    {
        var data = new byte[21];
        System.Text.Encoding.ASCII.GetBytes(signature).CopyTo(data, 0);
        data[12] = version;
        BitConverter.GetBytes(1).CopyTo(data, 16);
        data[20] = 1;

        Assert.Throws<InvalidDataException>(() => Plus4TapeDeck.ParseTap(data));
    }

    [Trait("Category", "Slow")]
    [Plus4RomFact("nuclear_tension.tap")]
    public void Tape_FindsProgramOnRealTapFile()
    {
        // Prawdziwy obraz TAP v2 (Nuclear Tension, zimmers.net/pub/cbm/plus4/Demos/TCFS): wymaga biegunowosci niskiej pierwszej polowki, podwojnego zegara TED przy wygaszonym ekranie i timerow 1/cykl.
        var dir = Plus4TestFiles.RomDirectory()!;
        var tap = Plus4TestFiles.Find("nuclear_tension.tap")!;
        var built = Plus4Machine.Create(LoadRoms(dir));
        var keys = (IConsoleEndpoint)built.Devices["keyboard"];
        var bus = (Plus4Bus)built.Machine.Bus;
        built.Machine.Run(4_000_000, CancellationToken.None);
        bus.Tape.Insert(tap, false);
        bus.Tape.Play();
        Type(built.Machine, keys, "load" + (char)13);
        var found = false;
        for (var i = 0; i < 400 && !found; i++)
        {
            built.Machine.Run(100_000, CancellationToken.None);
            found = Screen(bus).Contains("FOUND", StringComparison.Ordinal);
        }
        output.WriteLine(Screen(bus));
        Assert.True(found, "KERNAL powinien znalezc plik na tasmie (FOUND)");
    }

    [Plus4RomTheory]
    [InlineData(1, JoystickButtons.Up, 0xFA, 0xFE)]
    [InlineData(1, JoystickButtons.Down | JoystickButtons.Fire, 0xFA, 0xBD)]
    [InlineData(2, JoystickButtons.Left, 0xFD, 0xFB)]
    [InlineData(2, JoystickButtons.Right, 0xFD, 0xF7)]
    [InlineData(2, JoystickButtons.Fire, 0xFD, 0xBF)]
    public void Joystick_AppearsOnTedKeyboardPortAsBasicExpects(int port, JoystickButtons buttons, int select, int expected)
    {
        // Wartosci wyboru $FA / $FD i dekodowanie bitow pochodza z funkcji JOY w BASIC-u 3.5 ($BFC1); wybrany port ma linie, drugi pozostaje nieaktywny.
        var dir = Plus4TestFiles.RomDirectory()!;
        var built = Plus4Machine.Create(LoadRoms(dir));
        var bus = (Plus4Bus)built.Machine.Bus;
        bus.SetJoystick(port, buttons);
        bus.Write(0xFD30, 0xFF);
        bus.Write(0xFF08, (byte)select);
        Assert.Equal((byte)expected, bus.Read(0xFF08));
        bus.Write(0xFF08, (byte)(select ^ 0x06)); // wybor drugiego portu: bez linii
        Assert.Equal(0xFF, bus.Read(0xFF08) | 0x00);
    }

    [Trait("Category", "Slow")]
    [Plus4RomFact]
    public void SaveAndLoad_ShouldRoundTripProgram()
    {
        var dir = Plus4TestFiles.RomDirectory()!;
        var disk = Path.ChangeExtension(Path.GetTempFileName(), ".d64");
        try
        {
            D64Image.CreateBlank(35, "SAVE TEST").Save(disk);
            var built = Plus4Machine.Create(LoadRoms(dir));
            var keys = (IConsoleEndpoint)built.Devices["keyboard"];
            var drive = built.Devices.Values.OfType<WpfApp4.Emu.Devices.Fdc.FloppyDriveSet>().Single().Drives[0];
            built.Machine.Run(4_000_000, CancellationToken.None);
            drive.Insert(disk, true);

            Type(built.Machine, keys, "10 print \"saved\"\r");
            built.Machine.Run(500_000, CancellationToken.None);
            Type(built.Machine, keys, "save\"test\",8\r");
            built.Machine.Run(2_000_000, CancellationToken.None);
            Assert.NotNull(D64Image.Open(disk).Find("TEST"u8));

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
    [Plus4RomTheory]
    [InlineData(2, JoystickButtons.Right, "3")]
    public void Joystick_IsReadByBasicJoyFunction(int port, JoystickButtons buttons, string expected)
    {
        var dir = Plus4TestFiles.RomDirectory()!;
        var built = Plus4Machine.Create(LoadRoms(dir));
        var keys = (IConsoleEndpoint)built.Devices["keyboard"];
        var bus = (Plus4Bus)built.Machine.Bus;
        built.Machine.Run(4_000_000, CancellationToken.None);
        Type(built.Machine, keys, "print joy(" + port + ")"); // joystick zakloca skanowanie klawiatury (jak na prawdziwym Plus/4), wiec wciskamy go po wpisaniu polecenia
        bus.SetJoystick(port, buttons);
        Type(built.Machine, keys, ((char)13).ToString());
        built.Machine.Run(1_000_000, CancellationToken.None);
        Assert.Contains(" " + expected, Screen(bus));
    }
}
