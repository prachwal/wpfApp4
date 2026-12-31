using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Numerics;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;

namespace WpfApp4.Emu.Cpu.I8080;

/// <summary>Intel 8080-compatible CPU.</summary>
public sealed class Cpu8080 : IDebuggableCpu, IInterruptible, ICpuBatchRunner
{
    private const byte Sign = 0x80, Zero = 0x40, AuxiliaryCarry = 0x10, Parity = 0x04, Carry = 0x01;
    private const byte FixedFlags = 0x02;
    private const int IdleHaltedCycles = 4; // zatrzymany 8080 nadal taktuje; krok musi zuzyc cykle
    private readonly IBus _bus;
    private readonly IPortBus _ports;
    private readonly RegisterValue[] _registers = [new("A", 0, 8), new("B", 0, 8), new("C", 0, 8), new("D", 0, 8), new("E", 0, 8), new("H", 0, 8), new("L", 0, 8), new("SP", 0, 16), new("PC", 0, 16), new("F", 2, 8)];
    private byte _a, _b, _c, _d, _e, _h, _l, _flags = FixedFlags;
    private ushort _sp, _pc;
    private long _cycles;
    private bool _halted, _interruptEnabled, _eiPending, _irq;
    private byte? _interruptOpcode;
    private byte[]? _interruptOperands; // bajty operandow podawane z magistrali danych w cyklu INTA
    private byte[]? _acknowledgeBytes;    // aktywne tylko podczas obslugi przerwania
    private int _acknowledgeIndex;

    public Cpu8080(IBus bus, IPortBus ports)
    {
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        _ports = ports ?? throw new ArgumentNullException(nameof(ports));
    }

    public string Name => "Intel 8080";
    public long TotalCycles => _cycles;
    public bool Halted => _halted && !(_irq && _interruptEnabled);
    public uint ProgramCounter => _pc;
    /// <summary>Synchronizes the register view; read this property after CPU steps before inspecting its values.</summary>
    public IReadOnlyList<RegisterValue> Registers { get { UpdateRegisters(); return _registers; } }
    public void SetIrq(bool asserted) => _irq = asserted;
    public void RaiseNmi() { }
    public void RaiseInterrupt(byte opcode)
    {
        _interruptOpcode = opcode;
        _interruptOperands = null;
        _irq = true;
    }

    /// <summary>
    /// Przerwanie z wielobajtowa instrukcja (np. CALL nn): kolejne bajty <paramref name="operands"/> sa podawane z magistrali
    /// danych zamiast z pamieci spod PC, a PC nie jest zmieniany przez ich pobranie. Brakujace bajty czytane sa jako 0xFF
    /// (pull-up magistrali).
    /// </summary>
    public void RaiseInterrupt(byte opcode, params byte[] operands)
    {
        ArgumentNullException.ThrowIfNull(operands);
        _interruptOpcode = opcode;
        _interruptOperands = operands.Length == 0 ? null : (byte[])operands.Clone();
        _irq = true;
    }

    public void Reset()
    {
        _a = _b = _c = _d = _e = _h = _l = 0; _sp = _pc = 0; _flags = FixedFlags;
        _cycles = 0; _halted = _interruptEnabled = _eiPending = _irq = false; _interruptOpcode = null; _interruptOperands = null;
        UpdateRegisters();
    }

    public CpuStepResult Step()
    {
        if (_irq && _interruptEnabled)
        {
            // Wektor to dowolny bajt instrukcji z magistrali (zwykle RST); operandy, jesli sa, tez z magistrali danych.
            var interrupt = _interruptOpcode ?? 0xFF;
            _acknowledgeBytes = _interruptOperands ?? [];
            _acknowledgeIndex = 0;
            _interruptEnabled = _eiPending = _irq = _halted = false; _interruptOpcode = null; _interruptOperands = null;
            try { return Complete(Execute(interrupt), false); }
            finally { _acknowledgeBytes = null; }
        }
        if (_halted) return Complete(IdleHaltedCycles, true);
        var opcode = Fetch();
        var delayEi = _eiPending;
        var cycles = Execute(opcode);
        if (delayEi && opcode != 0xFB) { _interruptEnabled = true; _eiPending = false; }
        return Complete(cycles, _halted);
    }

