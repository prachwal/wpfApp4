using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>Typy dysku stałego AT w CMOS 12h i start DOS z dysku C: (WD1003) na prawdziwym BIOS-ie AT.</summary>
public sealed class PcAtHardDiskBootTests
{
    private const string BiosFile = "ibm-pc-at-5170-bios.rom";
    private const long MaxCycles = 900_000_000; // FreeDOS w C:\> po ok. 660 M taktów przy 6 MHz
    private const long CheckEveryCycles = 20_000_000;

    [Theory]
    [InlineData(306, 4, 17, 1)]  // obraz 10 MB z FreeDOS
    [InlineData(615, 4, 17, 2)]  // typ 2 z BIOS-u
    [InlineData(733, 7, 17, 14)] // ostatni wpis tabeli
    [InlineData(1024, 4, 17, 0)] // brak w tabeli BIOS-u AT (obraz 32 MB)
    [InlineData(306, 4, 16, 0)]  // inna liczba sektorów na ścieżkę
    public void TypeFor_ReturnsTheRomTypeWithTheSameGeometry(int cylinders, int heads, int sectors, int expected)
    {
        Assert.Equal((byte)expected, AtFixedDiskTypes.TypeFor(cylinders, heads, sectors));
    }

    /// <summary>Obraz 10 MB (306/4/17) z CMOS 12h typu 1 dochodzi w prawdziwym BIOS-ie AT do C:\> bez błędu dysku 1790.</summary>
    [LocalAtRomFact(BiosFile)]
    public void FreeDos10MbImage_BootsFromDriveC_ToThePrompt()
    {
        var image = PcTestSupport.FindAtHardDiskImage();
        if (image is null)
        {
            return; // brak lokalnego obrazu dysku (WPFAPP4_PC_AT_HDD lub znana lokalna kopia)
        }

        var copy = Path.Combine(Path.GetTempPath(), $"wpfapp4-at-hdd-{Guid.NewGuid():N}.img");
        File.Copy(image, copy);
        try
        {
            var built = Build();
            var bus = (AtBus)built.Machine.Bus;
            // Jak sesja: typ CMOS 12h wynika z geometrii obrazu (BIOS sprawdza ostatni cylinder zadeklarowanego typu).
            var (cylinders, heads, sectors) = RawHardDiskImage.DetectGeometry(new FileInfo(copy).Length);
            bus.Cmos.SetFixedDiskType((byte)(AtFixedDiskTypes.TypeFor(cylinders, heads, sectors) << 4));
            bus.HardDriveC.Insert(copy, writable: true);
            built.Machine.Reset();

            var screen = Run(built, bus, MaxCycles, text => text.Contains("C:\\>", StringComparison.Ordinal));
            bus.HardDriveC.Dispose();

            Assert.Contains("C:\\>", screen, StringComparison.Ordinal);
            Assert.DoesNotContain("1790", screen, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(copy);
        }
    }

    /// <summary>
    /// Obrazy spoza tabeli BIOS-u (1024/4/17, 612/4/17) z typem 47 w CMOS. Pominięte: ROM <c>ibm-pc-at-5170-bios.rom</c> (01/10/84)
    /// nie czyta CMOS 19h ani 1Bh–23h; typ 15 (CMOS 12h = Fh) wskazuje wpis E4E1h, który jest zerowy, więc BIOS zgłasza 1780 "Disk 0 Failure".
    /// Zdjąć Skip, gdy będzie BIOS AT z obsługą typu 47 (układ CMOS już jest zgodny z opisem w <c>Cmos146818.SetFixedDiskUserType</c>).
    /// Obrazy: <c>WPFAPP4_IMAGES_DIR</c> (domyślnie <c>images</c> obok repozytorium wpf-app).
    /// </summary>
    [Theory(Skip = "ROM AT 01/10/84 nie obsluguje typu 47 w CMOS (wpis E4E1h zerowy -> 1780); patrz komentarz.")]
    [InlineData("generic-pc-286/generic-pc-286-hdd-32mb.img", 1024, 4, 17)] // 32 MB, spoza tabeli
    [InlineData("ibm-pc-5170/freedos-games-hdd-20mb.img", 612, 4, 17)]     // 20 MB, spoza tabeli
    public void ImageOutsideTheBiosTable_BootsFromDriveC_WithTheUserTable(string relativePath, int cylinders, int heads, int sectors)
    {
        var image = FindImage(relativePath);
        if (image is null || LocalAtRoms.Find(BiosFile) is null)
        {
            return; // brak lokalnego obrazu lub ROM-u AT (testy pomijane, jak LocalAtRomFact)
        }

        var copy = Path.Combine(Path.GetTempPath(), $"wpfapp4-at-hdd-{Guid.NewGuid():N}.img");
        File.Copy(image, copy);
        try
        {
            var built = Build();
            var bus = (AtBus)built.Machine.Bus;
            var (c, h, s) = RawHardDiskImage.DetectGeometry(new FileInfo(copy).Length);
            Assert.Equal((cylinders, heads, sectors), (c, h, s));
            Assert.Equal(0, AtFixedDiskTypes.TypeFor(c, h, s));
            AtFixedDiskTypes.WriteCmos(bus.Cmos, c, h, s);
            bus.HardDriveC.Insert(copy, writable: true);
            built.Machine.Reset();

            var screen = Run(built, bus, MaxCycles, text => text.Contains("C:\\>", StringComparison.Ordinal));
            bus.HardDriveC.Dispose();

            Assert.DoesNotContain("1790", screen, StringComparison.Ordinal);
            Assert.Contains("C:\\>", screen, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(copy);
        }
    }

    private static string? FindImage(string relativePath)
    {
        var root = Environment.GetEnvironmentVariable("WPFAPP4_IMAGES_DIR");
        if (string.IsNullOrWhiteSpace(root)) root = @"C:\Users\przem\source\wpf-app\images";
        var candidate = Path.Combine(root, relativePath);
        return File.Exists(candidate) ? candidate : null;
    }

    private static BuiltMachine Build()
    {
        var bios = File.ReadAllBytes(LocalAtRoms.Find(BiosFile)!);
        var egaPath = PcTestSupport.FindRom("ibm-ega", "ibm-ega-option.rom");
        var ega = egaPath is null ? (ReadOnlyMemory<byte>?)null : File.ReadAllBytes(egaPath);
        var profile = new MachineProfile(PcAtMachine.ProfileName, "80286", PcAtMachine.ClockHz, [], [], []);
        var built = PcAtMachine.Create(profile, bios,
            hardware: new PcAtHardware(ExactTiming: false, CmosDirectory: AtTestSupport.TempCmosDirectory()), egaBios: ega);
        return built;
    }

    private static string Run(BuiltMachine built, AtBus bus, long maxCycles, Func<string, bool> done)
    {
        var screen = string.Empty;
        for (long total = 0; total < maxCycles; total += CheckEveryCycles)
        {
            for (long chunk = 0; chunk < CheckEveryCycles; chunk += 200_000) built.Machine.Run(200_000, CancellationToken.None);
            screen = ScreenText(bus);
            if (done(screen)) break;
        }
        return screen;
    }

    private static string ScreenText(AtBus bus)
    {
        var cells = new byte[EgaAdapter.Columns * EgaAdapter.Rows];
        var attributes = new ushort[cells.Length];
        bus.Ega!.CopyFrameTo(cells, attributes);
        var text = new char[cells.Length + EgaAdapter.Rows];
        var index = 0;
        for (var row = 0; row < EgaAdapter.Rows; row++)
        {
            for (var column = 0; column < EgaAdapter.Columns; column++)
            {
                var value = cells[row * EgaAdapter.Columns + column];
                text[index++] = value is >= 0x20 and < 0x7F ? (char)value : ' ';
            }
            text[index++] = '\n';
        }
        return new string(text);
    }
}
