using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>
/// Karta XT-IDE i obraz dysku twardego (T12.03). Źródło zachowania: wpf-app src/Emulation/Devices/WpfApp.Emu.Devices/Hdd
/// (XtIdeController.cs: rejestry 300h–30Eh z zamienionymi A0/A3, 506h = status alternatywny; HardDisk.cs: geometria i
/// odczyt sektorów) oraz wpf-app test HardDiskTests.cs (IDENTIFY, CHS, zapis, brak nośnika).
/// Test z prawdziwym ROM-em XT-IDE pomija się bez lokalnego pliku roms/ibm-pc-5150/XTIDE_UNIVERSAL_BIOS_r625_XT_300H.ROM.
/// </summary>
public sealed class XtIdeControllerTests : IDisposable
{
    private const int Cylinders = 4, Heads = 16, SectorsPerTrack = 63;
    private const int TotalSectors = Cylinders * Heads * SectorsPerTrack; // 4032 sektory = 2 MB

    private static readonly MachineProfile XtProfile = new(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);
    private readonly List<string> _files = [];
    private readonly List<IDisposable> _images = [];

    public void Dispose()
    {
        foreach (var image in _images) image.Dispose(); // najpierw puść uchwyty, potem usuń pliki
        foreach (var file in _files) File.Delete(file);
    }

    private static byte Pattern(long offset) => (byte)((offset * 31) ^ (offset >> 9));

    private string CreateImage()
    {
        var path = Path.Combine(Path.GetTempPath(), $"wpfapp4-xtide-{Guid.NewGuid():N}.img");
        _files.Add(path);
        var data = new byte[TotalSectors * RawHardDiskImage.SectorSize];
        for (var i = 0; i < data.Length; i++) data[i] = Pattern(i);
        File.WriteAllBytes(path, data);
        return path;
    }

