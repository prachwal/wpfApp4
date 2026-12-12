using System.Runtime.CompilerServices;
using WpfApp4.Emu.Cpu.Framework;

namespace WpfApp4.Emu.Cpu.I8085;

/// <summary>Wpisy tabeli opkodów 8085: RIM/SIM, EI/DI, Jcc/Ccc ze stanami T 8085 i nieudokumentowane opkody.</summary>
public sealed partial class Intel8085Cpu
{
    protected override unsafe void Configure(OpcodeTable<Intel8080Cpu> table)
    {
        base.Configure(table);
        var cycles = Config.OpcodeCycles;
        table.Set(0x20, &Intel8085Handlers.Rim, cycles[0x20]);
        table.Set(0x30, &Intel8085Handlers.Sim, cycles[0x30]);
        table.Set(0xFB, &Intel8085Handlers.Ei, cycles[0xFB]);
        table.Set(0xF3, &Intel8085Handlers.Di, cycles[0xF3]);
        for (var cc = 0; cc < 8; cc++)
        {
            table.Set((byte)(0xC2 | (cc << 3)), &Jcc, cycles[0xC2 | (cc << 3)]);
            table.Set((byte)(0xC4 | (cc << 3)), &Ccc, cycles[0xC4 | (cc << 3)]);
        }

        // Nieudokumentowane opkody 8085 (zamiast aliasów 8080 z bazy); cykle z tabeli 8085 w Intel8085Config.
        table.Set(0x08, &Dsub, cycles[0x08]);
        table.Set(0x10, &Arhl, cycles[0x10]);
        table.Set(0x18, &Rdel, cycles[0x18]);
        table.Set(0x28, &Ldhi, cycles[0x28]);
        table.Set(0x38, &Ldsi, cycles[0x38]);
        table.Set(0xCB, &Rstv, cycles[0xCB]);
        table.Set(0xD9, &Shlx, cycles[0xD9]);
        table.Set(0xDD, &Jnk, cycles[0xDD]);
        table.Set(0xED, &Lhlx, cycles[0xED]);
        table.Set(0xFD, &Jk, cycles[0xFD]);
    }

    // Jcc: 7 stanów bez skoku, 10 ze skokiem (tabela ma 7).
    private static int Jcc(Intel8080Cpu c)
    {
        var s = Unsafe.As<Intel8085Cpu>(c);
        var address = s.FetchWord();
        if (!s.Condition((s.Op >> 3) & 7)) return 0;
        s.ProgramCounter = address;
        return 3;
    }

    // Ccc: 9 stanów bez skoku, 18 ze skokiem (tabela ma 9; CallCond z 8080 zwraca 6 tylko przy skoku).
    private static int Ccc(Intel8080Cpu c) => CallCond(c) == 0 ? 0 : 9;
}
