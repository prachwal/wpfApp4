using WpfApp4.Emu.Machines.Commodore;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Console;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Devices;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Tests.Machines;

/// <summary>
/// Skip gate for the real-file C64 cycle tests: the real kernal in roms/c64 and every listed file in the
/// Downloads folder must be present. The C64_REAL_FILES=1 opt-in stays in the test bodies, as before.
/// </summary>
internal static class C64CycleFiles
{
    private static readonly string Downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    public static string? SkipReason(string[] downloads)
    {
        if (RomDirectory() is null) return "Real C64 ROMs required: roms/c64/c64-kernal.bin.";
        string? missing = downloads.FirstOrDefault(name => !File.Exists(Path.Combine(Downloads, name)));
        return missing is null ? null : $"Local file required: {Path.Combine(Downloads, missing)}";
    }

    public static string? RomDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "roms", "c64", "c64-kernal.bin"))) return Path.Combine(dir.FullName, "roms", "c64");
        return null;
    }
}

/// <summary>Skips the fact unless the real-file gate of <see cref="C64CycleFiles"/> passes for the listed Downloads files.</summary>
public sealed class C64CycleFactAttribute : FactAttribute
{
    public C64CycleFactAttribute(params string[] downloads) => Skip = C64CycleFiles.SkipReason(downloads);
}

/// <summary>The theory version of <see cref="C64CycleFactAttribute"/>.</summary>
public sealed class C64CycleTheoryAttribute : TheoryAttribute
{
    public C64CycleTheoryAttribute(params string[] downloads) => Skip = C64CycleFiles.SkipReason(downloads);
}

/// <summary>C64 na ukladach cyklowych (VIC-II + CIA z Emulator.Chips.*) z prawdziwymi ROM-ami; pomijany, gdy ROM-ow brak.</summary>
public sealed class C64CycleMachineTests(ITestOutputHelper output)
{
    // Testy z prawdziwymi ROM-ami i plikami z Downloads trwaja minute+; wlaczane zmienna C64_REAL_FILES=1.
    private static bool RealFiles => Environment.GetEnvironmentVariable("C64_REAL_FILES") == "1";

    private static string? RomDirectory() => C64CycleFiles.RomDirectory();

    private static readonly string Downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    private static string Screen(IC64MachineDisplay display)
    {
        var codes = new byte[1000];
        display.CopyTextCellsTo(codes);
        var text = new StringBuilder();
        for (var row = 0; row < 25; row++)
        {
            for (var column = 0; column < 40; column++)
            {
                var code = codes[(row * 40) + column] & 0x7F;
                text.Append(code switch { 0 => '@', >= 1 and <= 26 => (char)('A' + code - 1), >= 32 and <= 63 => (char)code, _ => '.' });
            }
            text.AppendLine();
        }
        return text.ToString();
    }

    private static (Machine Machine, IConsoleEndpoint Keys, IC64MachineDisplay Display, C64DiskDrive Drive) Boot(string roms, TvStandard region = TvStandard.Pal)
    {
        var set = new C64RomSet(File.ReadAllBytes(Path.Combine(roms, "c64-basic.bin")), File.ReadAllBytes(Path.Combine(roms, "c64-kernal.bin")), File.ReadAllBytes(Path.Combine(roms, "chargen-901225-01.bin")));
        var built = C64CycleMachine.Create(set, region: region);
        built.Machine.Run(2_000_000, CancellationToken.None);
        return (built.Machine, (IConsoleEndpoint)built.Devices["keyboard"], (IC64MachineDisplay)built.Machine.Bus,
            (C64DiskDrive)built.Devices.Values.OfType<FloppyDriveSet>().Single().Drives[0]);
    }

    private static void Type(Machine machine, IConsoleEndpoint keys, string text)
    {
        foreach (var c in text)
        {
            while (!keys.TryEnqueueInput((byte)c)) machine.Run(20_000, CancellationToken.None);
            machine.Run(60_000, CancellationToken.None);
        }
    }

    // Zrzut klatki jako surowe indeksy kolorow (do podgladu), gdy ustawiono C64_DUMP_DIR.
    private void Dump(IC64MachineDisplay display, string name)
    {
        var size = display.RasterSize;
        var indices = new byte[size.Width * size.Height];
        display.CopyRasterTo(indices);
        output.WriteLine($"{name}: {size.Width}x{size.Height}, kolorow={indices.Distinct().Count()}");
        if (Environment.GetEnvironmentVariable("C64_DUMP_DIR") is { Length: > 0 } dir) File.WriteAllBytes(Path.Combine(dir, name + ".idx"), indices);
    }