    // perf-reviewed 2026-12-31: ICpuBatchRunner.StepBatch skips per-step Machine.cs dispatch and defers _cycles update until batch exit.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public int StepBatch(int maxCycles, out bool halted)
    {
        var cycles = 0;
        long batchTotal = 0;
        while (cycles < maxCycles)
        {
            if (_irq && _interruptEnabled)
            {
                _cycles += batchTotal;
                batchTotal = 0;
                var res = Step();
                cycles += res.Cycles;
                if (res.Halted) break;
                continue;
            }
            if (_halted)
            {
                batchTotal += IdleHaltedCycles;
                cycles += IdleHaltedCycles;
                break;
            }
            var opcode = Fetch();
            var delayEi = _eiPending;
            var stepCycles = Execute(opcode);
            if (delayEi && opcode != 0xFB) { _interruptEnabled = true; _eiPending = false; }
            if (stepCycles <= 0) break;
            batchTotal += stepCycles;
            cycles += stepCycles;
            if (_halted) break;
        }
        _cycles += batchTotal;
        halted = _halted;
        return cycles;
    }

    public long GetRegister(string name) => name.ToUpperInvariant() switch
    {
        "A" => _a, "B" => _b, "C" => _c, "D" => _d, "E" => _e, "H" => _h, "L" => _l,
        "SP" => _sp, "PC" => _pc, "F" or "FLAGS" => _flags,
        "S" => Bit(Sign), "Z" => Bit(Zero), "AC" => Bit(AuxiliaryCarry), "P" => Bit(Parity), "CY" => Bit(Carry),
        _ => throw new ArgumentException($"Nieznany rejestr: {name}.", nameof(name))
    };

    public void SetRegister(string name, long value)
    {
        switch (name.ToUpperInvariant())
        {
            case "A": _a = (byte)value; break; case "B": _b = (byte)value; break; case "C": _c = (byte)value; break;
            case "D": _d = (byte)value; break; case "E": _e = (byte)value; break; case "H": _h = (byte)value; break;
            case "L": _l = (byte)value; break; case "SP": _sp = (ushort)value; break; case "PC": _pc = (ushort)value; break;
            case "F": case "FLAGS": _flags = Normalize((byte)value); break;
            case "S": SetFlag(Sign, value != 0); break; case "Z": SetFlag(Zero, value != 0); break;
            case "AC": SetFlag(AuxiliaryCarry, value != 0); break; case "P": SetFlag(Parity, value != 0); break;
            case "CY": SetFlag(Carry, value != 0); break;
            default: throw new ArgumentException($"Nieznany rejestr: {name}.", nameof(name));
        }
        UpdateRegisters();
    }

