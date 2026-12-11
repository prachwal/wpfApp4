using System.Runtime.CompilerServices;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Framework;

namespace WpfApp4.Emu.Cpu.I8085;

/// <summary>
/// Intel 8085 jako wariant 8080: RIM/SIM na opkodach 20h/30h, przerwania TRAP, RST 7.5/6.5/5.5 i INTR, linie SID/SOD, cykle z <see cref="Intel8085Config"/>.
/// Źródło: Intel MCS-85 User's Manual (RIM/SIM, przerwania); stan i układ bitów w <see cref="Intel8085Interrupts"/>.
/// TRAP i RST x.5 wchodzą pod wektor bez bajtów z magistrali (12 stanów T jak RST) i wyłączają IE, INTR działa jak w 8080.
/// Nieudokumentowane opkody 8085 (DSUB, ARHL...) nie są zaimplementowane: zostają aliasy 8080.
/// </summary>
// perf-reviewed 2026-12-11: RIM/SIM/EI/DI/Jcc/Ccc to wpisy tabeli, ścieżka kroku bez zmian; bramka 8080 w Release, najlepszy z 5: Intel8080Cpu/Cpu8080 0,45 (program mieszany), 0,62 (pętla JMP), 0 B (po poprawce 1); 8085 dodaje tylko TryServiceInterrupt przy żądaniu.
public sealed class Intel8085Cpu : Intel8080Cpu
{
    internal Intel8085Interrupts _int;

    public Intel8085Cpu(IBus bus, IPortBus ports) : base(Intel8085Config.Default, bus, ports) => _int.Reset();

    /// <summary>Wejście SID (czytane przez RIM, bit 7) i wyjście SOD (ustawiane przez SIM).</summary>
    public bool SidInput { get; set; }

    public bool SodOutput => _int.Sod;
    public bool Rst55Masked => (_int.Masks & 1) != 0;
    public bool Rst65Masked => (_int.Masks & 2) != 0;
    public bool Rst75Masked => (_int.Masks & 4) != 0;

    // Wejścia: TRAP (zbocze i poziom; RaiseNmi() to osobny impuls bez linii), RST 7.5 (zbocze, zatrzask), RST 6.5 i 5.5 (poziom).
    public void SetTrap(bool level) { _int.SetTrap(level); Gate(); }
    public void SetRst75(bool level) { _int.SetRst75(level); Gate(); }
    public void SetRst65(bool level) { _int.Rst65 = level; Gate(); }
    public void SetRst55(bool level) { _int.Rst55 = level; Gate(); }

    public override bool Halted => base.Halted && Vector() == 0;

    /// <summary>Impuls TRAP bez linii: czeka na obsługę niezależnie od <see cref="SetTrap"/> i od innych żądań (osobny zatrzask, nie wspólna bramka).</summary>
    public override void RaiseNmi() { _int.Pulse = true; Gate(); }

    // Krok bazowy zagląda do TryServiceInterrupt tylko przy IrqAsserted lub NmiPending; tu NmiPending oznacza "czeka żądanie TRAP lub RST x.5".
    // perf-todo: zamaskowany poziom 6.5/5.5 trzymany wysoko wywołuje TryServiceInterrupt w każdym kroku (jedno wirtualne wywołanie, bez alokacji); ulepszenie: bramka tylko dla żądań możliwych do obsłużenia, przeliczana przy SIM/EI.
    private void Gate() => NmiPending = _int.Requests;

    private int Vector() => _int.Vector(InterruptsEnabled);

    protected override bool TryServiceInterrupt(out int cycles)
    {
        Gate();
        var vector = Vector();
        if (vector == 0)
        {
            var served = base.TryServiceInterrupt(out cycles); // INTR; 8080 zeruje NmiPending
            if (served) _int.TrapSaved = false;
            Gate();
            return served;
        }

        _int.Accept(vector, InterruptsEnabled);
        _ie = _eiPending = false;
        Halted = false;
        Push((ushort)ProgramCounter);
        ProgramCounter = (ushort)vector;
        cycles = Config.OpcodeCycles[0xC7]; // jak RST
        Gate();
        return true;
    }

    protected override void OnReset() { base.OnReset(); _int.Reset(); Gate(); }

    protected override byte[] CaptureExtra()
    {
        var data = base.CaptureExtra();
        Array.Resize(ref data, data.Length + 2);
        (data[^2], data[^1]) = _int.Pack();
        return data;
    }

    protected override void RestoreExtra(byte[] data)
    {
        if (data.Length < 2 || (data[^1] & Intel8085Interrupts.ReservedBits) != 0) throw new ArgumentException($"Nieprawidłowa migawka {Name}.", nameof(data));
        base.RestoreExtra(data[..^2]);
        _int.Unpack(data[^2], data[^1]);
    }

    protected override void OnRestored() => Gate(); // nagłówek bazy przywraca NmiPending dopiero po RestoreExtra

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
