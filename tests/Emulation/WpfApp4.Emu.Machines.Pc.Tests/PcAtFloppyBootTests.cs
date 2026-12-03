using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>Start DOS z dyskietki w stacji A: na prawdziwym BIOS-ie AT (INT 19h, FDC, DMA).</summary>
public sealed class PcAtFloppyBootTests
{
    private const string BiosFile = "ibm-pc-at-5170-bios.rom";
    private const long MaxCycles = 900_000_000;
    private const long CheckEveryCycles = 20_000_000;

    /// <summary>
    /// Brak lokalnego obrazu 1,2 MB, więc test używa dyskietki FreeDOS 1,44 MB w stacji A: ustawionej w CMOS 10h na typ 4.
    /// Stacja 1,2 MB (domyślny profil) takiej dyskietki nie odczyta fizycznie.
    /// </summary>
    [LocalAtRomFact(BiosFile)]
    public void FreeDos144Floppy_BootsFromDriveA_ToThePrompt()
    {
        var image = PcTestSupport.FindFloppyImage144();
        if (image is null)
        {
            return; // brak lokalnego obrazu dyskietki 1,44 MB (WPFAPP4_PC_AT_FLOPPY144 lub znana lokalna kopia)
        }

        var bios = File.ReadAllBytes(LocalAtRoms.Find(BiosFile)!);
        var egaPath = PcTestSupport.FindRom("ibm-ega", "ibm-ega-option.rom");
        var ega = egaPath is null ? (ReadOnlyMemory<byte>?)null : File.ReadAllBytes(egaPath);
        var profile = new MachineProfile(PcAtMachine.ProfileName, "80286", PcAtMachine.ClockHz, [], [], []);
        var built = PcAtMachine.Create(profile, bios,
            hardware: new PcAtHardware(ExactTiming: false, DriveAType: 4, CmosDirectory: AtTestSupport.TempCmosDirectory()), egaBios: ega);
        var bus = (AtBus)built.Machine.Bus;
        var floppy = (FloppyDriveSet)built.Devices["floppy"];
        floppy.Drives[0].Insert(image, writable: false);
        built.Machine.Reset();

        var screen = string.Empty;
        for (long total = 0; total < MaxCycles; total += CheckEveryCycles)
        {
            for (long chunk = 0; chunk < CheckEveryCycles; chunk += 200_000) built.Machine.Run(200_000, CancellationToken.None);
            screen = ScreenText(bus);
            if (screen.Contains("A:\\>", StringComparison.Ordinal)) break;
        }

        Assert.Contains("A:\\>", screen, StringComparison.Ordinal);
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