    public CpuSnapshot Capture() => new(Name, 1, JsonSerializer.SerializeToUtf8Bytes(new State(_a,_b,_c,_d,_e,_h,_l,_flags,_sp,_pc,_cycles,_halted,_interruptEnabled,_eiPending,_irq,_interruptOpcode,_interruptOperands)));
    public void Restore(CpuSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.CpuName != Name || snapshot.FormatVersion != 1) throw new ArgumentException("Migawka nie pasuje do rdzenia 8080.", nameof(snapshot));
        var s = JsonSerializer.Deserialize<State>(snapshot.State) ?? throw new ArgumentException("Nieprawidłowa migawka 8080.", nameof(snapshot));
        (_a,_b,_c,_d,_e,_h,_l,_flags,_sp,_pc,_cycles,_halted,_interruptEnabled,_eiPending,_irq,_interruptOpcode,_interruptOperands) = (s.A,s.B,s.C,s.D,s.E,s.H,s.L,Normalize(s.Flags),s.SP,s.PC,s.Cycles,s.Halted,s.InterruptEnabled,s.EiPending,s.Irq,s.InterruptOpcode,s.InterruptOperands);
        UpdateRegisters();
    }

    // Liczba cykli (stanow T) na opcode. Zajety warunkowy CALL/RET dodaje jeszcze 6.
    // Tabela i aliasy nieudokumentowanych opcodow pochodza z: https://github.com/superzazu/8080
    // (i8080.c, commit 274ffd7, MIT, (c) 2018 Nicolas Allemand), zweryfikowane tam na TST8080, 8080PRE, CPUTEST i 8080EXM.
    private static readonly byte[] OpcodeCycles =
    [
        4, 10, 7, 5, 5, 5, 7, 4, 4, 10, 7, 5, 5, 5, 7, 4,
        4, 10, 7, 5, 5, 5, 7, 4, 4, 10, 7, 5, 5, 5, 7, 4,
        4, 10, 16, 5, 5, 5, 7, 4, 4, 10, 16, 5, 5, 5, 7, 4,
        4, 10, 13, 5, 10, 10, 10, 4, 4, 10, 13, 5, 5, 5, 7, 4,
        5, 5, 5, 5, 5, 5, 7, 5, 5, 5, 5, 5, 5, 5, 7, 5,
        5, 5, 5, 5, 5, 5, 7, 5, 5, 5, 5, 5, 5, 5, 7, 5,
        5, 5, 5, 5, 5, 5, 7, 5, 5, 5, 5, 5, 5, 5, 7, 5,
        7, 7, 7, 7, 7, 7, 7, 7, 5, 5, 5, 5, 5, 5, 7, 5,
        4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4,
        4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4,
        4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4,
        4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4,
        5, 10, 10, 10, 11, 11, 7, 11, 5, 10, 10, 10, 11, 17, 7, 11,
        5, 10, 10, 10, 11, 11, 7, 11, 5, 10, 10, 10, 11, 17, 7, 11,
        5, 10, 10, 18, 11, 11, 7, 11, 5, 5, 10, 4, 11, 17, 7, 11,
        5, 10, 10, 4, 11, 11, 7, 11, 5, 5, 10, 4, 11, 17, 7, 11,
    ];

    /// <summary>Cykle jednego opcodu z tabeli (bez dodatku za zajety warunkowy CALL/RET).</summary>
    public static int BaseCycles(byte opcode) => OpcodeCycles[opcode];

    private int Execute(byte op)
    {
        var extra = 0;
        if ((op & 0xC0) == 0x40) { if (op == 0x76) _halted = true; else WriteReg((op >> 3) & 7, ReadReg(op & 7)); }
        else if ((op & 0xC7) == 0x06) WriteReg((op >> 3) & 7, Fetch());
        else if ((op & 0xC7) == 0x04) { var r = (op >> 3) & 7; WriteReg(r, Inr(ReadReg(r))); }
        else if ((op & 0xC7) == 0x05) { var r = (op >> 3) & 7; WriteReg(r, Dcr(ReadReg(r))); }
        else if ((op & 0xCF) == 0x01) SetPair((op >> 4) & 3, FetchWord());
        else if ((op & 0xCF) == 0x03) { var p = (op >> 4) & 3; SetPair(p, (ushort)(GetPair(p) + 1)); }
        else if ((op & 0xCF) == 0x0B) { var p = (op >> 4) & 3; SetPair(p, (ushort)(GetPair(p) - 1)); }
        else if ((op & 0xCF) == 0x09) { var sum = (uint)HL + GetPair((op >> 4) & 3); HL = (ushort)sum; SetFlag(Carry, sum > 0xFFFF); }
        else if ((op & 0xC7) == 0xC6) Alu((op >> 3) & 7, Fetch());
        else if ((op & 0xC0) == 0x80) Alu((op >> 3) & 7, ReadReg(op & 7));
        else switch (op)
        {
            case 0x00: case 0x08: case 0x10: case 0x18: case 0x20: case 0x28: case 0x30: case 0x38: break; // NOP i aliasy
            case 0x02: _bus.Write(BC, _a); break; case 0x12: _bus.Write(DE, _a); break;
            case 0x0A: _a = _bus.Read(BC); break; case 0x1A: _a = _bus.Read(DE); break;
            case 0x07: SetFlag(Carry, (_a & 0x80) != 0); _a = (byte)((_a << 1) | (_a >> 7)); break;
            case 0x0F: SetFlag(Carry, (_a & 1) != 0); _a = (byte)((_a >> 1) | (_a << 7)); break;
            case 0x17: { var c = Flag(Carry); SetFlag(Carry, (_a & 0x80) != 0); _a = (byte)((_a << 1) | (c ? 1 : 0)); break; }
            case 0x1F: { var c = Flag(Carry); SetFlag(Carry, (_a & 1) != 0); _a = (byte)((_a >> 1) | (c ? 0x80 : 0)); break; }
            case 0x22: { var a = FetchWord(); _bus.Write(a, _l); _bus.Write((ushort)(a + 1), _h); break; }
            case 0x2A: { var a = FetchWord(); _l = _bus.Read(a); _h = _bus.Read((ushort)(a + 1)); break; }
            case 0x32: _bus.Write(FetchWord(), _a); break; case 0x3A: _a = _bus.Read(FetchWord()); break;
            case 0x27: Daa(); break; case 0x2F: _a = (byte)~_a; break; case 0x37: SetFlag(Carry, true); break; case 0x3F: SetFlag(Carry, !Flag(Carry)); break;
            case 0xC3: case 0xCB: _pc = FetchWord(); break; // CB = nieudokumentowany JMP
            case 0xCD: case 0xDD: case 0xED: case 0xFD: { var a = FetchWord(); Push(_pc); _pc = a; break; } // DD/ED/FD = nieudokumentowane CALL
            case 0xC9: case 0xD9: _pc = Pop(); break; // D9 = nieudokumentowany RET
            case 0xD3: _ports.Out(FetchPort(), _a); break; case 0xDB: _a = _ports.In(FetchPort()); break;
            case 0xE3: { var lo = _bus.Read(_sp); var hi = _bus.Read((ushort)(_sp + 1)); _bus.Write(_sp, _l); _bus.Write((ushort)(_sp + 1), _h); _l = lo; _h = hi; break; }
            case 0xE9: _pc = HL; break; case 0xEB: (DE, HL) = (HL, DE); break; case 0xF9: _sp = HL; break;
            case 0xF3: _interruptEnabled = _eiPending = false; break; case 0xFB: _eiPending = true; break;
            default:
                if ((op & 0xCF) == 0xC5) { var p = (op >> 4) & 3; Push(p == 3 ? (ushort)((_a << 8) | _flags) : GetPair(p)); }
                else if ((op & 0xCF) == 0xC1) { var p = (op >> 4) & 3; var v = Pop(); if (p == 3) { _a = (byte)(v >> 8); _flags = Normalize((byte)v); } else SetPair(p, v); }
                else if ((op & 0xC7) == 0xC7) { Push(_pc); _pc = (ushort)(op & 0x38); }
                else if ((op & 0xC7) == 0xC2) { var a = FetchWord(); if (Condition((op >> 3) & 7)) _pc = a; }
                else if ((op & 0xC7) == 0xC4) { var a = FetchWord(); if (Condition((op >> 3) & 7)) { Push(_pc); _pc = a; extra = 6; } }
                else if ((op & 0xC7) == 0xC0) { if (Condition((op >> 3) & 7)) { _pc = Pop(); extra = 6; } }
                break;
        }

        return OpcodeCycles[op] + extra;
    }

    private void Alu(int operation, byte value)
    {
        var carry=Flag(Carry)?1:0; var a=_a; var result=0;
        switch(operation)
        {
            case 0: case 1: result=a+value+(operation==1?carry:0); SetFlag(AuxiliaryCarry,((a&15)+(value&15)+(operation==1?carry:0))>15); SetFlag(Carry,result>255); _a=(byte)result; SetSzp(_a); break;
            case 2: case 3: case 7: { var borrow=operation==3?carry:0; result=a-value-borrow; SetFlag(AuxiliaryCarry,((a^value^result)&0x10)==0); SetFlag(Carry,result<0); SetSzp((byte)result); if(operation!=7)_a=(byte)result; break; }
            case 4: _a&=value; SetFlag(AuxiliaryCarry,((a|value)&8)!=0); SetFlag(Carry,false); SetSzp(_a); break;
            case 5: _a^=value; SetFlag(AuxiliaryCarry,false); SetFlag(Carry,false); SetSzp(_a); break;
            case 6: _a|=value; SetFlag(AuxiliaryCarry,false); SetFlag(Carry,false); SetSzp(_a); break;
        }
    }
    private byte Inr(byte x) { var r=(byte)(x+1); SetFlag(AuxiliaryCarry,(x&15)==15); SetSzp(r); return r; }
    private byte Dcr(byte x) { var r=(byte)(x-1); SetFlag(AuxiliaryCarry,(r&15)!=15); SetSzp(r); return r; }
    private void Daa() { var old=_a; var correction=0; var cy=Flag(Carry); if((old&15)>9||Flag(AuxiliaryCarry)) correction|=6; if(old>0x99||cy){correction|=0x60;cy=true;} var sum=old+correction; SetFlag(AuxiliaryCarry,((old^sum^correction)&0x10)!=0); SetFlag(Carry,cy); _a=(byte)sum; SetSzp(_a); }
    private void SetSzp(byte x) { SetFlag(Sign,(x&0x80)!=0); SetFlag(Zero,x==0); SetFlag(Parity,(BitOperations.PopCount(x)&1)==0); _flags=Normalize(_flags); }
    private bool Condition(int c) => c switch {0=>!Flag(Zero),1=>Flag(Zero),2=>!Flag(Carry),3=>Flag(Carry),4=>!Flag(Parity),5=>Flag(Parity),6=>!Flag(Sign),7=>Flag(Sign),_=>false};
    private byte ReadReg(int r) => r switch {0=>_b,1=>_c,2=>_d,3=>_e,4=>_h,5=>_l,6=>_bus.Read(HL),_=>_a};
    private void WriteReg(int r,byte v) { switch(r){case 0:_b=v;break;case 1:_c=v;break;case 2:_d=v;break;case 3:_e=v;break;case 4:_h=v;break;case 5:_l=v;break;case 6:_bus.Write(HL,v);break;default:_a=v;break;} }
    private ushort GetPair(int p) => p switch {0=>BC,1=>DE,2=>HL,_=>_sp};
    private void SetPair(int p,ushort v) { switch(p){case 0:BC=v;break;case 1:DE=v;break;case 2:HL=v;break;default:_sp=v;break;} }
    private ushort BC { get=>(ushort)((_b<<8)|_c);set{_b=(byte)(value>>8);_c=(byte)value;} }
    private ushort DE { get=>(ushort)((_d<<8)|_e);set{_d=(byte)(value>>8);_e=(byte)value;} }
    private ushort HL { get=>(ushort)((_h<<8)|_l);set{_h=(byte)(value>>8);_l=(byte)value;} }
    private byte Fetch()
    {
        if (_acknowledgeBytes is not null) return _acknowledgeIndex < _acknowledgeBytes.Length ? _acknowledgeBytes[_acknowledgeIndex++] : (byte)0xFF;
        var x=_bus.Read(_pc);_pc++;return x;
    }
    private ushort FetchWord(){var lo=Fetch();return (ushort)(lo|(Fetch()<<8));}
    private ushort FetchPort(){var n=Fetch();return (ushort)(n|(n<<8));}
    private void Push(ushort v){_sp--;_bus.Write(_sp,(byte)(v>>8));_sp--;_bus.Write(_sp,(byte)v);}
    private ushort Pop(){var lo=_bus.Read(_sp);_sp++;var hi=_bus.Read(_sp);_sp++;return (ushort)(lo|(hi<<8));}
    private bool Flag(byte f)=>(_flags&f)!=0;
    private long Bit(byte f)=>Flag(f)?1:0;
    private void SetFlag(byte f,bool set)=>_flags=Normalize(set?(byte)(_flags|f):(byte)(_flags&~f));
    private static byte Normalize(byte f)=>(byte)((f&0xD7)|FixedFlags);
    // perf-reviewed 2026-12-07: defer register-list synchronization until Registers is read; Release best of 5: 1M JMP 36.5 -> 12.0 ms and 1.277M mixed steps 76.8 -> 23.0 ms, 0 B both.
    private CpuStepResult Complete(int cycles,bool halted){_cycles+=cycles;return new CpuStepResult(cycles,halted);}
    private void UpdateRegisters(){var values=new long[]{_a,_b,_c,_d,_e,_h,_l,_sp,_pc,_flags};for(var i=0;i<values.Length;i++)_registers[i]=_registers[i] with{Value=values[i]};}
    private sealed record State(byte A,byte B,byte C,byte D,byte E,byte H,byte L,byte Flags,ushort SP,ushort PC,long Cycles,bool Halted,bool InterruptEnabled,bool EiPending,bool Irq,byte? InterruptOpcode,byte[]? InterruptOperands=null);
}
