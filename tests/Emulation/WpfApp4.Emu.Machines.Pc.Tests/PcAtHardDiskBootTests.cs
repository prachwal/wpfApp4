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
