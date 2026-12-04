using WpfApp4.Emu.Cpu.I80386;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Media.Pc;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>Real Bochs legacy BIOS (64 KiB, local roms/ibm-pc-386/BIOS-bochs-legacy.bin) on the Generic PC 386; skipped without the file.</summary>
public sealed class Pc386RealBiosTests(ITestOutputHelper output)
{
    private static (BuiltMachine Built, AtBus Bus, Cpu80386 Cpu) Build(Pc386Hardware hardware)
    {
        var vgaRom = PcTestSupport.FindRom("ibm-vga", "vgabios-lgpl-8086.bin"); // the Bochs VGABIOS the Bochs BIOS expects
        var profile = new MachineProfile(Pc386Machine.ProfileName, "80386", Pc386Machine.ClockHz, [], [], []);
        var built = Pc386Machine.Create(profile, File.ReadAllBytes(LocalBochs386RomFactAttribute.Path!),
            hardware with { VgaAdapter = vgaRom is not null, CmosDirectory = AtTestSupport.TempCmosDirectory() },
            vgaRom is null ? null : File.ReadAllBytes(vgaRom));
        return (built, Assert.IsType<AtBus>(built.Machine.Bus), Assert.IsType<Cpu80386>(built.Machine.Cpu));
    }

    [LocalBochs386RomFact]
    public void BochsBios_ShouldRunPostOn80386AndReachTheBootMessage()
    {
        var (built, bus, cpu) = Build(Pc386Hardware.Default);
        built.Machine.Reset();
        for (long done = 0; done < 100_000_000; done += 200_000) built.Machine.Run(200_000, CancellationToken.None);

        var screen = ScreenText(bus);
        output.WriteLine($"POST last={bus.Post.LastCode:X2} writes={bus.Post.WriteCount} CS:EIP={cpu.GetRegister("CS"):X4}:{cpu.GetRegister("EIP"):X8}{Environment.NewLine}{screen}");
        Assert.Contains("BIOS", screen, StringComparison.Ordinal);
        Assert.Contains("No bootable device", screen, StringComparison.Ordinal); // no disk: the BIOS stops here, as a PC does
        Assert.True(cpu.Halted);
    }

    /// <summary>FreeDOS 1.44 MB floppy (local image, see PcTestSupport) boots from drive A: through INT 19h to the prompt; skipped without the image.</summary>
    [LocalBochs386RomFact]
    public void FreeDos144Floppy_ShouldBootOn80386ToThePrompt()
    {
        var image = PcTestSupport.FindFloppyImage144();
        if (image is null) return;

        var (built, bus, _) = Build(new Pc386Hardware(DriveAType: 4));
        ((FloppyDriveSet)built.Devices["floppy"]).Drives[0].Insert(image, writable: false);
        built.Machine.Reset();
        var screen = string.Empty;
        for (long total = 0; total < 900_000_000 && !screen.Contains(@"A:\>",StringComparison.Ordinal); total += 20_000_000)
        {
            for (long chunk = 0; chunk < 20_000_000; chunk += 200_000) built.Machine.Run(200_000, CancellationToken.None);
            screen = ScreenText(bus);
        }

        output.WriteLine(screen);
        Assert.Contains(@"A:\>",screen, StringComparison.Ordinal);
    }

    /// <summary>
    /// A bootable El Torito CD (local image, see <see cref="LocalCdIsoFactAttribute"/>) on the ATAPI drive: the Bochs BIOS finds it with IDENTIFY PACKET DEVICE and
    /// reads the boot catalog with READ(10), starts the floppy image it holds and the guest reaches its start-up menu (msdos622.iso).
    /// </summary>
    [LocalCdIsoFact]
    public void BochsBios_ShouldBootAnElToritoCdThroughTheAtapiDrive()
    {
        var (built, bus, _) = Build(new Pc386Hardware(CdRom: true));
        bus.CdController!.SetMedia(IsoImage.Open(LocalCdIsoFactAttribute.Path!));
        bus.Cmos.SetBootOrder(3, 1); // CD-ROM first, then the floppy (CMOS 3Dh, 3 = CD-ROM)
        built.Machine.Reset();
        var screen = string.Empty;
        for (long total = 0; total < 1_200_000_000 && !screen.Contains("Press any key", StringComparison.Ordinal); total += 20_000_000)
        {
            for (long chunk = 0; chunk < 20_000_000; chunk += 200_000) built.Machine.Run(200_000, CancellationToken.None);
            screen = ScreenText(bus);
        }

        output.WriteLine(screen);
        Assert.DoesNotContain("No bootable device", screen, StringComparison.Ordinal);
        Assert.Contains("MS-DOS 6.22 StartUp", screen, StringComparison.Ordinal); // the menu of msdos622.iso, read from the disc through ATAPI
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
