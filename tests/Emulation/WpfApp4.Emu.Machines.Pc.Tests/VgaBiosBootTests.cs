using System.Text;
using WpfApp4.Emu.Cpu.I80286;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>
/// Start z VGABIOS 0.8a (Bochs LGPL-2.1, wariant 8086) i prawdziwym BIOS-em płyty. Pliki są lokalne (roms/ibm-vga, roms/ibm-pc-at-5170,
/// roms/ibm-pc-5150); w repozytorium ich nie ma, więc bez nich testy się pomijają.
/// </summary>
public sealed class VgaBiosBootTests
{
    private const string VgaRom = "vgabios-lgpl-8086.bin";
    private const string AtRom = "ibm-pc-at-5170-bios.rom";
    private const string XtRom = "ibm-pc-5150-glabios.rom";
    private const string Banner = "VGA/VBE Bios";
    private const long AtBootCycles = 40_000_000; // ok. 7 s czasu 6 MHz: banner VGABIOS pojawia się w POST, przed testem pamięci
    private const long XtBootCycles = 20_000_000;

    [RequiresRomsFact(AtRom, VgaRom)]
    public void AtVga_VgaBiosInstallsInt10AndPrintsItsBannerDuringPost()
    {
        var (bus, cpu) = BootAt();
        var screen = ScreenText(bus);

        Assert.True(screen.Contains(Banner, StringComparison.Ordinal),
            $"Brak banneru VGABIOS. POST={bus.Post.LastCode:X2}, CS:IP={cpu.CodeSegment:X4}:{cpu.InstructionPointer:X4}. Ekran:\n{screen}");
        Assert.Equal(0xC000, Word(bus, 0x42)); // wektor INT 10h (0040:0042) wskazuje na VGABIOS
        Assert.Equal(0x03, bus.Read(0x449)); // tryb tekstowy 03h w obszarze BIOS
    }

    [RequiresRomsFact(XtRom, VgaRom)]
    public void XtVga_VgaBiosInstallsInt10AndPrintsItsBanner()
    {
        var built = BootXt();
        var bus = (PcBus)built.Machine.Bus;
        var screen = ScreenText(bus);

        Assert.True(screen.Contains(Banner, StringComparison.Ordinal), $"Brak banneru VGABIOS. Ekran:\n{screen}");
        Assert.Equal(0xC000, Word(bus, 0x42));
        Assert.Equal(0x03, bus.Read(0x449));
    }

    private static (AtBus Bus, Cpu80286 Cpu) BootAt()
    {
        var profile = new MachineProfile(PcAtMachine.ProfileName, "80286", PcAtMachine.ClockHz, [], [], []);
        var built = PcAtMachine.Create(profile, File.ReadAllBytes(RomFiles.Find(AtRom)!),
            new PcAtHardware(VgaAdapter: true, CmosDirectory: AtTestSupport.TempCmosDirectory()), File.ReadAllBytes(RomFiles.Find(VgaRom)!));
        var bus = Assert.IsType<AtBus>(built.Machine.Bus);
        var cpu = Assert.IsType<Cpu80286>(built.Machine.Cpu);
        built.Machine.Reset();
        Run(built, AtBootCycles);
        return (bus, cpu);
    }

    private static BuiltMachine BootXt()
    {
        var profile = new MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);
        var built = PcMachine.Create(profile, File.ReadAllBytes(RomFiles.Find(XtRom)!),
            new PcHardware(DriveB: false, EgaAdapter: true, VgaAdapter: true), File.ReadAllBytes(RomFiles.Find(VgaRom)!));
        built.Machine.Reset();
        Run(built, XtBootCycles);
        return built;
    }

    private static void Run(BuiltMachine built, long cycles)
    {
        for (long done = 0; done < cycles; done += 200_000) built.Machine.Run(200_000, CancellationToken.None);
    }

    private static ushort Word(PcBus bus, uint address) => (ushort)(bus.Read(address) | (bus.Read(address + 1) << 8));

    private static ushort Word(AtBus bus, uint address) => (ushort)(bus.Read(address) | (bus.Read(address + 1) << 8));

    private static string ScreenText(AtBus bus) => Screen(bus.Ega);

    private static string ScreenText(PcBus bus) => Screen(bus.Ega);

    private static string Screen(EgaAdapter? ega)
    {
        if (ega is null) return string.Empty;
        var cells = new byte[EgaAdapter.Columns * EgaAdapter.Rows];
        var attributes = new ushort[cells.Length];
        ega.CopyFrameTo(cells, attributes);
        var text = new StringBuilder(cells.Length + EgaAdapter.Rows);
        for (var row = 0; row < EgaAdapter.Rows; row++)
        {
            for (var column = 0; column < EgaAdapter.Columns; column++) text.Append((char)cells[row * EgaAdapter.Columns + column]);
            text.Append('\n');
        }

        return text.ToString();
    }
}

/// <summary>Pomija test, dopóki wymienione pliki nie leżą lokalnie w <c>roms/&lt;katalog&gt;/</c> (ignorowane przez git).</summary>
public sealed class RequiresRomsFactAttribute : FactAttribute
{
    public RequiresRomsFactAttribute(params string[] files)
    {
        string[] missing = [.. files.Where(file => RomFiles.Find(file) is null)];
        if (missing.Length > 0)
        {
            Skip = "Brak lokalnych ROM-ów: roms/<katalog>/" + string.Join(", ", missing);
        }
    }
}

internal static class RomFiles
{
    private static readonly string[] Folders = ["ibm-vga", "ibm-pc-at-5170", "ibm-pc-5150"];

    public static string? Find(string fileName)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            foreach (string folder in Folders)
            {
                string candidate = Path.Combine(directory.FullName, "roms", folder, fileName);
                if (File.Exists(candidate)) return candidate;
            }
        }

        return null;
    }
}
