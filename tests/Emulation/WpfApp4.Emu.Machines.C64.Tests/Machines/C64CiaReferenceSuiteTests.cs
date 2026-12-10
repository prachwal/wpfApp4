using System.Globalization;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cycle;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Tests.Machines;

/// <summary>
/// Runs the CIA programs of Wolfgang Lorenz's C64 Emulator Test Suite (public domain) on the cycle machine with the real KERNAL.
/// Needs <c>CIA_REF_DIR</c> (the suite's <c>src</c> folder, from the VICE testprogs) and the C64 ROMs in <c>roms/c64</c>;
/// without them every case returns at once. The programs write $00 or $FF to $D7FF and set the border to 13 or 10 when they finish.
/// </summary>
public sealed class C64CiaReferenceSuiteTests(ITestOutputHelper output)
{
    private static readonly long CycleLimit = long.Parse(Environment.GetEnvironmentVariable("CIA_REF_CYCLES") ?? "400000000", CultureInfo.InvariantCulture);

    private static string? RomDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "roms", "c64", "c64-kernal.bin"))) return Path.Combine(dir.FullName, "roms", "c64");
        return null;
    }

    // All 17 programs of the suite's CIA group pass (the run takes about 90 s with CIA_REF_CYCLES=60000000). cia1ta, cia1tb, cia2ta and
    // cia2tb are the slowest. imr, irq and nmi also cover the 6510 interrupt poll and the BRK/NMI vector choice, not only the chip.
    private static readonly string[] Programs17 = ["cia1ta", "cia1tb", "cia1tab", "cia1tb123", "cia2ta", "cia2tb", "cia2tb123", "cia1pb6", "cia1pb7", "cntdef", "cnto2", "icr01", "oneshot", "loadth", "imr", "irq", "nmi"];

    public static IEnumerable<object[]> Programs() => Programs17.Select(name => new object[] { name });

    [Theory]
    [MemberData(nameof(Programs))]
    public void LorenzProgramPasses(string name)
    {
        string? suite = Environment.GetEnvironmentVariable("CIA_REF_DIR");
        if (suite is null || RomDirectory() is not { } roms || !File.Exists(Path.Combine(suite, name + ".prg")))
            return;

        var set = new C64RomSet(File.ReadAllBytes(Path.Combine(roms, "c64-basic.bin")), File.ReadAllBytes(Path.Combine(roms, "c64-kernal.bin")), File.ReadAllBytes(Path.Combine(roms, "chargen-901225-01.bin")));
        var built = C64CycleMachine.Create(set);
        var machine = built.Machine;
        machine.Run(5_000_000, CancellationToken.None); // KERNAL boot to the BASIC prompt (RAM test included)

        byte[] prg = File.ReadAllBytes(Path.Combine(suite, name + ".prg"));
        int load = prg[0] | (prg[1] << 8);
        for (int i = 2; i < prg.Length; i++)
            machine.Bus.Write((uint)(load + i - 2), prg[i]);

        // The program starts with a BASIC line "SYS <start>": the digits follow the $9E token.
        int tokenAt = Array.IndexOf(prg, (byte)0x9E, 2) ;
        int start = 0;
        for (int i = tokenAt + 1; i < prg.Length && prg[i] is >= (byte)'0' and <= (byte)'9'; i++)
            start = start * 10 + (prg[i] - '0');

        var cpu = (IDebuggableCpu)machine.Cpu;
        machine.Cpu.Step(); // finish the instruction in flight: the program counter may only change on an instruction boundary
        cpu.SetRegister("PC", start);
        machine.Bus.Write(0x00, 0x2F);
        machine.Bus.Write(0x01, 0x37);

        long cycles = 0;
        int border = 0;
        while (cycles < CycleLimit)
        {
            machine.Run(50_000, CancellationToken.None);
            cycles += 50_000;
            border = machine.Bus.Read(0xD020) & 0x0F;
            if (border is 13 or 10)
                break;
        }

        string screen = Screen((IC64MachineDisplay)machine.Bus);
        output.WriteLine($"{name}: border={border} after {cycles} cycles, PC={cpu.GetRegister("PC"):X4} start={start:X4} mem080e={machine.Bus.Read(0x80E):X2} d7ff={machine.Bus.Read(0xD7FF):X2}");
        output.WriteLine(screen);
        Assert.True(border == 13, $"{name} did not report success (border {border})\n{screen}");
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
}
