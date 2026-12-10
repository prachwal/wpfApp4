using System.Globalization;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Chips.C64.Cia;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.Commodore;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Tests.Machines;

/// <summary>
/// Runs the interrupt programs of the VICE testprogs (<c>interrupts/</c>) on the cycle machine with the real KERNAL.
/// Needs <c>VICE_TESTPROGS_DIR</c> (the repository's root) and the C64 ROMs in <c>roms/c64</c>; without them every case returns at once.
/// Each program ends with the border set to 5 (green) on success and 2 or 10 on failure,
/// after comparing its own measurement with a dump or a rule taken from a real C64 (see the source next to each program).
/// </summary>
public sealed class C64ReferenceProgramTests(ITestOutputHelper output)
{
    private static readonly long CycleLimit = long.Parse(Environment.GetEnvironmentVariable("CIA_REF_CYCLES") ?? "60000000", CultureInfo.InvariantCulture);

    // Relative path, whether the program ends in a "jmp *" loop (branchquirk ends in "rts" into whatever is on the stack, so it is judged by
    // the border it sets last), and the CIA the program was recorded on: the "-old" files on a 6526, the "-new" files on a 6526A.
    public static IEnumerable<object[]> Programs() =>
    [
        ["irqnmi/irqnmi-old.prg", true, Cia6526Revision.Mos6526],
        ["irqnmi/irqnmi-new.prg", true, Cia6526Revision.Mos6526A],
        ["irqdummy/irqdummy.prg", true, Cia6526Revision.Mos6526],
        ["branchquirk/branchquirk-old.prg", false, Cia6526Revision.Mos6526],
        ["branchquirk/branchquirk-new.prg", false, Cia6526Revision.Mos6526A],
        ["branchquirk/branchquirk-nmiold.prg", false, Cia6526Revision.Mos6526],
        ["branchquirk/branchquirk-nminew.prg", false, Cia6526Revision.Mos6526A],
        ["irqnoack/ackcia.prg", true, Cia6526Revision.Mos6526],
        ["irqnoack/ackcia2.prg", true, Cia6526Revision.Mos6526],
        ["irqnoack/ackcia3.prg", true, Cia6526Revision.Mos6526],
    ];

    [Theory]
    [MemberData(nameof(Programs))]
    public void ProgramPasses(string relative, bool endsInLoop, Cia6526Revision cia)
    {
        string? root = Environment.GetEnvironmentVariable("VICE_TESTPROGS_DIR");
        if (root is null || C64ReferenceProgram.RomDirectory() is not { } roms)
            return;
        if (C64ReferenceProgram.Boot(roms, Path.Combine(root, "interrupts", relative), cia) is not { } boot)
            return;
        var (machine, cpu, start) = boot;

        long cycles = 0;
        bool done = false;
        while (cycles < CycleLimit && !done)
        {
            machine.Run(200_000, CancellationToken.None);
            cycles += 200_000;
            done = endsInLoop ? IsParkedInLoop(machine.Bus, (int)cpu.GetRegister("PC")) : (machine.Bus.Read(0xD020) & 0x0F) is 5 or 10;
        }

        int border = machine.Bus.Read(0xD020) & 0x0F;
        string screen = C64ReferenceProgram.Screen((IC64MachineDisplay)machine.Bus);
        output.WriteLine($"{relative}: border={border} finished={done} after {cycles} cycles, PC={cpu.GetRegister("PC"):X4} start={start:X4}");
        output.WriteLine(screen);
        Assert.True(done && border == 5, $"{relative}: finished={done}, border {border} (5 = success)\n{screen}");
    }

    /// <summary>True when the program counter sits on <c>JMP</c> to itself, which is how these programs end.</summary>
    private static bool IsParkedInLoop(WpfApp4.Emu.Abstractions.IBus bus, int pc) =>
        bus.Read((uint)pc) == 0x4C && bus.Read((uint)(pc + 1)) == (pc & 0xFF) && bus.Read((uint)(pc + 2)) == (pc >> 8);
}
