using System.Globalization;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.Commodore;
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

    // All 17 programs of the suite's CIA group pass (the run takes about 90 s with CIA_REF_CYCLES=60000000). cia1ta, cia1tb, cia2ta and
    // cia2tb are the slowest. imr, irq and nmi also cover the 6510 interrupt poll and the BRK/NMI vector choice, not only the chip.
    private static readonly string[] Programs17 = ["cia1ta", "cia1tb", "cia1tab", "cia1tb123", "cia2ta", "cia2tb", "cia2tb123", "cia1pb6", "cia1pb7", "cntdef", "cnto2", "icr01", "oneshot", "loadth", "imr", "irq", "nmi"];

    public static IEnumerable<object[]> Programs() => Programs17.Select(name => new object[] { name });

    [Theory]
    [MemberData(nameof(Programs))]
    public void LorenzProgramPasses(string name)
    {
        string? suite = Environment.GetEnvironmentVariable("CIA_REF_DIR");
        if (suite is null || C64ReferenceProgram.RomDirectory() is not { } roms || !File.Exists(Path.Combine(suite, name + ".prg")))
            return;

        if (C64ReferenceProgram.Boot(roms, Path.Combine(suite, name + ".prg")) is not { } boot)
            return;
        var (machine, cpu, start) = boot;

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

        string screen = C64ReferenceProgram.Screen((IC64MachineDisplay)machine.Bus);
        output.WriteLine($"{name}: border={border} after {cycles} cycles, PC={cpu.GetRegister("PC"):X4} start={start:X4} mem080e={machine.Bus.Read(0x80E):X2} d7ff={machine.Bus.Read(0xD7FF):X2}");
        output.WriteLine(screen);
        Assert.True(border == 13, $"{name} did not report success (border {border})\n{screen}");
    }
}
