using System.Text;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Snapshots;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Machines.Pet.Ieee.CbmDos;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pet.Tests;

/// <summary>Pliki Waterloo (tylko lokalne, bez prawa do redystrybucji): ROM-y w roms/superpet, dyskietki w kolekcji właściciela.</summary>
internal static class SuperPetFiles
{
    private const string Disks = @"E:\emulators\personal-004\roms\pet\test-disks\superpet";

    public static string LanguageDisk => Path.Combine(Disks, "SuperPET_WCS-97009.d80");

    private static string? RomFolder() => PetMachineTests.RomDirectory() is { } pet
        && Path.Combine(Directory.GetParent(pet)!.FullName, "superpet") is var folder
        && File.Exists(Path.Combine(folder, "superpet-waterloo-6809.rom")) ? folder : null;

    public static string? SkipReason => RomFolder() is null || !File.Exists(LanguageDisk)
        ? "Brak ROM-ów Waterloo w roms/superpet albo dyskietki językowej SuperPET." : null;

    public static SuperPetRomSet Roms() => new(PetMachineTests.Load("pet-8032")!,
        File.ReadAllBytes(Path.Combine(RomFolder()!, "superpet-waterloo-6809.rom")),
        File.ReadAllBytes(Path.Combine(RomFolder()!, "characters.901640-01.bin")));
}

public sealed class SuperPetRomFactAttribute : FactAttribute
{
    public SuperPetRomFactAttribute() => Skip = SuperPetFiles.SkipReason;
}

public sealed class SuperPetRomTheoryAttribute : TheoryAttribute
{
    public SuperPetRomTheoryAttribute() => Skip = SuperPetFiles.SkipReason;
}

public sealed class SuperPetRealRomTests
{
    private sealed class Rig
    {
        public Rig(bool start6809 = true, string? disk = null)
        {
            Built = SuperPetMachine.Create(SuperPetFiles.Roms(), start6809);
            Drive.Insert(disk ?? SuperPetFiles.LanguageDisk, writable: false);
        }

        public BuiltMachine Built { get; }

        public SuperPetBus Bus => (SuperPetBus)Built.Machine.Bus;

        private PetIeeeDiskDrive Drive => (PetIeeeDiskDrive)((FloppyDriveSet)Built.Devices["floppy"]).Drives[0];

        /// <summary>W trybie 6809 komórki ekranu to kody ASCII; bit 7 to inwersja.</summary>
        public string Screen => new(Bus.TextCells.ToArray().Select(c => (c & 0x7F) is >= 32 and < 127 ? (char)(c & 0x7F) : ' ').ToArray());

        public void Until(string text, long limit = 150_000_000)
        {
            for (long run = 0; run < limit && !Screen.Contains(text, StringComparison.Ordinal); run += 100_000)
                Built.Machine.Run(100_000, CancellationToken.None);
            Assert.True(Screen.Contains(text, StringComparison.Ordinal), $"Brak \"{text}\" na ekranie: {Screen}");
        }

        public void Type(string text)
        {
            foreach (var character in text) Assert.True(((PetKeyboard)Built.Devices["keyboard"]).TryEnqueueInput((byte)character));
            Built.Machine.Run(text.Length * 140_000L + 1_000_000, CancellationToken.None);
        }
    }

    [SuperPetRomFact]
    public void MenuLoadsMicroBasicFromDisk_AndItRunsACommand()
    {
        var rig = new Rig();
        rig.Until("Select :");
        rig.Type("basic\r");
        rig.Until("Ready");

        rig.Type("print 6*7\r");

        rig.Until(" 42");
    }

    [SuperPetRomTheory]
    [InlineData("monitor", "microMonitor")]
    [InlineData("edit", "microEditor")]
    [InlineData("fortran", "microFORTRAN")]
    [InlineData("pascal", "microPascal")]
    [InlineData("apl", "waterloo micro apl")]
    public void EveryMenuLanguageStarts(string command, string banner)
    {
        var rig = new Rig();
        rig.Until("Select :");

        rig.Type(command + "\r");

        rig.Until(banner);
    }