    [C64CycleFact]
    public void Boots_ToReady_AndShowsRaster()
    {
        if (!RealFiles) return; // opt-in: C64_REAL_FILES=1
        var roms = RomDirectory()!;
        var (machine, _, display, _) = Boot(roms);
        machine.Run(1_000_000, CancellationToken.None);
        var screen = Screen(display);
        output.WriteLine(screen);
        Dump(display, "boot");
        Assert.Contains("READY.", screen);
        Assert.Contains("COMMODORE 64 BASIC V2", screen);
        Assert.True(display.FrameVersion > 0, "VIC powinien opublikowac klatki");
    }

    [C64CycleFact]
    public void Boots_ToReadyOnNtsc_AndShowsNtscRaster()
    {
        if (!RealFiles) return; // opt-in: C64_REAL_FILES=1
        var roms = RomDirectory()!;
        var (machine, _, display, _) = Boot(roms, TvStandard.Ntsc);
        machine.Run(1_000_000, CancellationToken.None);
        var screen = Screen(display);
        output.WriteLine(screen);
        Dump(display, "boot-ntsc");
        Assert.Contains("READY.", screen);
        Assert.Contains("COMMODORE 64 BASIC V2", screen);
        Assert.Equal((384, 235), display.RasterSize);
        Assert.True(display.FrameVersion > 0, "VIC powinien opublikowac klatki NTSC");
    }

    [C64CycleFact("c64-demodiskette.d64")]
    public void Types_And_ListsDiskDirectory()
    {
        var disk = Path.Combine(Downloads, "c64-demodiskette.d64");
        if (!RealFiles) return; // opt-in: C64_REAL_FILES=1
        var roms = RomDirectory()!;
        var (machine, keys, display, drive) = Boot(roms);
        drive.Insert(disk, false);
        Type(machine, keys, "LOAD\"$\",8\r");
        machine.Run(1_000_000, CancellationToken.None);
        Type(machine, keys, "LIST\r");
        machine.Run(10_000_000, CancellationToken.None);
        var screen = Screen(display);
        output.WriteLine(screen);
        Assert.Contains("BLOCKS FREE", screen);
    }

    [C64CycleTheory("123Active.prg", "Game Over.prg")]
    [InlineData("123Active.prg")]
    [InlineData("Game Over.prg")]
    public void Prg_LoadsAndRunsWithGraphics(string file)
    {
        var prg = Path.Combine(Downloads, file);
        if (!RealFiles) return; // opt-in: C64_REAL_FILES=1
        var roms = RomDirectory()!;
        var (machine, keys, display, drive) = Boot(roms);
        drive.Insert(prg, false);
        Type(machine, keys, "LOAD\"*\",8,1\r");
        machine.Run(1_000_000, CancellationToken.None);
        Type(machine, keys, "RUN\r");
        var indices = new byte[display.RasterSize.Width * display.RasterSize.Height];
        for (var step = 0; step < 12 && indices.Distinct().Count() <= 2; step++)
        {
            machine.Run(5_000_000, CancellationToken.None);
            display.CopyRasterTo(indices);
        }
        Dump(display, Path.GetFileNameWithoutExtension(file).Replace(' ', '_'));
        output.WriteLine($"PC={machine.Cpu.ProgramCounter:X4}");
        Assert.True(indices.Distinct().Count() > 2, "obraz powinien miec wiecej niz tlo i ramke");
    }

    [C64CycleFact("Game Over.prg")]
    public void Prg_RasterDemoRunsOnNtsc()
    {
        var prg = Path.Combine(Downloads, "Game Over.prg");
        if (!RealFiles) return; // opt-in: C64_REAL_FILES=1
        var roms = RomDirectory()!;
        var (machine, keys, display, drive) = Boot(roms, TvStandard.Ntsc);
        drive.Insert(prg, false);
        Type(machine, keys, "LOAD\"*\",8,1\r");
        machine.Run(1_000_000, CancellationToken.None);
        Type(machine, keys, "RUN\r");
        var indices = new byte[display.RasterSize.Width * display.RasterSize.Height];
        for (var step = 0; step < 12 && indices.Distinct().Count() <= 2; step++)
        {
            machine.Run(5_000_000, CancellationToken.None);
            display.CopyRasterTo(indices);
        }
        Dump(display, "game-over-ntsc");
        output.WriteLine($"PC={machine.Cpu.ProgramCounter:X4}");
        Assert.True(indices.Distinct().Count() > 2, "demo powinno rysować więcej niż tło i ramkę w NTSC");
    }
}