    private static (PcBus Bus, XtIdeController Xt) BuildXt(ReadOnlyMemory<byte>? rom = null, int romAddress = 0xC8000)
    {
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xF4);
        var hardware = new PcHardware(DriveB: false, XtIde: true, XtIdeRomAddress: romAddress);
        var built = PcMachine.Create(XtProfile, bios, hardware, default, rom ?? default);
        var bus = (PcBus)built.Machine.Bus;
        return (bus, bus.XtIde ?? throw new InvalidOperationException("Brak XT-IDE."));
    }

    private void Mount(PcBus bus, XtIdeController xt, string path, bool writable)
    {
        var image = RawHardDiskImage.Open(path, writable);
        _images.Add(image);
        xt.Drive.Attach(image, Path.GetFileName(path));
        bus.Advance(1); // wymiana nośnika przechodzi do kontrolera przy następnym kroku magistrali
    }

    private static ushort ReadWord(PcBus bus) => (ushort)(bus.In(0x300) | (bus.In(0x301) << 8));

    private static void WriteWord(PcBus bus, ushort word)
    {
        bus.Out(0x300, (byte)word);
        bus.Out(0x301, (byte)(word >> 8));
    }

    [Fact]
    public void Ports_AreAbsentWithoutCard()
    {
        var bus = (PcBus)PcMachine.Create(XtProfile, new byte[0x10000], new PcHardware(DriveB: false)).Machine.Bus;

        bus.XtIde.Should().BeNull();
        bus.In(0x300).Should().Be(0xFF);
    }

    [Fact]
    public void AltStatusAt506_MirrorsCommandStatus()
    {
        var (bus, _) = BuildXt();

        bus.In(0x506).Should().Be(bus.In(0x30E));
    }

    [Fact]
    public void Identify_ReportsGeometryAndLbaSectorCount()
    {
        var (bus, xt) = BuildXt();
        Mount(bus, xt, CreateImage(), writable: false);

        bus.Out(0x306, 0xA0);
        bus.Out(0x30E, 0xEC); // IDENTIFY DEVICE
        (bus.In(0x30E) & 0x08).Should().Be(0x08); // DRQ

        var words = new ushort[256];
        for (var i = 0; i < words.Length; i++) words[i] = ReadWord(bus);
        words[1].Should().Be(Cylinders);
        words[3].Should().Be(Heads);
        words[6].Should().Be(SectorsPerTrack);
        words[49].Should().Be(1 << 9); // LBA
        ((uint)words[60] | ((uint)words[61] << 16)).Should().Be(TotalSectors);
    }

    [Fact]
    public void ReadSector_ByChs_ReturnsImageBytesInWordOrder()
    {
        var (bus, xt) = BuildXt();
        Mount(bus, xt, CreateImage(), writable: false);

        bus.Out(0x302, 1);   // liczba sektorów
        bus.Out(0x30A, 3);   // numer sektora (CHS)
        bus.Out(0x304, 1);   // cylinder, bajt niski
        bus.Out(0x30C, 0);
        bus.Out(0x306, 0xA2); // głowica 2
        bus.Out(0x30E, 0x20); // READ SECTORS
        var lba = (1L * Heads + 2) * SectorsPerTrack + (3 - 1);
        for (var i = 0; i < 256; i++)
        {
            var offset = (lba * 512) + (i * 2);
            ReadWord(bus).Should().Be((ushort)(Pattern(offset) | (Pattern(offset + 1) << 8)));
        }
        (bus.In(0x30E) & 0x01).Should().Be(0); // brak błędu
    }

    [Fact]
    public void WriteSector_ByLba_ReachesTheImageFile()
    {
        var (bus, xt) = BuildXt();
        var path = CreateImage();
        Mount(bus, xt, path, writable: true);

        bus.Out(0x302, 1);
        bus.Out(0x30A, 100); // LBA 100
        bus.Out(0x304, 0);
        bus.Out(0x30C, 0);
        bus.Out(0x306, 0xE0); // tryb LBA, napęd 0
        bus.Out(0x30E, 0x30); // WRITE SECTORS
        for (var i = 0; i < 256; i++) WriteWord(bus, (ushort)(0xA55A + i));
        (bus.In(0x30E) & 0x01).Should().Be(0);

        xt.Drive.Dispose(); // zwalnia plik
        var written = File.ReadAllBytes(path);
        written[100 * 512].Should().Be(0x5A);
        written[(100 * 512) + 1].Should().Be(0xA5);
        written[(100 * 512) + 2].Should().Be(0x5B);
    }

    [Fact]
    public void WriteToReadOnlyImage_SetsAbortedError()
    {
        var (bus, xt) = BuildXt();
        Mount(bus, xt, CreateImage(), writable: false);

        bus.Out(0x30E, 0x30);

        bus.In(0x308).Should().Be(0x04); // Aborted command
        (bus.In(0x30E) & 0x01).Should().Be(0x01);
    }

    [Fact]
    public void ReadBeyondImage_ReportsIdNotFound()
    {
        var (bus, xt) = BuildXt();
        Mount(bus, xt, CreateImage(), writable: false);

        bus.Out(0x302, 1);
        bus.Out(0x30A, 0xC0);                      // LBA 4032 = 0FC0h, pierwszy sektor poza obrazem (0-4031)
        bus.Out(0x304, 0x0F);
        bus.Out(0x30C, 0);
        bus.Out(0x306, 0xE0);
        bus.Out(0x30E, 0x20);

        bus.In(0x308).Should().Be(0x10); // ID not found
        (bus.In(0x30E) & 0x01).Should().Be(0x01);
    }

    [Fact]
    public void WithoutImage_CommandsFailWithAborted()
    {
        var (bus, _) = BuildXt();

        bus.Out(0x30E, 0xEC);

        bus.In(0x308).Should().Be(0x04);
    }

    [Fact]
    public void UnknownCommand_Aborts()
    {
        var (bus, _) = BuildXt();

        bus.Out(0x30E, 0x99);

        bus.In(0x308).Should().Be(0x04);
    }

    [Fact]
    public void OptionRom_MapsReadOnlyAtC8000()
    {
        var rom = new byte[0x2000];
        rom[0] = 0x55;
        rom[1] = 0xAA;
        rom[2] = 0x10; // 16 × 512 B = 8 KiB
        var (bus, _) = BuildXt(rom);

        bus.Read(0xC8000).Should().Be(0x55);
        bus.Read(0xC8001).Should().Be(0xAA);
        bus.Write(0xC8000, 0x00);
        bus.Read(0xC8000).Should().Be(0x55); // tylko do odczytu
        bus.Read(0xCA000).Should().Be(0xFF); // poza oknem 8 KiB
    }

    [Fact]
    public void OptionRom_OutsideWindowOrUnaligned_IsRejected()
    {
        var act = () => BuildXt(new byte[0x2000], romAddress: 0xC7800);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void OptionRom_WithoutCard_IsRejected()
    {
        var act = () => PcMachine.Create(XtProfile, new byte[0x10000], new PcHardware(DriveB: false), default, new byte[0x2000]);

        act.Should().Throw<ProfileException>().WithMessage("*XT-IDE*");
    }

    [LocalRomFact("XTIDE_UNIVERSAL_BIOS_r625_XT_300H.ROM")]
    public void RealXtIdeRom_IsMappedAtC8000WithOptionRomSignature()
    {
        var path = LocalRoms.Find("XTIDE_UNIVERSAL_BIOS_r625_XT_300H.ROM")!;
        var (bus, _) = BuildXt(File.ReadAllBytes(path));

        bus.Read(0xC8000).Should().Be(0x55);
        bus.Read(0xC8001).Should().Be(0xAA);
    }
}