    [SuperPetRomFact]
    public void MicroPascal_RunsASequentialSourceFileFromDisk()
    {
        var path = Path.Combine(Path.GetTempPath(), $"superpet-pascal-{Guid.NewGuid():N}.d64");
        try
        {
            // Kompilator z dyskietki językowej, źródło na osobnym obrazie po jego wczytaniu.
            var source = D64Image.CreateBlank(35, "SOURCE");
            source.WriteFile("TEST.PAS", Encoding.ASCII.GetBytes("program ptest(output); begin writeln(6*7) end.\r"), D64Image.FileType.Seq);
            source.Save(path);
            var rig = new Rig();
            rig.Until("Select :");
            rig.Type("pascal\r");
            rig.Until("Press <RETURN>");
            rig.Type("\r");
            rig.Until("<end of file>"); // edytor Waterloo: polecenia wpisuje się w nim
            ((FloppyDriveSet)rig.Built.Devices["floppy"]).Drives[0].Insert(path, false);

            rig.Type("g test.pas\r");
            rig.Until("writeln(6*7)");
            rig.Type("run\r");

            rig.Until("42");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [SuperPetRomFact]
    public void SwitchIn6502Position_BootsCommodoreBasic()
    {
        var rig = new Rig(start6809: false);

        rig.Built.Machine.Run(5_000_000, CancellationToken.None);

        Assert.Contains("6502", ((IDebuggableCpu)rig.Built.Machine.Cpu).Name);
        Assert.False(rig.Bus.Is6809Active);
        var cells = rig.Bus.TextCells.ToArray();
        Assert.True(cells.AsSpan().IndexOf(new byte[] { 18, 5, 1, 4, 25, 46 }) >= 0); // READY. w kodach ekranowych PET
    }

    [SuperPetRomFact]
    public void Snapshot_RestoresARunningMicroBasicSession()
    {
        var rig = new Rig();
        rig.Until("Select :");
        rig.Type("basic\r");
        rig.Until("Ready");
        rig.Type("a=41\r");
        var sections = ((IMachineSnapshot)rig.Built.Machine.Cpu).CaptureSections();
        var screen = rig.Screen;

        var other = new Rig(start6809: false);
        ((IMachineSnapshot)other.Built.Machine.Cpu).RestoreSections(sections);

        Assert.True(other.Bus.Is6809Active);
        Assert.Equal(screen, other.Screen);
        other.Type("print a+1\r");
        other.Until("42");
    }

    [SuperPetRomFact]
    public void MicroBasic_SavesAProgram_AndANewMachineLoadsItBack()
    {
        var path = Path.Combine(Path.GetTempPath(), $"superpet-save-{Guid.NewGuid():N}.d64");
        try
        {
            D64Image.CreateBlank(35, "SAVE").Save(path);
            var rig = MicroBasic();
            ((FloppyDriveSet)rig.Built.Devices["floppy"]).Drives[0].Insert(path, writable: true);

            rig.Type("10 print 6*7\r");
            rig.Type("save \"t\"\r");
            rig.Built.Machine.Run(20_000_000, CancellationToken.None);
            Assert.DoesNotContain("Unable", rig.Screen);
            Assert.Single(D64Image.Open(path).DirectoryEntries());

            var second = MicroBasic();
            ((FloppyDriveSet)second.Built.Devices["floppy"]).Drives[0].Insert(path, writable: false);
            // W microBASIC źródło zapisane przez save wczytuje old; load oczekuje pliku PRG.
            second.Type("old \"t\"\r");
            second.Built.Machine.Run(20_000_000, CancellationToken.None);
            second.Type("run\r");

            second.Until(" 42");
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static Rig MicroBasic()
    {
        var rig = new Rig();
        rig.Until("Select :");
        rig.Type("basic\r");
        rig.Until("Ready");
        return rig;
    }
}
