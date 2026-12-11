using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Framework;

namespace WpfApp4.Emu.Cpu.I8085;

/// <summary>
/// Intel 8080 zbudowany na <see cref="CpuBase{TSelf,TConfig}"/>: rejestry, transfery i stos (część 1), ALU (<c>Intel8080Cpu.Alu.cs</c>).
/// Klasa nie jest <c>sealed</c>: dziedziczy po niej 8085. Stan potrzebny handlerom wariantu jest <c>internal</c> (handler statyczny nie dosięgnie składowych <c>protected</c>).
/// Flagi, cykle i nieudokumentowane aliasy są zgodne bit w bit z <c>Cpu8080</c>.
/// </summary>
// perf-reviewed 2026-12-11: Step idzie przez tabelę wskaźników z bazy; Intel8080PerformanceTests, 1 mln kroków, Release, najlepszy z 5, kolejność rdzeni zmienna co próbkę: stosunek do Cpu8080 0,41-0,71 na pętli JMP i 0,32-0,47 na programie mieszanym w 7 przebiegach (jeden wcześniejszy przebieg przy obciążonej maszynie dał 1,07, przed zmianą kolejności), 0 B; Debug 0,88 / 0,71.
public partial class Intel8080Cpu : CpuBase<Intel8080Cpu, Intel8080Config>
{

    private readonly RegisterValue[] _registers =
        [new("A", 0, 8), new("B", 0, 8), new("C", 0, 8), new("D", 0, 8), new("E", 0, 8), new("H", 0, 8), new("L", 0, 8), new("SP", 0, 16), new("PC", 0, 16), new("F", 2, 8)];

    internal readonly IBus Bus;
    internal readonly IPortBus Ports;

    /// <summary>Rejestry w kolejności kodowania opkodów (B C D E H L, M, A); indeks 6 to nieużywany slot, bo M jest pamięcią pod HL.</summary>
    internal RegisterFile R;

    internal ushort SP;
    internal byte Flags = Intel8080Config.FixedFlags;

    public Intel8080Cpu(IBus bus, IPortBus ports) : this(Intel8080Config.Default, bus, ports)
    {
    }

    /// <summary>Konstruktor wariantów (8085): własna konfiguracja z nazwą i tablicą cykli.</summary>
    protected Intel8080Cpu(Intel8080Config config, IBus bus, IPortBus ports) : base(config, bus)
    {
        Bus = bus;
        Ports = ports ?? throw new ArgumentNullException(nameof(ports));
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RegisterFile
    {
        public byte B, C, D, E, H, L, Mem, A;
    }

    /// <summary>Opkod wykonywanego rozkazu; dekodowanie pól (rejestr, para) w handlerach grup.</summary>
    internal byte Op
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => CurrentOpcode;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ref byte Reg(int index) => ref Unsafe.Add(ref R.B, index);

    internal ushort HL
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => (ushort)((R.H << 8) | R.L);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set
        {
            R.H = (byte)(value >> 8);
            R.L = (byte)value;
        }
    }

