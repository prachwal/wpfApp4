using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Chips.C64.Cia;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Tests.Machines;

/// <summary>Loads a C64 test program (a PRG with a BASIC "SYS" line) into a cycle machine that has booted the real KERNAL.</summary>
internal static class C64ReferenceProgram
{
    public static string? RomDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "roms", "c64", "c64-kernal.bin"))) return Path.Combine(dir.FullName, "roms", "c64");
        return null;
    }

    /// <summary>Boots the KERNAL, copies the program in and points the CPU at its SYS address; null when the file is missing.</summary>
    public static (Machine Machine, IDebuggableCpu Cpu, int Start)? Boot(string roms, string prgPath, Cia6526Revision cia = Cia6526Revision.Mos6526)
    {
        if (!File.Exists(prgPath)) return null;
        var set = new C64RomSet(File.ReadAllBytes(Path.Combine(roms, "c64-basic.bin")), File.ReadAllBytes(Path.Combine(roms, "c64-kernal.bin")), File.ReadAllBytes(Path.Combine(roms, "chargen-901225-01.bin")));
        var machine = C64CycleMachine.Create(set, ciaRevision: cia).Machine;
        machine.Run(5_000_000, CancellationToken.None); // KERNAL boot to the BASIC prompt (RAM test included)

        byte[] prg = File.ReadAllBytes(prgPath);
        int load = prg[0] | (prg[1] << 8);
        for (int i = 2; i < prg.Length; i++)
            machine.Bus.Write((uint)(load + i - 2), prg[i]);

        // The program starts with a BASIC line "SYS <start>": the digits follow the $9E token.
        int tokenAt = Array.IndexOf(prg, (byte)0x9E, 2);
        int start = 0;
        for (int i = tokenAt + 1; i < prg.Length && prg[i] is >= (byte)'0' and <= (byte)'9'; i++)
            start = start * 10 + (prg[i] - '0');

        var cpu = (IDebuggableCpu)machine.Cpu;
        machine.Cpu.Step(); // finish the instruction in flight: the program counter may only change on an instruction boundary
        cpu.SetRegister("PC", start);
        machine.Bus.Write(0x00, 0x2F);
        machine.Bus.Write(0x01, 0x37);
        return (machine, cpu, start);
    }

    public static string Screen(IC64MachineDisplay display)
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
