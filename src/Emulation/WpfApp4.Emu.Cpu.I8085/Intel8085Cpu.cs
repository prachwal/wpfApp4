using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Framework;

namespace WpfApp4.Emu.Cpu.I8085;

/// <summary>
/// Intel 8085 jako wariant 8080: RIM/SIM na opkodach 20h/30h, przerwania TRAP, RST 7.5/6.5/5.5 i INTR, linie SID/SOD, cykle z <see cref="Intel8085Config"/>.
/// Źródło: Intel MCS-85 User's Manual (RIM/SIM, przerwania); stan i układ bitów w <see cref="Intel8085Interrupts"/>.
/// TRAP i RST x.5 wchodzą pod wektor bez bajtów z magistrali (12 stanów T jak RST) i wyłączają IE, INTR działa jak w 8080.
/// Nieudokumentowane opkody 8085 (DSUB, ARHL, RDEL, LDHI, LDSI, SHLX, LHLX, JNK, JK, RSTV) w <see cref="Intel8085Undocumented"/>.
/// </summary>
// perf-reviewed 2026-12-11: RIM/SIM/EI/DI/Jcc/Ccc to wpisy tabeli, ścieżka kroku bez zmian; bramka 8080 w Release, najlepszy z 5: Intel8080Cpu/Cpu8080 0,45 (program mieszany), 0,62 (pętla JMP), 0 B (po poprawce 1); 8085 dodaje tylko TryServiceInterrupt przy żądaniu.
public sealed partial class Intel8085Cpu : Intel8080Cpu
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

    // Krok bazowy zagląda do TryServiceInterrupt tylko przy IrqAsserted lub NmiPending; tu NmiPending oznacza "czeka żądanie
    // możliwe do obsłużenia": TRAP/impuls zawsze, poziomy RST x.5 tylko niezamaskowane i przy włączonych przerwaniach
    // (_eiPending liczy się, bo okno opóźnienia EI domyka się bez żadnego kolejnego Gate). Bramka jest przeliczana przy każdej
    // zmianie stanu (linie, SIM, EI/DI, przyjęcie przerwania), nie w każdym kroku.
    // perf-reviewed 2026-12-12: bramka tylko dla żądań obsługiwalnych; zamaskowane RST 6.5 trzymane wysoko, pętla JMP,
    // 1 mln kroków, Release, najlepszy z 5: 42,3 -> 20,4 ms (ścieżka bez żądania 20,5 ms), 0 B.
    internal void Gate() => NmiPending = _int.Trap || _int.Pulse
        || (_ie || _eiPending) && ((_int.Rst75 && (_int.Masks & 4) == 0)
            || (_int.Rst65 && (_int.Masks & 2) == 0)
            || (_int.Rst55 && (_int.Masks & 1) == 0));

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

    // Bajt flag dopisany surowy (po _int.Pack z Intel8080Cpu): RestoreExtra 8080 normalizuje flagi do układu
    // 8080 (bit 1 = 1, bit 5 = 0), a 8085 trzyma na nich nieudokumentowane V i K.
    protected override byte[] CaptureExtra()
    {
        var data = base.CaptureExtra();
        Array.Resize(ref data, data.Length + 3);
        (data[^3], data[^2]) = _int.Pack();
        data[^1] = Flags;
        return data;
    }

    protected override void RestoreExtra(byte[] data)
    {
        if (data.Length < 3 || (data[^2] & Intel8085Interrupts.ReservedBits) != 0) throw new ArgumentException($"Nieprawidłowa migawka {Name}.", nameof(data));
        base.RestoreExtra(data[..^3]);
        _int.Unpack(data[^3], data[^2]);
        Flags = data[^1];
    }

    protected override void OnRestored() => Gate(); // nagłówek bazy przywraca NmiPending dopiero po RestoreExtra
}