    /// <summary>Para rejestrów po numerze z opkodu: 0 BC, 1 DE, 2 HL, 3 SP.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ushort GetPair(int pair) => pair < 3 ? (ushort)((Reg(pair * 2) << 8) | Reg(pair * 2 + 1)) : SP;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SetPair(int pair, ushort value)
    {
        if (pair < 3)
        {
            Reg(pair * 2) = (byte)(value >> 8);
            Reg(pair * 2 + 1) = (byte)value;
        }
        else
        {
            SP = value;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal byte FetchByte() => _ackBytes is null ? Fetch() : AckByte();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ushort FetchWord()
    {
        var lo = FetchByte();
        return (ushort)(lo | (FetchByte() << 8));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Push(ushort value)
    {
        SP--;
        Bus.Write(SP, (byte)(value >> 8));
        SP--;
        Bus.Write(SP, (byte)value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ushort Pop()
    {
        var lo = Bus.Read(SP);
        SP++;
        var hi = Bus.Read(SP);
        SP++;
        return (ushort)(lo | (hi << 8));
    }

    /// <summary>Bit 1 flag zawsze ustawiony, bity 3 i 5 zawsze zerowe.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static byte Normalize(byte flags) => (byte)((flags & 0xD7) | Intel8080Config.FixedFlags);

    /// <summary>Widok rejestrów dla debuggera; wartości są synchronizowane dopiero przy odczycie, nie w każdym kroku.</summary>
    public override IReadOnlyList<RegisterValue> Registers
    {
        get
        {
            var r = _registers;
            r[0] = r[0] with { Value = R.A };
            r[1] = r[1] with { Value = R.B };
            r[2] = r[2] with { Value = R.C };
            r[3] = r[3] with { Value = R.D };
            r[4] = r[4] with { Value = R.E };
            r[5] = r[5] with { Value = R.H };
            r[6] = r[6] with { Value = R.L };
            r[7] = r[7] with { Value = SP };
            r[8] = r[8] with { Value = ProgramCounter };
            r[9] = r[9] with { Value = Flags };
            return r;
        }
    }

    public override long GetRegister(string name) => name.ToUpperInvariant() switch
    {
        "A" => R.A, "B" => R.B, "C" => R.C, "D" => R.D, "E" => R.E, "H" => R.H, "L" => R.L,
        "SP" => SP, "PC" => ProgramCounter, "F" or "FLAGS" => Flags,
        "S" => FlagBit(Intel8080Config.Sign), "Z" => FlagBit(Intel8080Config.Zero), "AC" => FlagBit(Intel8080Config.AuxiliaryCarry),
        "P" => FlagBit(Intel8080Config.Parity), "CY" => FlagBit(Intel8080Config.Carry),
        _ => throw new ArgumentException($"Nieznany rejestr: {name}.", nameof(name)),
    };

    public override void SetRegister(string name, long value)
    {
        switch (name.ToUpperInvariant())
        {
            case "A": R.A = (byte)value; break;
            case "B": R.B = (byte)value; break;
            case "C": R.C = (byte)value; break;
            case "D": R.D = (byte)value; break;
            case "E": R.E = (byte)value; break;
            case "H": R.H = (byte)value; break;
            case "L": R.L = (byte)value; break;
            case "SP": SP = (ushort)value; break;
            case "PC": ProgramCounter = (ushort)value; break;
            case "F": case "FLAGS": Flags = Normalize((byte)value); break;
            case "S": SetFlagBit(Intel8080Config.Sign, value != 0); break;
            case "Z": SetFlagBit(Intel8080Config.Zero, value != 0); break;
            case "AC": SetFlagBit(Intel8080Config.AuxiliaryCarry, value != 0); break;
            case "P": SetFlagBit(Intel8080Config.Parity, value != 0); break;
            case "CY": SetFlagBit(Intel8080Config.Carry, value != 0); break;
            default: throw new ArgumentException($"Nieznany rejestr: {name}.", nameof(name));
        }
    }

    private long FlagBit(byte flag) => (Flags & flag) != 0 ? 1 : 0;

    private void SetFlagBit(byte flag, bool set) => Flags = Normalize(set ? (byte)(Flags | flag) : (byte)(Flags & ~flag));

    protected override void OnReset()
    {
        R = default;
        SP = 0;
        Flags = Intel8080Config.FixedFlags;
        _ie = _eiPending = false;
        _eiMark = 0;
        _interruptOpcode = -1;
        _interruptOperands = null;
        _ackBytes = null;
    }

    // Układ: A B C D E H L F SP(2) | bity stanu | znacznik EI (8) | opkod przerwania | liczba operandów | operandy.
    protected override byte[] CaptureExtra()
    {
        var operands = _interruptOperands ?? [];
        var extra = new byte[ExtraFixedSize + operands.Length];
        extra[0] = R.A; extra[1] = R.B; extra[2] = R.C; extra[3] = R.D; extra[4] = R.E; extra[5] = R.H; extra[6] = R.L;
        extra[7] = Flags; extra[8] = (byte)SP; extra[9] = (byte)(SP >> 8);
        extra[10] = (byte)((_ie ? ExtraIe : 0) | (_eiPending ? ExtraEiPending : 0) | (_interruptOpcode >= 0 ? ExtraHasOpcode : 0));
        BinaryPrimitives.WriteInt64LittleEndian(extra.AsSpan(11), _eiMark);
        extra[19] = (byte)Math.Max(_interruptOpcode, 0);
        extra[20] = (byte)operands.Length;
        operands.CopyTo(extra, ExtraFixedSize);
        return extra;
    }

    protected override void RestoreExtra(byte[] data)
    {
        if (data.Length < ExtraFixedSize || data.Length != ExtraFixedSize + data[20]) throw new ArgumentException($"Nieprawidłowa migawka {Name}.", nameof(data));
        R.A = data[0]; R.B = data[1]; R.C = data[2]; R.D = data[3]; R.E = data[4]; R.H = data[5]; R.L = data[6];
        Flags = Normalize(data[7]);
        SP = (ushort)(data[8] | (data[9] << 8));
        _ie = (data[10] & ExtraIe) != 0;
        _eiPending = (data[10] & ExtraEiPending) != 0;
        _eiMark = BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(11));
        _interruptOpcode = (data[10] & ExtraHasOpcode) != 0 ? data[19] : -1;
        _interruptOperands = data[20] == 0 ? null : data[ExtraFixedSize..];
    }

    /// <summary>Wypełnia tabelę opkodami zakresu tego rdzenia; wariant woła <c>base.Configure(table)</c> i podmienia wybrane wpisy.</summary>
    protected override void Configure(OpcodeTable<Intel8080Cpu> table)
    {
        ConfigureTransfers(table);
        ConfigureAlu(table);
        ConfigureControl(table);
    }

    private unsafe void ConfigureTransfers(OpcodeTable<Intel8080Cpu> table)
    {
        var cycles = Config.OpcodeCycles;

        // MOV r,r' / r,M / M,r (0x76 to HLT, w Control).
        for (var op = 0x40; op <= 0x7F; op++)
        {
            if (op == 0x76) continue;
            var dst = (op >> 3) & 7;
            var src = op & 7;
            if (dst == 6) table.Set((byte)op, &MovMR, cycles[op]);
            else if (src == 6) table.Set((byte)op, &MovRM, cycles[op]);
            else table.Set((byte)op, &MovRR, cycles[op]);
        }

        for (var r = 0; r < 8; r++)
        {
            var mvi = 0x06 + (r << 3);
            table.Set((byte)mvi, r == 6 ? &MviM : &MviR, cycles[mvi]);
        }

        for (var p = 0; p < 4; p++)
        {
            var lxi = 0x01 + (p << 4);
            table.Set((byte)lxi, &Lxi, cycles[lxi]);
            var push = 0xC5 + (p << 4);
            table.Set((byte)push, &PushPair, cycles[push]);
            var pop = 0xC1 + (p << 4);
            table.Set((byte)pop, &PopPair, cycles[pop]);
        }

        table.Set(0x02, &Stax, cycles[0x02]);
        table.Set(0x12, &Stax, cycles[0x12]);
        table.Set(0x0A, &Ldax, cycles[0x0A]);
        table.Set(0x1A, &Ldax, cycles[0x1A]);
        table.Set(0x22, &Shld, cycles[0x22]);
        table.Set(0x2A, &Lhld, cycles[0x2A]);
        table.Set(0x32, &Sta, cycles[0x32]);
        table.Set(0x3A, &Lda, cycles[0x3A]);
        table.Set(0xEB, &Xchg, cycles[0xEB]);
        table.Set(0xE3, &Xthl, cycles[0xE3]);
        table.Set(0xF9, &Sphl, cycles[0xF9]);
        table.Set(0xE9, &Pchl, cycles[0xE9]);
    }

    private static int MovRR(Intel8080Cpu c)
    {
        var op = c.Op;
        c.Reg((op >> 3) & 7) = c.Reg(op & 7);
        return 0;
    }

    private static int MovRM(Intel8080Cpu c)
    {
        c.Reg((c.Op >> 3) & 7) = c.Bus.Read(c.HL);
        return 0;
    }

    private static int MovMR(Intel8080Cpu c)
    {
        c.Bus.Write(c.HL, c.Reg(c.Op & 7));
        return 0;
    }

    private static int MviR(Intel8080Cpu c)
    {
        var value = c.FetchByte();
        c.Reg((c.Op >> 3) & 7) = value;
        return 0;
    }

    private static int MviM(Intel8080Cpu c)
    {
        var value = c.FetchByte();
        c.Bus.Write(c.HL, value);
        return 0;
    }

    private static int Lxi(Intel8080Cpu c)
    {
        var value = c.FetchWord();
        c.SetPair((c.Op >> 4) & 3, value);
        return 0;
    }

    private static int Stax(Intel8080Cpu c)
    {
        c.Bus.Write(c.GetPair((c.Op >> 4) & 1), c.R.A);
        return 0;
    }

    private static int Ldax(Intel8080Cpu c)
    {
        c.R.A = c.Bus.Read(c.GetPair((c.Op >> 4) & 1));
        return 0;
    }

    private static int Shld(Intel8080Cpu c)
    {
        var address = c.FetchWord();
        c.Bus.Write(address, c.R.L);
        c.Bus.Write((ushort)(address + 1), c.R.H);
        return 0;
    }

    private static int Lhld(Intel8080Cpu c)
    {
        var address = c.FetchWord();
        c.R.L = c.Bus.Read(address);
        c.R.H = c.Bus.Read((ushort)(address + 1));
        return 0;
    }

    private static int Sta(Intel8080Cpu c)
    {
        c.Bus.Write(c.FetchWord(), c.R.A);
        return 0;
    }

    private static int Lda(Intel8080Cpu c)
    {
        c.R.A = c.Bus.Read(c.FetchWord());
        return 0;
    }

    private static int Xchg(Intel8080Cpu c)
    {
        (c.R.D, c.R.H) = (c.R.H, c.R.D);
        (c.R.E, c.R.L) = (c.R.L, c.R.E);
        return 0;
    }

    private static int Xthl(Intel8080Cpu c)
    {
        var lo = c.Bus.Read(c.SP);
        var hi = c.Bus.Read((ushort)(c.SP + 1));
        c.Bus.Write(c.SP, c.R.L);
        c.Bus.Write((ushort)(c.SP + 1), c.R.H);
        c.R.L = lo;
        c.R.H = hi;
        return 0;
    }

    private static int Sphl(Intel8080Cpu c)
    {
        c.SP = c.HL;
        return 0;
    }

    private static int Pchl(Intel8080Cpu c)
    {
        c.ProgramCounter = c.HL;
        return 0;
    }

    private static int PushPair(Intel8080Cpu c)
    {
        var pair = (c.Op >> 4) & 3;
        c.Push(pair == 3 ? (ushort)((c.R.A << 8) | c.Flags) : c.GetPair(pair));
        return 0;
    }

    private static int PopPair(Intel8080Cpu c)
    {
        var pair = (c.Op >> 4) & 3;
        var value = c.Pop();
        if (pair == 3)
        {
            c.R.A = (byte)(value >> 8);
            c.Flags = Normalize((byte)value);
        }
        else
        {
            c.SetPair(pair, value);
        }

        return 0;
    }
}
