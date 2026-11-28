using System.IO;
using System.Text;
using WpfApp4.Emu.Machines.ZxSpectrum;
using Xunit;
using Xunit.Abstractions;

namespace WpfApp4.Modules.ZxSpectrum.Tests;

/// <summary>
/// Beta 128 as built into the Pentagon. Source: Fuse 1.6.0 z80/z80_ops.c (paging), peripherals/disk/beta.c
/// (system register $FF) and machines/pentagon.c (ports).
/// </summary>
public sealed class ZxBetaDiskTests(ITestOutputHelper output)
{
    private static readonly ZxSpectrumModel Pentagon = ZxSpectrumModel.FindById("pentagon128")!;

    private static (ZxBus Bus, ZxBetaDisk Beta) Create()
    {
        byte[] trdos = new byte[ZxBetaDisk.RomLength];
        trdos[0] = 0xD0;
        ZxUla ula = new(Pentagon.FrameTStates);
        ZxBus bus = new(Pentagon, new ZxMemory(Pentagon, new byte[Pentagon.RomSizeBytes]), ula, new ZxKeyboard(ula), new ZxTapeDeck());
        ZxBetaDisk beta = new(trdos, Pentagon.ClockHz);
        bus.BetaDisk = beta;
        bus.Reset();
        return (bus, beta);
    }

    [Fact]
    public void Pentagon_HasItsOwnTimingAndABetaDiskInsteadOfAPlus3Controller()
    {
        (ZxBus bus, _) = Create();

        Assert.Equal((71_680, 3_584_000L, 32_768), (Pentagon.FrameTStates, Pentagon.ClockHz, Pentagon.RomSizeBytes));
        Assert.True(Pentagon.HasBetaDisk && Pentagon.HasFloppyDrive && Pentagon.HasAy && Pentagon.Has128Paging);
        Assert.Null(bus.Fdc);
    }

    [Fact]
    public void BetaRom_PagesInAt3Dxx_OnlyWith48Basic_AndOutAbove3FFF()
    {
        (ZxBus bus, ZxBetaDisk beta) = Create();
        Assert.False(beta.IsPaged); // reset shows the 128 menu

        bus.Memory.WritePaging128(0x10); // 48 BASIC
        beta.BeforeOpcodeFetch(0x4000);
        Assert.False(beta.IsPaged);

        beta.BeforeOpcodeFetch(0x3CFF);
        beta.BeforeOpcodeFetch(0x3E00);
        Assert.False(beta.IsPaged);
        beta.BeforeOpcodeFetch(0x3D13);
        Assert.True(beta.IsPaged);
        Assert.Equal(0xD0, bus.Read(0x0000));

        beta.BeforeOpcodeFetch(0x3FFF);
        Assert.True(beta.IsPaged);
        beta.BeforeOpcodeFetch(0x8000);
        Assert.False(beta.IsPaged);
        Assert.Equal(0x00, bus.Read(0x0000));

        bus.Memory.WritePaging128(0x00); // 128 editor ROM: no trap
        beta.BeforeOpcodeFetch(0x3D00);
        Assert.False(beta.IsPaged);
    }

    [Fact]
    public void DiskPorts_ExistOnlyWhileTheBetaRomIsPaged()
    {
        (ZxBus bus, ZxBetaDisk beta) = Create();
        bus.SetJoystick(1, WpfApp4.Emu.Abstractions.JoystickButtons.Fire);
        bus.Memory.WritePaging128(0x10);
        beta.BeforeOpcodeFetch(0x3D00);

        bus.Out(0x003F, 0x2A); // track register
        Assert.Equal(0x2A, bus.In(0x003F));
        Assert.Equal(0, bus.In(0x00FF) & 0x3F); // only INTRQ and DRQ are driven

        beta.BeforeOpcodeFetch(0x4000);

        // Port $1F is shared: outside TR-DOS it is the Kempston joystick.
        Assert.Equal(0x10, bus.In(0x001F));
        Assert.Equal(0xFF, bus.In(0x00FF));
    }

    [Fact]
    public void TrdImage_UsesTheDiskTypeByte_AndPadsShortImages()
    {
        byte[] image = new byte[4096];
        image[0x8E3] = 0x16; // 80 tracks, two sides
        image[256] = 0x77;

        ZxTrdImage disk = ZxTrdImage.Load(image);

        Assert.Equal((80, 2, 16, 256, false), (disk.Tracks, disk.Sides, disk.SectorsPerTrack, disk.SectorSize, disk.IsWritable));
        Assert.Equal(0x77, disk.ReadSector(0, 0, 2).Span[0]);
        Assert.Equal(0x00, disk.ReadSector(79, 1, 16).Span[255]);

        image[0x8E3] = 0x19;
        Assert.Equal((40, 1), (ZxTrdImage.Load(image).Tracks, ZxTrdImage.Load(image).Sides));
    }

    [Theory]
    [InlineData(2048, 0x16)] // too short to hold the disk information sector
    [InlineData(4097, 0x16)] // not whole sectors
    [InlineData(4096, 0x00)] // not a TR-DOS disk
    [InlineData(655_616, 0x16)] // longer than the largest disk
    public void TrdImage_RejectsWhatIsNotATrDosDisk(int length, byte type)
    {
        byte[] image = new byte[length];
        if (length > 0x8E3) image[0x8E3] = type;

        Assert.Throws<InvalidDataException>(() => ZxTrdImage.Load(image));
    }

