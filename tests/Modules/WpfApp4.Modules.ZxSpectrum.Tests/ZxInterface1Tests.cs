using System.IO;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.ZxSpectrum;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit;
using Xunit.Abstractions;

namespace WpfApp4.Modules.ZxSpectrum.Tests;

/// <summary>ZX Interface 1 and Microdrive, modelled on Fuse (docs/emulation/zx-interface1-microdrive.md).</summary>
public sealed class ZxInterface1Tests(ITestOutputHelper output)
{
    private const int Sector = ZxMdrCartridge.SectorLength;
    private const ushort StatusPort = 0x00EF;
    private const ushort DataPort = 0x00E7;

    // ---------- .mdr format ----------

    [Theory]
    [InlineData(10 * Sector, 10, false)]
    [InlineData(10 * Sector + 1, 10, true)]
    [InlineData(254 * Sector + 1, 254, true)]
    public void Cartridge_AcceptsValidLengths(int length, int sectors, bool protectedByte)
    {
        byte[] image = new byte[length];
        if (length % Sector == 1) image[^1] = 1;

        ZxMdrCartridge cartridge = ZxMdrCartridge.Parse(image);

        Assert.Equal(sectors, cartridge.SectorCount);
        Assert.Equal(protectedByte, cartridge.IsWriteProtected);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9 * Sector)]
    [InlineData(10 * Sector + 2)]
    [InlineData(255 * Sector)]
    public void Cartridge_RejectsInvalidLengths(int length) =>
        Assert.Throws<InvalidDataException>(() => ZxMdrCartridge.Parse(new byte[length]));

    // ---------- paging ----------

    private static ZxBus CreateBus(string modelId, out ZxInterface1 interface1)
    {
        ZxSpectrumModel model = ZxSpectrumModel.FindById(modelId)!;
        ZxUla ula = new(model.FrameTStates);
        byte[] rom = new byte[model.RomSizeBytes];
        Array.Fill(rom, (byte)0x11);
        ZxBus bus = new(model, new ZxMemory(model, rom), ula, new ZxKeyboard(ula), new ZxTapeDeck());
        byte[] shadow = new byte[ZxInterface1.RomLength];
        Array.Fill(shadow, (byte)0x22);
        interface1 = new ZxInterface1(shadow);
        bus.Interface1 = interface1;
        return bus;
    }

    [Theory]
    [InlineData(0x0008)]
    [InlineData(0x1708)]
    public void ShadowRom_PagesInBeforeTheFetch_AndMirrorsTwice(int address)
    {
        ZxBus bus = CreateBus("zx48", out ZxInterface1 interface1);

        interface1.BeforeOpcodeFetch((ushort)address);

        Assert.True(interface1.IsRomPaged);
        Assert.Equal(0x22, bus.Memory.Read(0x0000));
        Assert.Equal(0x22, bus.Memory.Read(0x3FFF));
        bus.Memory.Write(0x0000, 0x99);
        Assert.Equal(0x22, bus.Memory.Read(0x0000));
    }

    [Fact]
    public void ShadowRom_PagesOutOnlyAfterTheFetchAt0700()
    {
        ZxBus bus = CreateBus("zx48", out ZxInterface1 interface1);
        interface1.BeforeOpcodeFetch(0x0008);

        interface1.BeforeOpcodeFetch(0x0700);
        Assert.True(interface1.IsRomPaged);
        interface1.AfterOpcodeFetch(0x0700);

        Assert.False(interface1.IsRomPaged);
        Assert.Equal(0x11, bus.Memory.Read(0x0000));
    }

    [Fact]
    public void ShadowRom_Survives128Paging_AndResetPagesItOut()
    {
        ZxBus bus = CreateBus("zx128", out ZxInterface1 interface1);
        interface1.BeforeOpcodeFetch(0x0008);

        bus.Out(0x7FFD, 0x10);
        Assert.Equal(0x22, bus.Memory.Read(0x0000));
        bus.Reset();

        Assert.False(interface1.IsRomPaged);
        Assert.Equal(0x11, bus.Memory.Read(0x0000));
    }

    [Fact]
    public void Unplugging_RemovesPortsAndShadowRom()
    {
        ZxBus bus = CreateBus("zx48", out ZxInterface1 interface1);
        interface1.BeforeOpcodeFetch(0x0008);

        bus.Interface1 = null;

        Assert.Equal(0x11, bus.Memory.Read(0x0000));
        Assert.Equal(0xFF, bus.In(StatusPort));
    }

    // ---------- ports, drive selection, tape ----------

    private static void ShiftDriveBit(ZxBus bus, bool select)
    {
        byte data = (byte)(select ? 0 : 1); // COMMS DATA is inverted on the way to the drives
        bus.Out(StatusPort, (byte)(0xEC | 0x02 | data)); // clock high
        bus.Out(StatusPort, (byte)(0xEC | data));        // falling edge shifts
    }

    private static void SelectDrive(ZxBus bus, int drive)
    {
        for (int i = 8; i >= 1; i--) ShiftDriveBit(bus, i == drive);
    }

    [Fact]
    public void IdleStatus_HasDtrAndBusyLow()
    {
        ZxBus bus = CreateBus("zx48", out _);

        Assert.Equal(0xE7, bus.In(StatusPort));
    }

    [Theory]
    [InlineData(0x00FE)]
    [InlineData(0xFFFD)]
    [InlineData(0x001F)]
    public void OtherDevicesPorts_AreNotClaimed(int port)
    {
        ZxBus bus = CreateBus("zx48", out ZxInterface1 interface1);

        Assert.False(interface1.TryRead((ushort)port, out _));
    }

    [Fact]
    public void DriveSelection_ShiftsOnTheFallingEdgeThroughTheChain()
    {
        ZxBus bus = CreateBus("zx48", out ZxInterface1 interface1);

        SelectDrive(bus, 1);
        Assert.Equal([1], interface1.RunningDrives);

        ShiftDriveBit(bus, false);
        Assert.Equal([2], interface1.RunningDrives);

        SelectDrive(bus, 8);
        Assert.Equal([8], interface1.RunningDrives);

        ShiftDriveBit(bus, false);
        Assert.Empty(interface1.RunningDrives);
    }

    private static byte[] NumberedImage(int sectors)
    {
        byte[] image = new byte[sectors * Sector + 1];
        for (int i = 0; i < sectors * Sector; i++) image[i] = (byte)(i % 251);
        return image;
    }

    [Fact]
    public void Status_AlternatesGapAndSync_AndReportsWriteProtection()
    {
        ZxBus bus = CreateBus("zx48", out ZxInterface1 interface1);
        interface1.Insert(0, ZxMdrCartridge.Parse(NumberedImage(10)));
        SelectDrive(bus, 1);
        // Selecting the drive wrote the control port eight times without reading status.
        byte[] statuses = [.. Enumerable.Range(0, 32).Select(_ => bus.In(StatusPort))];

        Assert.All(statuses[..15], s => Assert.Equal(0x06, s & 0x06));
        Assert.All(statuses[15..31], s => Assert.Equal(0x00, s & 0x06));
        Assert.Equal(0x06, statuses[31] & 0x06);
        // The image is not protected, so bit 0 stays high.
        Assert.All(statuses, s => Assert.Equal(1, s & 0x01));
    }

    [Fact]
    public void DataPort_ReadsHeaderThenRecordAfterEachStatusAccess()
    {
        ZxBus bus = CreateBus("zx48", out ZxInterface1 interface1);
        byte[] image = NumberedImage(10);
        interface1.Insert(0, ZxMdrCartridge.Parse(image));
        SelectDrive(bus, 1);

        _ = bus.In(StatusPort); // aligns to the start of a block
        byte[] header = [.. Enumerable.Range(0, 15).Select(_ => bus.In(DataPort))];
        _ = bus.In(StatusPort);
        byte[] record = [.. Enumerable.Range(0, 528).Select(_ => bus.In(DataPort))];
        _ = bus.In(StatusPort);
        byte nextHeaderStart = bus.In(DataPort);

        Assert.Equal(image[..15], header);
        Assert.Equal(image[15..543], record);
        Assert.Equal(image[543], nextHeaderStart);
    }

    [Fact]
    public void Tape_WrapsAroundAtTheEnd()
    {
        ZxBus bus = CreateBus("zx48", out ZxInterface1 interface1);
        byte[] image = NumberedImage(10);
        interface1.Insert(0, ZxMdrCartridge.Parse(image));
        SelectDrive(bus, 1);
        byte first = 0;

        for (int block = 0; block < 21; block++)
        {
            _ = bus.In(StatusPort);
            first = bus.In(DataPort);
        }

        Assert.Equal(image[0], first);
    }

    [Fact]
    public void StoppedOrEmptyDrive_ReadsIdleBus()
    {
        ZxBus bus = CreateBus("zx48", out ZxInterface1 interface1);
        interface1.Insert(0, ZxMdrCartridge.Parse(NumberedImage(10)));

        Assert.Equal(0xFF, bus.In(DataPort));
        SelectDrive(bus, 2);
        Assert.Equal(0xFF, bus.In(DataPort));
    }

    // ---------- the original ROM ----------

    [Theory]
    [InlineData("if1-2.rom", "zx48")]
    [InlineData("if1-1.rom", "zx48")]
    [InlineData("if1-2.rom", "zx16")]
    [InlineData("if1-2.rom", "zxplus")]
    public void RealRom_CatListsTheCartridge_AndLoadBringsBackAProgram(string interfaceRom, string modelId)
    {
        string? mainRom = FindRom("zx-spectrum.rom");
        string? shadowRom = FindRom(interfaceRom);
        if (mainRom is null || shadowRom is null)
        {
            output.WriteLine($"Skipped: roms/zxspectrum/zx-spectrum.rom and {interfaceRom} are required.");
            return;
        }

        Spectrum spectrum = new(File.ReadAllBytes(mainRom), modelId);
        Assert.Equal(modelId, spectrum.Bus.Model.Id);
        ZxInterface1 interface1 = new(File.ReadAllBytes(shadowRom));
        interface1.Insert(0, ZxMdrCartridge.Parse(BuildCartridge("TESTCART", "hello", RemProgram())));
        spectrum.Bus.Interface1 = interface1;
        spectrum.Reset();
        spectrum.RunFrames(150);

        // CAT 1: extended mode, then SYMBOL SHIFT + 9.
        spectrum.Chord("CAPS", "SYMBOL");
        spectrum.Chord("SYMBOL", "9");
        spectrum.Chord("1");
        spectrum.Chord("ENTER");
        spectrum.RunFrames(600);
        string catalogue = spectrum.ReadScreen();
        output.WriteLine(catalogue);

        Assert.Contains("TESTCART", catalogue, StringComparison.Ordinal);
        Assert.Contains("hello", catalogue, StringComparison.Ordinal);
        Assert.Contains("0 OK", catalogue, StringComparison.Ordinal);

        // LOAD *"m";1;"hello" then LIST.
        spectrum.Chord("ENTER");
        spectrum.Chord("J");
        spectrum.Chord("SYMBOL", "B");
        spectrum.Chord("SYMBOL", "P");
        spectrum.Chord("M");
        spectrum.Chord("SYMBOL", "P");
        spectrum.Chord("SYMBOL", "O");
        spectrum.Chord("1");
        spectrum.Chord("SYMBOL", "O");
        spectrum.Chord("SYMBOL", "P");
        foreach (char letter in "hello") spectrum.Chord(char.ToUpperInvariant(letter).ToString());
        spectrum.Chord("SYMBOL", "P");
        spectrum.Chord("ENTER");
        spectrum.RunFrames(600);
        string loaded = spectrum.ReadScreen();
        output.WriteLine(loaded);
        Assert.Contains("0 OK", loaded, StringComparison.Ordinal);

        spectrum.Chord("K"); // LIST
        spectrum.Chord("ENTER");
        spectrum.RunFrames(100);
        string listing = spectrum.ReadScreen();
        output.WriteLine(listing);

        Assert.Contains("REM MICRODRIVE", listing, StringComparison.Ordinal);
        Assert.False(interface1.IsRomPaged);
    }

    [Fact]
    public void RealRom_CatWorksFrom128Basic()
    {
        string? mainRom = FindRom("zx-spectrum128.rom");
        string? shadowRom = FindRom("if1-2.rom");
        if (mainRom is null || shadowRom is null)
        {
            output.WriteLine("Skipped: roms/zxspectrum/zx-spectrum128.rom and if1-2.rom are required.");
            return;
        }

        // The text is read back with the 48K character set, held in the second half of the 128K ROM.
        byte[] rom = File.ReadAllBytes(mainRom);
        Spectrum spectrum = new(rom, "zx128", fontOffset: 0x4000 + 0x3D00);
        ZxInterface1 interface1 = new(File.ReadAllBytes(shadowRom));
        interface1.Insert(0, ZxMdrCartridge.Parse(BuildCartridge("TESTCART", "hello", RemProgram())));
        spectrum.Bus.Interface1 = interface1;
        spectrum.Reset();
        spectrum.RunFrames(250);
        spectrum.Chord("CAPS", "6"); // menu: cursor down to "128 BASIC"
        spectrum.Chord("ENTER");
        spectrum.RunFrames(100);

        foreach (char key in "CAT") spectrum.Chord(key.ToString());
        spectrum.Chord("SPACE");
        spectrum.Chord("1");
        spectrum.Chord("ENTER");
        spectrum.RunFrames(600);
        string catalogue = spectrum.ReadScreen();
        output.WriteLine(catalogue);

        Assert.Contains("TESTCART", catalogue, StringComparison.Ordinal);
        Assert.Contains("hello", catalogue, StringComparison.Ordinal);
    }

    private static string? FindRom(string name)
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "roms", "zxspectrum", name);
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }

    /// <summary>10 REM MICRODRIVE (REM is token $EA).</summary>
    private static byte[] RemProgram()
    {
        byte[] text = [0xEA, .. Encoding.ASCII.GetBytes("MICRODRIVE"), 0x0D];
        return [0x00, 0x0A, (byte)text.Length, 0x00, .. text];
    }

    /// <summary>Sector checksum used by the Interface 1 ROM: a sum modulo 255.</summary>
    private static byte Checksum(ReadOnlySpan<byte> data)
    {
        int sum = 0;
        foreach (byte value in data) sum = (sum + value) % 255;
        return (byte)sum;
    }

    /// <summary>A formatted cartridge holding one BASIC program in a single record.</summary>
    private static byte[] BuildCartridge(string cartridgeName, string fileName, byte[] program)
    {
        const int sectors = 180;
        byte[] image = new byte[sectors * Sector + 1];
        for (int i = 0; i < sectors; i++)
        {
            Span<byte> sector = image.AsSpan(i * Sector, Sector);
            sector[0] = 0x01;
            sector[1] = (byte)(sectors - i);
            Encoding.ASCII.GetBytes(cartridgeName.PadRight(10), sector.Slice(4, 10));
            sector[14] = Checksum(sector[..14]);

            Span<byte> record = sector[15..];
            if (i == 5)
            {
                // File data starts with the 9-byte tape-style header: type, length, start, program length, line.
                byte[] data =
                [
                    0x00, (byte)program.Length, 0x00, 0xCB, 0x5C, (byte)program.Length, 0x00, 0x00, 0x80,
                    .. program
                ];
                record[0] = 0x06; // last record of a file saved with SAVE
                record[2] = (byte)data.Length;
                Encoding.ASCII.GetBytes(fileName.PadRight(10), record.Slice(4, 10));
                data.CopyTo(record[15..]);
            }

            record[14] = Checksum(record[..14]);
            sector[542] = Checksum(sector.Slice(30, 512));
        }

        return image;
    }

    /// <summary>A machine driven through its keyboard matrix, with the screen read back as text.</summary>
    internal sealed class Spectrum
    {
        private readonly byte[] _rom;
        private readonly BuiltMachine _built;

        private readonly int _fontOffset;
        private readonly int _frameTStates;

        public Spectrum(byte[] rom, string modelId = "zx48", int fontOffset = 0x3D00, byte[]? trdosRom = null)
        {
            _rom = rom;
            _fontOffset = fontOffset;
            ZxSpectrumModel model = ZxSpectrumModel.FindById(modelId)!;
            _frameTStates = model.FrameTStates;
            _built = ZxMachine.Create(model, rom, trdosRom);
            Bus = (ZxBus)_built.Devices["bus"];
        }

        public ZxBus Bus { get; }

        public void Reset() => _built.Machine.Reset();

        public void RunFrames(int frames)
        {
            for (int i = 0; i < frames; i++) _ = _built.Machine.Run(_frameTStates, CancellationToken.None);
        }

        public void Chord(params string[] keys)
        {
            foreach (string key in keys) Assert.True(Bus.Keyboard.TrySetKey(key, true), key);
            RunFrames(5);
            foreach (string key in keys) _ = Bus.Keyboard.TrySetKey(key, false);
            RunFrames(5);
        }

        public string ReadScreen()
        {
            ReadOnlySpan<byte> screen = Bus.Memory.GetScreenBankSpan();
            StringBuilder text = new();
            Span<byte> cell = stackalloc byte[8];
            for (int row = 0; row < 24; row++)
            {
                for (int column = 0; column < 32; column++)
                {
                    for (int line = 0; line < 8; line++)
                    {
                        int y = (row * 8) + line;
                        cell[line] = screen[((y & 0xC0) << 5) | ((y & 7) << 8) | ((y & 0x38) << 2) | column];
                    }

                    text.Append(Recognise(cell));
                }

                text.Append('\n');
            }

            return text.ToString();
        }

        private char Recognise(ReadOnlySpan<byte> cell)
        {
            for (int code = 32; code < 128; code++)
            {
                ReadOnlySpan<byte> glyph = _rom.AsSpan(_fontOffset + ((code - 32) * 8), 8);
                bool plain = true;
                bool inverse = true;
                for (int i = 0; i < 8; i++)
                {
                    plain &= cell[i] == glyph[i];
                    inverse &= cell[i] == (byte)~glyph[i];
                }

                if (plain || (inverse && code != 32)) return (char)code;
            }

            return '?';
        }
    }
}
