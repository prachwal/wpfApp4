using System.Runtime.CompilerServices;
using WpfApp4.Emu.Cpu.Framework;

namespace WpfApp4.Emu.Cpu.I8085;

/// <summary>
/// Skoki, wywołania, powroty, RST, NOP, HLT, EI/DI, IN/OUT oraz przerwania (<see cref="SetIrq"/>, <c>RaiseInterrupt</c>).
/// Zachowanie jest zgodne z <c>Cpu8080</c>, także tam, gdzie odbiega od układu Intela (EI;DI zostawia przerwania włączone).
/// </summary>
public partial class Intel8080Cpu
{
    private const int ExtraFixedSize = 10 + 1 + 8 + 1 + 1; // rejestry i SP, bity stanu, znacznik EI, opkod przerwania, liczba operandów
    private const byte ExtraIe = 1, ExtraEiPending = 2, ExtraHasOpcode = 4;

    // Maski flag warunków w kolejności kodowania (para NZ/Z, NC/C, PO/PE, P/M): Z, C, P, S; bajt = warunek >> 1.
    private const uint ConditionMasks = (uint)Sign << 24 | (uint)Parity << 16 | (uint)Carry << 8 | Zero;

    // internal: wariant 8085 (ten sam projekt) wyłącza IE przy obsłudze RST x.5/TRAP i czyta je w RIM.
    internal bool _ie;
    internal bool _eiPending;

    // EI włącza przerwania dopiero po następnej instrukcji. Zamiast sprawdzać to po każdym kroku, EI zapisuje tu licznik cykli
    // po swoim zakończeniu: dopóki TotalCycles == _eiMark, nie wykonano jeszcze żadnej instrukcji po EI.
    private long _eiMark;

    private int _interruptOpcode = -1; // -1: nie podano, na magistrali danych jest 0xFF (RST 7)
    private byte[]? _interruptOperands;
    private static readonly byte[] NoOperands = [];
    private byte[]? _ackBytes; // bajty z magistrali danych, tylko podczas obsługi przerwania
    private int _ackIndex;

    /// <summary>Przerwania włączone: po EI efekt następuje po następnej instrukcji.</summary>
    internal bool InterruptsEnabled => _ie || (_eiPending && TotalCycles > _eiMark);

    /// <summary>Zatrzymany CPU wznawia się, gdy przerwanie jest wystawione i dozwolone (jak w <c>Cpu8080</c>).</summary>
    public override bool Halted => base.Halted && !(IrqAsserted && InterruptsEnabled);

    /// <summary>Zgłasza przerwanie z jednobajtową instrukcją z magistrali danych (zwykle RST).</summary>
    public void RaiseInterrupt(byte opcode)
    {
        _interruptOpcode = opcode;
        _interruptOperands = null;
        SetIrq(true);
    }

    /// <summary>
    /// Przerwanie z wielobajtową instrukcją (np. CALL nn): kolejne bajty <paramref name="operands"/> są podawane z magistrali danych
    /// zamiast z pamięci spod PC, a PC nie zmienia się przez ich pobranie. Brakujące bajty są czytane jako 0xFF (pull-up magistrali).
    /// </summary>
    public void RaiseInterrupt(byte opcode, params byte[] operands)
    {
        ArgumentNullException.ThrowIfNull(operands);
        if (operands.Length > byte.MaxValue) throw new ArgumentException("Migawka trzyma liczbę operandów w jednym bajcie: najwyżej 255.", nameof(operands));
        _interruptOpcode = opcode;
        _interruptOperands = operands.Length == 0 ? null : (byte[])operands.Clone();
        SetIrq(true);
    }

    protected override bool TryServiceInterrupt(out int cycles)
    {
        NmiPending = false; // 8080 nie ma NMI
        if (!IrqAsserted || !InterruptsEnabled)
        {
            cycles = 0;
            return false;
        }

        var opcode = _interruptOpcode < 0 ? (byte)0xFF : (byte)_interruptOpcode;
        _ackBytes = _interruptOperands ?? NoOperands;
        _ackIndex = 0;
        _ie = _eiPending = false;
        _interruptOpcode = -1;
        _interruptOperands = null;
        SetIrq(false);
        Halted = false;
        try
        {
            cycles = ExecuteOpcode(opcode);
        }
        finally
        {
            _ackBytes = null;
        }

        return true;
    }