    [Fact]
    public void Session_MountsATrdOnThePentagon_AndRefusesOtherImages()
    {
        WpfApp4.Modules.ZxSpectrum.Services.ZxSpectrumEmulatorSession session = new();
        session.Reconfigure(Pentagon);
        if (!session.HasValidRoms || FindRom("trdos.rom") is null) return;
        string directory = Directory.CreateTempSubdirectory("wpfapp4-trd-").FullName;
        try
        {
            string disk = Path.Combine(directory, "games.trd");
            File.WriteAllBytes(disk, BuildDisk("GAMES", "hello", [0x00]));
            string notADisk = Path.Combine(directory, "bad.trd");
            File.WriteAllBytes(notADisk, new byte[100]);

            Assert.True(session.InsertDisk(disk));
            Assert.Equal(disk, session.MountedDiskPath);
            Assert.False(session.InsertDisk(notADisk));
            Assert.Contains(".trd", session.LastError, StringComparison.Ordinal);
            Assert.Equal(disk, session.MountedDiskPath);
            Assert.True(session.EjectDisk());
            Assert.Null(session.MountedDiskPath);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void OriginalRoms_ListAndLoadFromATrdDisk()
    {
        if (FindRom("zx-spectrum-pentagon.rom") is not string main || FindRom("trdos.rom") is not string dos) return;
        // The menu and TR-DOS print with the 48 BASIC character set (second ROM).
        ZxInterface1Tests.Spectrum spectrum = new(File.ReadAllBytes(main), "pentagon128", fontOffset: 0x4000 + 0x3D00, File.ReadAllBytes(dos));
        byte[] program = [0x00, 0x0A, 0x0A, 0x00, 0xEA, .. Encoding.ASCII.GetBytes("PENTAGON"), 0x0D]; // 10 REM PENTAGON
        spectrum.Bus.BetaDisk!.Insert(0, ZxTrdImage.Load(BuildDisk("GAMES", "hello", program)));

        spectrum.RunFrames(200);
        Assert.Contains("TR-DOS", spectrum.ReadScreen(), StringComparison.Ordinal);

        for (int i = 0; i < 4; i++) spectrum.Chord("SHIFT", "6"); // cursor down to the TR-DOS menu entry
        spectrum.RunFrames(10);
        spectrum.Chord("ENTER");
        spectrum.RunFrames(150);
        Assert.Contains("* TR-DOS Ver 5.03 *", spectrum.ReadScreen(), StringComparison.Ordinal);

        spectrum.Chord("K"); // LIST
        spectrum.Chord("ENTER");
        spectrum.RunFrames(300);
        string catalogue = spectrum.ReadScreen();
        output.WriteLine(catalogue);
        Assert.Contains("Title: GAMES", catalogue, StringComparison.Ordinal);
        Assert.Contains("hello   <B>", catalogue, StringComparison.Ordinal);

        // LOAD "hello": the file is on cylinder 1, side 1, so the head has to step and switch sides.
        spectrum.Chord("J");
        spectrum.Chord("SYM", "P");
        foreach (char key in "HELLO") spectrum.Chord(key.ToString());
        spectrum.Chord("SYM", "P");
        spectrum.Chord("ENTER");
        spectrum.RunFrames(500);
        output.WriteLine(spectrum.ReadScreen());

        int prog = spectrum.Bus.Read(0x5C53) | (spectrum.Bus.Read(0x5C54) << 8);
        Assert.Equal(program, Enumerable.Range(0, program.Length).Select(i => spectrum.Bus.Read((ushort)(prog + i))).ToArray());
    }

    /// <summary>A double-sided 80-track disk with one BASIC file in the catalogue.</summary>
    private static byte[] BuildDisk(string label, string fileName, byte[] program)
    {
        const int logicalTrack = 3; // cylinder 1, side 1
        byte[] image = new byte[(logicalTrack + 1) * 4096];
        // A BASIC file: the program, then the autostart marker $80 $AA and a line number (none here).
        byte[] data = [.. program, 0x80, 0xAA, 0x00, 0x80];
        data.CopyTo(image, logicalTrack * 4096);

        Span<byte> entry = image.AsSpan(0, 16);
        // TR-DOS names are case sensitive; the keyboard types lower case.
        Encoding.ASCII.GetBytes(fileName.PadRight(8), entry[..8]);
        entry[8] = (byte)'B';
        entry[9] = (byte)program.Length; // length with variables
        entry[11] = (byte)program.Length; // length of the program alone
        entry[13] = 1; // length in sectors
        entry[15] = logicalTrack;

        Span<byte> info = image.AsSpan(8 * 256, 256);
        info[0xE1] = 0; // first free sector
        info[0xE2] = 2; // first free track
        info[0xE3] = 0x16;
        info[0xE4] = 1; // files
        info[0xE5] = 0xEF; // 2543 free sectors
        info[0xE6] = 0x09;
        info[0xE7] = 0x10; // TR-DOS marker
        Encoding.ASCII.GetBytes(label.PadRight(8), info.Slice(0xF5, 8));
        return image;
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
}
