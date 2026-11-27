using WpfApp4.Emu.Machines.Commodore;
using System.Globalization;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Devices.Console;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cycle;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Tests.Machines;

/// <summary>Diagnostyka gier z Downloads (C64_DIAG=1): sledzi wywolania tablicy skokow KERNAL-a i stan po uruchomieniu.</summary>
public sealed class C64DiagTests(ITestOutputHelper output)
{
    private static readonly string[] Names =
    {
        "FF81 CINT","FF84 IOINIT","FF87 RAMTAS","FF8A RESTOR","FF8D VECTOR","FF90 SETMSG","FF93 SECOND","FF96 TKSA","FF99 MEMTOP","FF9C MEMBOT","FF9F SCNKEY","FFA2 SETTMO",
        "FFA5 ACPTR","FFA8 CIOUT","FFAB UNTALK","FFAE UNLSN","FFB1 LISTEN","FFB4 TALK","FFB7 READST","FFBA SETLFS","FFBD SETNAM","FFC0 OPEN","FFC3 CLOSE","FFC6 CHKIN",
        "FFC9 CHKOUT","FFCC CLRCHN","FFCF CHRIN","FFD2 CHROUT","FFD5 LOAD","FFD8 SAVE","FFDB SETTIM","FFDE RDTIM","FFE1 STOP","FFE4 GETIN","FFE7 CLALL","FFEA UDTIM",
        "FFED SCREEN","FFF0 PLOT","FFF3 IOBASE"
    };

    private static string? RomDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "roms", "c64", "c64-kernal.bin"))) return Path.Combine(dir.FullName, "roms", "c64");
        return null;
    }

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

    [Fact]
    public void Diagnose_RiverRaid()
    {
        var path = Environment.GetEnvironmentVariable("C64_DIAG_FILE");
        if (Environment.GetEnvironmentVariable("C64_DIAG") != "1" || path is null || RomDirectory() is not { } roms) return;
        var set = new C64RomSet(File.ReadAllBytes(Path.Combine(roms, "c64-basic.bin")), File.ReadAllBytes(Path.Combine(roms, "c64-kernal.bin")), File.ReadAllBytes(Path.Combine(roms, "chargen-901225-01.bin")));
        var legacy = Environment.GetEnvironmentVariable("C64_DIAG_LEGACY") == "1";
        var built = legacy ? C64Machine.Create(set) : C64CycleMachine.Create(set);
        var machine = built.Machine;
        var keys = (IConsoleEndpoint)built.Devices["keyboard"];
        var display = (IC64MachineDisplay)machine.Bus;
        var drive = (C64DiskDrive)built.Devices.Values.OfType<FloppyDriveSet>().Single().Drives[0];
        machine.Run(2_000_000, CancellationToken.None);
        drive.Insert(path, false);
        foreach (var c in Environment.GetEnvironmentVariable("C64_DIAG_KEYS")!.Replace("\\n", "\r"))
        {
            while (!keys.TryEnqueueInput((byte)c)) machine.Run(20_000, CancellationToken.None);
            machine.Run(60_000, CancellationToken.None);
        }
        var calls = new List<string>();
        var counts = new Dictionary<string, int>();
        var cpu = machine.Cpu;
        long cycles = 0;
        var limit = long.Parse(Environment.GetEnvironmentVariable("C64_DIAG_CYCLES") ?? "20000000", CultureInfo.InvariantCulture);
        ushort lastPc = 0;
        while (cycles < limit)
        {
            var pc = (ushort)cpu.ProgramCounter;
            if (pc is >= 0xFF81 and <= 0xFFF3 && (pc - 0xFF81) % 3 == 0 && pc != lastPc)
            {
                var name = Names[(pc - 0xFF81) / 3];
                if (!counts.TryGetValue(name, out var n)) calls.Add($"{cycles / 1000}k {name} (A={((IDebuggableCpu)cpu).GetRegister("A"):X2})");
                counts[name] = n + 1;
            }
            lastPc = pc;
            var step = cpu.Step();
            cycles += step.Cycles;
            if (step.Halted) { output.WriteLine($"CPU HALTED (JAM) at PC={cpu.ProgramCounter:X4}"); break; }
        }
        if (Environment.GetEnvironmentVariable("C64_DIAG_FKEYS") == "1")
        {
            // F1 potem F3 przez sciezke terminala: PETSCII -> ASCII/ESC -> klawiatura C64 -> macierz
            foreach (var petscii in (Environment.GetEnvironmentVariable("C64_DIAG_SEQ") ?? "85,86").Split(',').Select(h => Convert.ToByte(h, 16)))
            {
                foreach (var b in WpfApp4.Emu.Machines.C64.PetsciiAsciiAdapter.Encode([petscii])) while (!keys.TryEnqueueInput(b)) machine.Run(20_000, CancellationToken.None);
                machine.Run(3_000_000, CancellationToken.None);
                if (Environment.GetEnvironmentVariable("C64_DUMP_DIR") is { Length: > 0 } dumpDir)
                {
                    var sz = display.RasterSize;
                    var px = new byte[sz.Width * sz.Height];
                    display.CopyRasterTo(px);
                    File.WriteAllBytes(Path.Combine(dumpDir, $"diag_{petscii:X2}.idx"), px);
                }
                output.WriteLine($"po 0x{petscii:X2}: {Screen(display).Replace("\r\n", "|")}");
            }
            var matrix = (IC64KeyMatrix)keys;
            matrix.SetKey(7, 4, true); // SPACE trzymany jak fizyczny klawisz
            machine.Run(500_000, CancellationToken.None);
            matrix.SetKey(7, 4, false);
        }
        if (Environment.GetEnvironmentVariable("C64_DIAG_FIRE") is { Length: > 0 } firePort && machine.Bus is IJoystickInput joystick)
        {
            // po F1: ogien na wskazanym porcie jak z pada (trzymany), potem zrzut klatek co 2M cykli
            var port = int.Parse(firePort, CultureInfo.InvariantCulture);
            joystick.SetJoystick(port, Enum.Parse<JoystickButtons>(Environment.GetEnvironmentVariable("C64_DIAG_JOYBTN") ?? "Fire"));
            for (var i = 0; i < 3; i++)
            {
                machine.Run(2_000_000, CancellationToken.None);
                if (Environment.GetEnvironmentVariable("C64_DUMP_DIR") is { Length: > 0 } fireDir)
                {
                    var sz = display.RasterSize;
                    var px = new byte[sz.Width * sz.Height];
                    display.CopyRasterTo(px);
                    File.WriteAllBytes(Path.Combine(fireDir, $"fire_{(legacy ? "legacy" : "cycle")}_p{port}_{i}.idx"), px);
                }
            }
            joystick.SetJoystick(port, JoystickButtons.None);
        }
        output.WriteLine("first calls: " + string.Join(" | ", calls.Take(60)));
        output.WriteLine("counts: " + string.Join(", ", counts.OrderByDescending(p => p.Value).Select(p => p.Key + "=" + p.Value)));
        output.WriteLine($"PC={cpu.ProgramCounter:X4} cycles={cycles}");
        output.WriteLine(Screen(display));
        if (Environment.GetEnvironmentVariable("C64_DUMP_DIR") is { Length: > 0 } dir)
        {
            var size = display.RasterSize;
            var indices = new byte[size.Width * size.Height];
            display.CopyRasterTo(indices);
            File.WriteAllBytes(Path.Combine(dir, "diag.idx"), indices);
        }
    }
}