    /// <summary>Bajt z magistrali danych podczas obsługi przerwania; po wyczerpaniu operandów 0xFF.</summary>
    private byte AckByte() => _ackIndex < _ackBytes!.Length ? _ackBytes[_ackIndex++] : (byte)0xFF;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ushort FetchPort()
    {
        var port = FetchByte();
        return (ushort)(port | (port << 8)); // 8080 wystawia numer portu na obu połówkach adresu
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool Condition(int condition) =>
        ((Flags & (byte)(ConditionMasks >> ((condition >> 1) << 3))) != 0) == ((condition & 1) != 0);

    private unsafe void ConfigureControl(OpcodeTable<Intel8080Cpu> table)
    {
        var cycles = Config.OpcodeCycles;

        foreach (var nop in (ReadOnlySpan<byte>)[0x00, 0x08, 0x10, 0x18, 0x20, 0x28, 0x30, 0x38])
            table.Set(nop, &Nop, cycles[nop]);

        table.Set(0x76, &Hlt, cycles[0x76]);
        table.Set(0xC3, &Jmp, cycles[0xC3]);
        table.Set(0xCB, &Jmp, cycles[0xCB]); // nieudokumentowany JMP
        table.Set(0xC9, &Ret, cycles[0xC9]);
        table.Set(0xD9, &Ret, cycles[0xD9]); // nieudokumentowany RET
        foreach (var call in (ReadOnlySpan<byte>)[0xCD, 0xDD, 0xED, 0xFD]) // DD/ED/FD: nieudokumentowane CALL
            table.Set(call, &Call, cycles[call]);

        for (var condition = 0; condition < 8; condition++)
        {
            var shift = condition << 3;
            table.Set((byte)(0xC0 | shift), &RetCond, cycles[0xC0 | shift]);
            table.Set((byte)(0xC2 | shift), &JmpCond, cycles[0xC2 | shift]);
            table.Set((byte)(0xC4 | shift), &CallCond, cycles[0xC4 | shift]);
            table.Set((byte)(0xC7 | shift), &Rst, cycles[0xC7 | shift]);
        }

        table.Set(0xD3, &Out, cycles[0xD3]);
        table.Set(0xDB, &In, cycles[0xDB]);
        table.Set(0xF3, &Di, cycles[0xF3]);
        table.Set(0xFB, &Ei, cycles[0xFB]);
    }

    private static int Nop(Intel8080Cpu c) => 0;

    private static int Hlt(Intel8080Cpu c)
    {
        c.Halted = true;
        return 0;
    }

    private static int Jmp(Intel8080Cpu c)
    {
        c.ProgramCounter = c.FetchWord();
        return 0;
    }

    private static int JmpCond(Intel8080Cpu c)
    {
        var address = c.FetchWord();
        if (c.Condition((c.Op >> 3) & 7)) c.ProgramCounter = address;
        return 0;
    }

    private static int Call(Intel8080Cpu c)
    {
        var address = c.FetchWord();
        c.Push((ushort)c.ProgramCounter);
        c.ProgramCounter = address;
        return 0;
    }

    internal static int CallCond(Intel8080Cpu c)
    {
        var address = c.FetchWord();
        if (!c.Condition((c.Op >> 3) & 7)) return 0;
        c.Push((ushort)c.ProgramCounter);
        c.ProgramCounter = address;
        return 6;
    }

    private static int Ret(Intel8080Cpu c)
    {
        c.ProgramCounter = c.Pop();
        return 0;
    }

    private static int RetCond(Intel8080Cpu c)
    {
        if (!c.Condition((c.Op >> 3) & 7)) return 0;
        c.ProgramCounter = c.Pop();
        return 6;
    }

    private static int Rst(Intel8080Cpu c)
    {
        c.Push((ushort)c.ProgramCounter);
        c.ProgramCounter = (ushort)(c.Op & 0x38);
        return 0;
    }

    private static int In(Intel8080Cpu c)
    {
        c.R.A = c.Ports.In(c.FetchPort());
        return 0;
    }

    private static int Out(Intel8080Cpu c)
    {
        c.Ports.Out(c.FetchPort(), c.R.A);
        return 0;
    }

    internal static int Ei(Intel8080Cpu c)
    {
        c._ie = c.InterruptsEnabled; // zatrzaśnij już zakończone, odroczone EI, zanim ten EI ustawi nowy znacznik
        c._eiPending = true;
        c._eiMark = c.TotalCycles + c.Config.OpcodeCycles[0xFB]; // TotalCycles po zakończeniu tego kroku
        return 0;
    }

    internal static int Di(Intel8080Cpu c)
    {
        // Zgodnie z Cpu8080: DI tuż po EI (w jego opóźnieniu) kończy się włączonymi przerwaniami, bo opóźnione EI wygrywa.
        // Układ Intela wyłączyłby je; rozbieżność celowo zachowana do czasu decyzji dla obu rdzeni.
        c._ie = c._eiPending && c.TotalCycles == c._eiMark;
        c._eiPending = false;
        return 0;
    }
}
