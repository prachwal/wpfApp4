// Pochodzi z: cpu-vibe-011 (CpuVibe.Intel8086/Intel8087Cpu.cs), autor: Przemyslaw Rachwal; pamięć przez IBus zamiast tablicy stanu procesora.

using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I8086.Fpu;

public sealed record Fpu8087Snapshot(Fpu8087State State, int BusyCycles, bool SkipNextElapse);

/// <summary>
/// Intel 8087 numeric coprocessor — the numeric execution unit half of the real chip's
/// Control-Unit/Numeric-Execution-Unit split (the CU half is <see cref="Cpu8086"/>'s own
/// ESC/ModR/M decode, which this class doesn't duplicate — see
/// docs/intel-8087/05-implementation-plan.md). Dispatches on the decoded (Y,X) opcode from
/// docs/intel-8087/06-opcode-table.md's die-derived tables, sourced from Ken Shirriff's 8087
/// die analysis and cross-checked against coder32.
///
/// <para><b>Scope, stated up front (all per that doc's own recommended first cut):</b></para>
/// <list type="bullet">
/// <item><description>Extended-precision registers are <see cref="double"/> (Option 1) — correct
/// instruction-set coverage, not bit-exact 80-bit rounding. The 80-bit memory format is still
/// read/written correctly (see <see cref="ReadExtended80"/>/<see cref="WriteExtended80"/>) for
/// values within double's representable range.</description></item>
/// <item><description>Rounding control (<see cref="Fpu8087State.RoundingControl"/>) is stored and
/// readable but not applied to arithmetic — .NET's <see cref="double"/> always rounds
/// nearest-even at the hardware FPU level. Precision control likewise isn't applied to
/// intermediate rounding.</description></item>
/// <item><description>Transcendentals use <see cref="Math"/> library calls, not the real CORDIC
/// algorithm — ponytail: accuracy ceiling is whatever <see cref="Math"/> gives, not bit-exact to
/// real 8087 CORDIC output; upgrade to real CORDIC only if a test demands it.</description></item>
/// <item><description><c>FLDENV</c>/<c>FSTENV</c>/<c>FSAVE</c>/<c>FRSTOR</c> are implemented in the
/// real-mode 14/94-byte layout (<c>StoreEnvironment</c>); the protected-mode layout is used
/// only by <see cref="Fpu80287"/> after FSETPM.</description></item>
/// <item><description>Exception masking: invalid, zero-divide and selected conversion exceptions set status flags and, when
/// unmasked, request an interrupt through <see cref="UnmaskedErrorRaised"/>. The machine routes
/// that signal to XT NMI or AT IRQ13.</description></item>
/// </list>
/// </summary>
// perf-reviewed 2026-12-22: Release FNCLEX+Elapse x1M 34.0 -> 32.1 ms; FST m32+Elapse x1M 39.2 -> 43.4 ms, 0 -> 0 B (best of five).
public class Fpu8087 : ICoprocessor8087
{
    private readonly Fpu8087State _state;
    private readonly IBus _bus;
    private readonly ICoprocessorHost _host;
    private readonly bool _clock287;

    public Fpu8087(Fpu8087State state, IBus bus, ICoprocessorHost host) : this(state, bus, host, false) { }

    protected Fpu8087(Fpu8087State state, IBus bus, ICoprocessorHost host, bool clock287)
    {
        _state = state;
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _clock287 = clock287;
    }

    /// <inheritdoc/>
    public bool Busy => _busyCycles > 0;

    public Fpu8087Snapshot CaptureSnapshot() => new(_state.Clone(), _busyCycles, _skipNextElapse);

    public static void ValidateSnapshot(Fpu8087Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.State is null || snapshot.State.Stack is null || snapshot.State.Stack.Length != 8
            || snapshot.State.SlotOccupied is null || snapshot.State.SlotOccupied.Length != 8
            || snapshot.State.Top is < 0 or > 7 || snapshot.State.RoundingControl is < 0 or > 3
            || snapshot.State.PrecisionControl is < 0 or > 3 || snapshot.State.Opcode > 0x07FF
            || snapshot.BusyCycles is < 0 or > 1_500 || (snapshot.SkipNextElapse && snapshot.BusyCycles == 0))
            throw new InvalidDataException("Stan koprocesora 8087 ma nieprawidłowy stos, rejestry lub czas.");
    }

    public void RestoreSnapshot(Fpu8087Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ValidateSnapshot(snapshot);
        _state.CopyFrom(snapshot.State);
        _busyCycles = snapshot.BusyCycles;
        _skipNextElapse = snapshot.SkipNextElapse;
    }

    /// <summary>Sprzętowy RESET układu: stan FINIT, bez zaległego czasu rozkazu.</summary>
    public virtual void Reset()
    {
        _state.Reset();
        _busyCycles = 0;
        _skipNextElapse = false;
    }

    // Czas: wynik liczony jest od razu (synchronicznie), ale koprocesor „zajmuje się” instrukcją przez typową liczbę taktów z karty
    // katalogowej, a procesor płaci za to dopiero przy WAIT lub następnym ESC (do tego czasu liczy równolegle).
    private int _busyCycles;
    private bool _skipNextElapse;

    /// <inheritdoc/>
    public int DrainBusyCycles()
    {
        var remaining = _busyCycles;
        _busyCycles = 0;
        return remaining;
    }

    /// <inheritdoc/>
    public void Elapse(int cycles)
    {
        if (_skipNextElapse) { _skipNextElapse = false; return; } // krok samego ESC nie skraca własnej instrukcji
        _busyCycles = Math.Max(0, _busyCycles - cycles);
    }

    /// <inheritdoc/>
    public void Execute(byte esc, byte modrm, RmOperand operand)
    {
        int y = esc - 0xD8;
        int mod = (modrm >> 6) & 3;
        int x = (modrm >> 3) & 7;
        int r = modrm & 7;

        // wskaźniki środowiska: ostatni rozkaz i operand pamięci; FLDENV/FSTENV/FRSTOR/FSAVE ich nie zmieniają
        // ponytail: zapis wskaźników także dla rozkazów sterujących (FLDCW, FSTSW…), bez wyjątków 8087 – wystarcza do FSTENV/FSAVE
        if (!IsEnvironmentOp(y, x, mod))
        {
            _state.IpSelector = _host.CodeSegment;
            _state.IpOffset = _host.InstructionOffset32;
            _state.Opcode = (ushort)((y << 8) | modrm);
            if (mod != 3)
            {
                _state.DataSelector = operand.Segment;
                _state.DataOffset = operand.Offset32;
            }
        }

        if (mod == 3)
        {
            ExecuteRegisterForm(y, modrm, x, r);
        }
        else
        {
            ExecuteMemoryForm(y, x, operand);
        }

        var cycles = _clock287 ? Fpu80287Timing.Cycles(esc, modrm, _state.PrecisionControl) : Fpu8087Timing.Cycles(esc, modrm);
        _busyCycles = _clock287 ? (cycles * 3 + 1) / 2 : cycles;
        _skipNextElapse = true;
    }

    protected virtual bool HasInterruptMask => true;

    // --- physical memory access (mirrors Cpu8086's own PhysicalAddress — duplicated rather
    // than exposed across the class, same small-helper-duplication precedent as Z80Cpu/
    // Intel8085Cpu's EvalCond/Push/Pop) ---

    private int OperandAddress(RmOperand operand) => _host.LinearAddress(operand.Segment, operand.Offset32);

    // --- data format conversions (docs/intel-8087/01-registers-data-formats.md) ---

    private double ReadMem32Real(RmOperand op, out bool blocked)
    {
        int addr = OperandAddress(operand: op);
        int bits = _bus.Read((uint)(addr)) | (_bus.Read((uint)(addr + 1)) << 8) | (_bus.Read((uint)(addr + 2)) << 16) | (_bus.Read((uint)(addr + 3)) << 24);
        bool denormal = (bits & 0x7F800000) == 0 && (bits & 0x007FFFFF) != 0;
        if (denormal) RaiseDenormal();
        blocked = denormal && !_state.DenormalMask;
        return BitConverter.Int32BitsToSingle(bits);
    }

    private bool WriteMem32Real(RmOperand op, double value)
    {
        float rounded = (float)value;
        // Exactly representable normal values cannot raise a conversion exception.
        if (!(float.IsNormal(rounded) && (double)rounded == value) && double.IsFinite(value) && value != 0)
        {
            // Intel 287 manual, table 1-17: short-real stores test the destination exponent.
            if (Math.Abs(value) < 1.1754943508222875E-38)
            {
                _state.UnderflowError = true;
                if (!_state.UnderflowMask) { SignalError(); return false; }
            }
            if (_state.RoundingControl != 0)
            {
                if (_state.RoundingControl == 1 && rounded > value)
                    rounded = MathF.BitDecrement(rounded);
                else if (_state.RoundingControl == 2 && rounded < value)
                    rounded = MathF.BitIncrement(rounded);
                else if (_state.RoundingControl == 3 && Math.Abs((double)rounded) > Math.Abs(value))
                    rounded = value > 0 ? MathF.BitDecrement(rounded) : MathF.BitIncrement(rounded);
            }
            if (Math.Abs(value) >= 3.402823669209385E38 || float.IsInfinity(rounded))
            {
                _state.OverflowError = true;
                if (!_state.OverflowMask) { SignalError(); return false; }
                // Masked overflow returns infinity or the largest finite value for directed rounding.
                bool negative = value < 0;
                rounded = _state.RoundingControl switch
                {
                    1 when !negative => float.MaxValue,
                    2 when negative => -float.MaxValue,
                    3 => negative ? -float.MaxValue : float.MaxValue,
                    _ => negative ? float.NegativeInfinity : float.PositiveInfinity
                };
                RaisePrecision();
            }
            else if ((double)rounded != value) RaisePrecision();
        }
        int addr = OperandAddress(op);
        int bits = BitConverter.SingleToInt32Bits(rounded);
        _bus.Write((uint)(addr), (byte)bits);
        _bus.Write((uint)(addr + 1), (byte)(bits >> 8));
        _bus.Write((uint)(addr + 2), (byte)(bits >> 16));
        _bus.Write((uint)(addr + 3), (byte)(bits >> 24));
        return true;
    }

    private double ReadMem64Real(RmOperand op, out bool blocked)
    {
        int addr = OperandAddress(op);
        long bits = 0;
        for (int i = 0; i < 8; i++) bits |= (long)_bus.Read((uint)(addr + i)) << (8 * i);
        bool denormal = (bits & 0x7FF0000000000000L) == 0 && (bits & 0x000FFFFFFFFFFFFFL) != 0;
        if (denormal) RaiseDenormal();
        blocked = denormal && !_state.DenormalMask;
        return BitConverter.Int64BitsToDouble(bits);
    }

    private void WriteMem64Real(RmOperand op, double value)
    {
        int addr = OperandAddress(op);
        long bits = BitConverter.DoubleToInt64Bits(value);
        for (int i = 0; i < 8; i++) _bus.Write((uint)(addr + i), (byte)(bits >> (8 * i)));
    }

    /// <summary>80-bit extended real: 64-bit explicit mantissa (no implicit leading 1, unlike
    /// double) + 15-bit exponent (bias 16383) + sign, little-endian. Converts through
    /// <see cref="double"/>'s own bit layout — exact for values within double's ~308-order
    /// range, per the class doc comment's Option-1 scope.</summary>
    private double ReadExtended80(RmOperand op)
    {
        int addr = OperandAddress(op);
        ulong mantissa = 0;
        for (int i = 0; i < 8; i++) mantissa |= (ulong)_bus.Read((uint)(addr + i)) << (8 * i);
        ushort sigExp = (ushort)(_bus.Read((uint)(addr + 8)) | (_bus.Read((uint)(addr + 9)) << 8));
        bool sign = (sigExp & 0x8000) != 0;
        int extExp = sigExp & 0x7FFF;

        if (extExp == 0 && mantissa == 0) return sign ? -0.0 : 0.0;
        if (extExp == 0x7FFF)
        {
            bool isInf = (mantissa & 0x7FFFFFFFFFFFFFFFUL) == 0;
            if (isInf) return sign ? double.NegativeInfinity : double.PositiveInfinity;
            return double.NaN;
        }

        int dExp = extExp - 16383 + 1023;
        ulong frac63 = mantissa & 0x7FFFFFFFFFFFFFFFUL; // drop the explicit integer bit
        long dMantissa = (long)(frac63 >> 11); // 63 -> 52 bits

        if (dExp <= 0) return sign ? -0.0 : 0.0; // underflow below double's range
        if (dExp >= 0x7FF) return sign ? double.NegativeInfinity : double.PositiveInfinity; // overflow

        long bits = ((long)(sign ? 1 : 0) << 63) | ((long)dExp << 52) | dMantissa;
        return BitConverter.Int64BitsToDouble(bits);
    }

    private void WriteExtended80(RmOperand op, double value)
    {
        int addr = OperandAddress(op);
        long bits = BitConverter.DoubleToInt64Bits(value);
        bool sign = bits < 0;
        int exp = (int)((bits >> 52) & 0x7FF);
        long mantissa = bits & 0xFFFFFFFFFFFFFL;

        ushort extExp;
        ulong extMantissa;
        if (exp == 0 && mantissa == 0)
        {
            extExp = 0;
            extMantissa = 0;
        }
        else if (exp == 0x7FF)
        {
            extExp = 0x7FFF;
            extMantissa = mantissa == 0 ? 0x8000000000000000UL : (0xC000000000000000UL | ((ulong)mantissa << 11));
        }
        else
        {
            extExp = (ushort)(exp - 1023 + 16383);
            extMantissa = 0x8000000000000000UL | ((ulong)mantissa << 11);
        }

        ushort sigExp = (ushort)((sign ? 0x8000 : 0) | (extExp & 0x7FFF));
        for (int i = 0; i < 8; i++) _bus.Write((uint)(addr + i), (byte)(extMantissa >> (8 * i)));
        _bus.Write((uint)(addr + 8), (byte)sigExp);
        _bus.Write((uint)(addr + 9), (byte)(sigExp >> 8));
    }

    private double ReadMemInt16(RmOperand op)
    {
        int addr = OperandAddress(op);
        short v = (short)(_bus.Read((uint)(addr)) | (_bus.Read((uint)(addr + 1)) << 8));
        return v;
    }

    private void WriteMemInt16(RmOperand op, double value)
    {
        int addr = OperandAddress(op);
        short v = (short)Math.Round(value, MidpointRounding.ToEven);
        _bus.Write((uint)(addr), (byte)v);
        _bus.Write((uint)(addr + 1), (byte)(v >> 8));
    }

    private double ReadMemInt32(RmOperand op)
    {
        int addr = OperandAddress(op);
        int v = _bus.Read((uint)(addr)) | (_bus.Read((uint)(addr + 1)) << 8) | (_bus.Read((uint)(addr + 2)) << 16) | (_bus.Read((uint)(addr + 3)) << 24);
        return v;
    }

    private double ReadMemInt64(RmOperand op)
    {
        int addr = OperandAddress(op);
        long v = 0;
        for (int i = 0; i < 8; i++) v |= (long)_bus.Read((uint)(addr + i)) << (8 * i);
        return v;
    }

    private bool StoreInteger(RmOperand op, double value, int bytes)
    {
        double limit = Math.ScaleB(1.0, bytes * 8 - 1);
        double rounded = _state.RoundingControl switch
        {
            1 => Math.Floor(value),
            2 => Math.Ceiling(value),
            3 => Math.Truncate(value),
            _ => Math.Round(value, MidpointRounding.ToEven)
        };
        ulong bits;
        if (!double.IsFinite(rounded) || rounded < -limit || rounded >= limit)
        {
            RaiseInvalid();
            if (!_state.InvalidMask) return false;
            bits = 1UL << (bytes * 8 - 1); // integer indefinite
        }
        else
        {
            if (rounded != value) RaisePrecision();
            bits = unchecked((ulong)(long)rounded);
        }
        int addr = OperandAddress(op);
        for (int i = 0; i < bytes; i++) _bus.Write((uint)(addr + i), (byte)(bits >> (8 * i)));
        return true;
    }

    /// <summary>80-bit packed BCD: sign at bit 79 (top bit of the last byte), 18 decimal digits
    /// packed 2-per-byte (4 bits each) in the low 9 bytes, little-endian byte order.</summary>
    private double ReadMemBcd(RmOperand op)
    {
        int addr = OperandAddress(op);
        double value = 0;
        for (int i = 8; i >= 0; i--)
        {
            byte b = _bus.Read((uint)(addr + i));
            int hi = (b >> 4) & 0xF;
            int lo = b & 0xF;
            value = value * 10 + hi;
            value = value * 10 + lo;
        }

        bool negative = (_bus.Read((uint)(addr + 9)) & 0x80) != 0;
        return negative ? -value : value;
    }

    private void WriteMemBcd(RmOperand op, double value)
    {
        int addr = OperandAddress(op);
        bool negative = value < 0;
        long digits = (long)Math.Round(Math.Abs(value), MidpointRounding.ToEven);

        for (int i = 0; i < 9; i++)
        {
            int lo = (int)(digits % 10); digits /= 10;
            int hi = (int)(digits % 10); digits /= 10;
            _bus.Write((uint)(addr + i), (byte)((hi << 4) | lo));
        }

        _bus.Write((uint)(addr + 9), (byte)(negative ? 0x80 : 0));
    }

    // --- register stack access ---

    private int PhysIndex(int r) => (_state.Top + r) & 7;

    private double GetSt(int r) => _state.Stack[PhysIndex(r)];

    private void SetSt(int r, double value)
    {
        int idx = PhysIndex(r);
        _state.Stack[idx] = value;
        _state.SlotOccupied[idx] = true;
    }

    private void Push(double value)
    {
        int newTop = (_state.Top - 1) & 7;
        if (_state.SlotOccupied[newTop])
        {
            RaiseInvalid(); // stack overflow — see docs/intel-8087/04-exceptions-quirks.md
        }

        _state.Top = newTop;
        _state.Stack[newTop] = value;
        _state.SlotOccupied[newTop] = true;
    }

    private double Pop()
    {
        int idx = _state.Top;
        if (!_state.SlotOccupied[idx])
        {
            RaiseInvalid(); // stack underflow
            return double.NaN;
        }

        double v = _state.Stack[idx];
        _state.SlotOccupied[idx] = false;
        _state.Top = (idx + 1) & 7;
        return v;
    }

    private void FreeSt(int r) => _state.SlotOccupied[PhysIndex(r)] = false;

    // --- exception flags and external interrupt request ---

    /// <summary>Wyjątek odmaskowany zgłasza żądanie do płyty głównej.</summary>
    public event Action? UnmaskedErrorRaised;

    public bool InterruptRequested => _state.ErrorSummary && (!HasInterruptMask || !_state.InterruptMask);

    public void OnWait()
    {
        // Intel 8087 numeric supplement, interrupt response: WAIT overrides IEM.
        if (HasInterruptMask && _state.InterruptMask && _state.ErrorSummary)
            UnmaskedErrorRaised?.Invoke();
    }

    private void SignalError()
    {
        if (_state.ErrorSummary) return;
        _state.ErrorSummary = true;
        if (HasInterruptMask) _state.Busy = true;
        if (InterruptRequested) UnmaskedErrorRaised?.Invoke();
    }

    private void LoadControlWord(ushort value)
    {
        var wasRequested = InterruptRequested;
        _state.ControlWord = HasInterruptMask ? value : (ushort)(value & ~0x0080);
        RefreshExceptionRequest(wasRequested);
    }

    private void RefreshExceptionRequest(bool wasRequested)
    {
        if ((_state.StatusWord & ~_state.ControlWord & 0x003F) != 0)
        {
            _state.ErrorSummary = true;
            if (HasInterruptMask) _state.Busy = true;
        }
        if (!wasRequested && InterruptRequested) UnmaskedErrorRaised?.Invoke();
    }

    protected void RaiseInvalid()
    {
        _state.InvalidError = true;
        if (!_state.InvalidMask) SignalError();
    }

    private void RaiseZeroDivide()
    {
        _state.ZeroDivideError = true;
        if (!_state.ZeroDivideMask) SignalError();
    }

    private void RaiseDenormal()
    {
        _state.DenormalError = true;
        if (!_state.DenormalMask) SignalError();
    }

    private void RaisePrecision()
    {
        _state.PrecisionError = true;
        if (!_state.PrecisionMask) SignalError();
    }

    private double RoundIntegral(double value)
    {
        double rounded = _state.RoundingControl switch
        {
            1 => Math.Floor(value),
            2 => Math.Ceiling(value),
            3 => Math.Truncate(value),
            _ => Math.Round(value, MidpointRounding.ToEven)
        };
        if (double.IsFinite(value) && rounded != value) RaisePrecision();
        return rounded;
    }

    // --- top-level dispatch ---

    private void ExecuteMemoryForm(int y, int x, RmOperand op)
    {
        switch (y)
        {
            case 0: ArithMemReal32(x, op); return; // D8
            case 1: DataMemReal32OrEnv(x, op); return; // D9
            case 2: ArithMemInt32(x, op); return; // DA
            case 3: DataMemInt32OrExt80(x, op); return; // DB
            case 4: ArithMemReal64(x, op); return; // DC
            case 5: DataMemReal64OrEnv(x, op); return; // DD
            case 6: ArithMemInt16(x, op); return; // DE
            case 7: DataMemInt16OrPacked(x, op); return; // DF
        }
    }

    private void ExecuteRegisterForm(int y, byte fullModRm, int x, int r)
    {
        switch (y)
        {
            case 0: ArithRegSt0Dest(x, r); return; // D8
            case 1: DataOrMiscD9(fullModRm, x, r); return; // D9
            case 3: if (x == 4) MiscBiu(fullModRm); else throw Undefined(0xDB, fullModRm); return; // DB misc5
            case 4: ArithRegStDest(x, r); return; // DC
            case 5: DataOrFreeDD(x, r); return; // DD
            case 6: ArithRegPop(fullModRm, x, r); return; // DE
            case 7: if (x == 4 && r == 0) { _host.AX = _state.StatusWord; return; } throw Undefined(0xDF, fullModRm); // DF — only FSTSW AX is live, BIU-hardwired (see 06-opcode-table.md)
            default: throw Undefined(0xD8 + y, fullModRm);
        }
    }

    private static NotSupportedException Undefined(int firstByte, byte modrm) =>
        new($"8087 opcode 0x{firstByte:X2} 0x{modrm:X2} is undefined on real 8087 hardware");

    // --- D8: arithmetic, m32real memory form ---

    private void ArithMemReal32(int x, RmOperand op)
    {
        double mem = ReadMem32Real(op, out bool blocked);
        if (blocked) return;
        switch (x)
        {
            case 0: SetSt(0, Add(GetSt(0), mem)); return; // FADD
            case 1: SetSt(0, Multiply(GetSt(0), mem)); return; // FMUL
            case 2: Compare(GetSt(0), mem); return; // FCOM
            case 3: Compare(GetSt(0), mem); Pop(); return; // FCOMP
            case 4: SetSt(0, Subtract(GetSt(0), mem)); return; // FSUB
            case 5: SetSt(0, Subtract(mem, GetSt(0))); return; // FSUBR
            case 6: SetSt(0, Divide(GetSt(0), mem)); return; // FDIV
            case 7: SetSt(0, Divide(mem, GetSt(0))); return; // FDIVR
        }
    }

    // --- D9: FLD/FST/FSTP m32real + FLDENV/FLDCW/FSTENV/FSTCW ---

    private void DataMemReal32OrEnv(int x, RmOperand op)
    {
        switch (x)
        {
            case 0: Push(ReadMem32Real(op, out _)); return; // FLD pushes even an unmasked denormal
            case 2: WriteMem32Real(op, GetSt(0)); return; // FST
            case 3: if (WriteMem32Real(op, GetSt(0))) Pop(); return; // FSTP
            case 4: LoadEnvironment(op); return; // FLDENV
            case 5: LoadControlWord((ushort)ReadMemInt16(op)); return; // FLDCW
            // ponytail: D9 /6 to FNSTENV; FSTENV (9B + D9 /6) dodatkowo maskuje wyjątki w CW – WAIT nie przekazuje tego do FPU
            case 6: StoreEnvironment(op); return; // FNSTENV
            case 7: WriteMemInt16(op, _state.ControlWord); return; // FSTCW
        }
    }

    // --- DA: arithmetic, m32int memory form ---

    private void ArithMemInt32(int x, RmOperand op)
    {
        double mem = ReadMemInt32(op);
        switch (x)
        {
            case 0: SetSt(0, Add(GetSt(0), mem)); return; // FIADD
            case 1: SetSt(0, Multiply(GetSt(0), mem)); return; // FIMUL
            case 2: Compare(GetSt(0), mem); return; // FICOM
            case 3: Compare(GetSt(0), mem); Pop(); return; // FICOMP
            case 4: SetSt(0, Subtract(GetSt(0), mem)); return; // FISUB
            case 5: SetSt(0, Subtract(mem, GetSt(0))); return; // FISUBR
            case 6: SetSt(0, Divide(GetSt(0), mem)); return; // FIDIV
            case 7: SetSt(0, Divide(mem, GetSt(0))); return; // FIDIVR
        }
    }

    // --- DB: FILD/FIST/FISTP m32int + FLD/FSTP m80real ---

    private void DataMemInt32OrExt80(int x, RmOperand op)
    {
        switch (x)
        {
            case 0: Push(ReadMemInt32(op)); return; // FILD
            case 2: StoreInteger(op, GetSt(0), 4); return; // FIST
            case 3: if (StoreInteger(op, GetSt(0), 4)) Pop(); return; // FISTP
            case 5: Push(ReadExtended80(op)); return; // FLD m80
            case 7: WriteExtended80(op, GetSt(0)); Pop(); return; // FSTP m80
            default: throw Undefined(0xDB, (byte)((x << 3) | 0)); // x=1,4,6 undefined on 8087
        }
    }

    // --- DC: arithmetic, m64real memory form ---

    private void ArithMemReal64(int x, RmOperand op)
    {
        double mem = ReadMem64Real(op, out bool blocked);
        if (blocked) return;
        switch (x)
        {
            case 0: SetSt(0, Add(GetSt(0), mem)); return; // FADD
            case 1: SetSt(0, Multiply(GetSt(0), mem)); return; // FMUL
            case 2: Compare(GetSt(0), mem); return; // FCOM
            case 3: Compare(GetSt(0), mem); Pop(); return; // FCOMP
            case 4: SetSt(0, Subtract(GetSt(0), mem)); return; // FSUB
            case 5: SetSt(0, Subtract(mem, GetSt(0))); return; // FSUBR
            case 6: SetSt(0, Divide(GetSt(0), mem)); return; // FDIV
            case 7: SetSt(0, Divide(mem, GetSt(0))); return; // FDIVR
        }
    }

    // --- DD: FLD/FST/FSTP m64real + FRSTOR/FSAVE/FSTSW ---

    private void DataMemReal64OrEnv(int x, RmOperand op)
    {
        switch (x)
        {
            case 0: Push(ReadMem64Real(op, out _)); return; // FLD
            case 2: WriteMem64Real(op, GetSt(0)); return; // FST
            case 3: WriteMem64Real(op, GetSt(0)); Pop(); return; // FSTP
            case 4: RestoreState(op); return; // FRSTOR
            case 6: SaveState(op); _state.Reset(); return; // FNSAVE (potem jak FINIT)
            case 7: WriteMemInt16(op, _state.StatusWord); return; // FSTSW m16
        }
    }

    // --- DE: arithmetic, m16int memory form ---

    private void ArithMemInt16(int x, RmOperand op)
    {
        double mem = ReadMemInt16(op);
        switch (x)
        {
            case 0: SetSt(0, Add(GetSt(0), mem)); return; // FIADD
            case 1: SetSt(0, Multiply(GetSt(0), mem)); return; // FIMUL
            case 2: Compare(GetSt(0), mem); return; // FICOM
            case 3: Compare(GetSt(0), mem); Pop(); return; // FICOMP
            case 4: SetSt(0, Subtract(GetSt(0), mem)); return; // FISUB
            case 5: SetSt(0, Subtract(mem, GetSt(0))); return; // FISUBR
            case 6: SetSt(0, Divide(GetSt(0), mem)); return; // FIDIV
            case 7: SetSt(0, Divide(mem, GetSt(0))); return; // FIDIVR
        }
    }

    // --- DF: FILD/FIST/FISTP m16int + FBLD/FBSTP + FILD/FISTP m64int ---

    private void DataMemInt16OrPacked(int x, RmOperand op)
    {
        switch (x)
        {
            case 0: Push(ReadMemInt16(op)); return; // FILD m16
            case 2: StoreInteger(op, GetSt(0), 2); return; // FIST
            case 3: if (StoreInteger(op, GetSt(0), 2)) Pop(); return; // FISTP
            case 4: Push(ReadMemBcd(op)); return; // FBLD
            case 5: Push(ReadMemInt64(op)); return; // FILD m64
            case 6: WriteMemBcd(op, GetSt(0)); Pop(); return; // FBSTP
            case 7: if (StoreInteger(op, GetSt(0), 8)) Pop(); return; // FISTP m64
            default: throw Undefined(0xDF, (byte)((x << 3) | 0)); // x=1 undefined on 8087
        }
    }

    // --- D8 register form: st0 <- st0 op st(r) ---

    private void ArithRegSt0Dest(int x, int r)
    {
        switch (x)
        {
            case 0: SetSt(0, Add(GetSt(0), GetSt(r))); return; // FADD st0,st(r)
            case 1: SetSt(0, Multiply(GetSt(0), GetSt(r))); return; // FMUL st0,st(r)
            case 2: Compare(GetSt(0), GetSt(r)); return; // FCOM st(r)
            case 3: Compare(GetSt(0), GetSt(r)); Pop(); return; // FCOMP st(r)
            case 4: SetSt(0, Subtract(GetSt(0), GetSt(r))); return; // FSUB st0,st(r)
            case 5: SetSt(0, Subtract(GetSt(r), GetSt(0))); return; // FSUBR st0,st(r)
            case 6: SetSt(0, Divide(GetSt(0), GetSt(r))); return; // FDIV st0,st(r)
            case 7: SetSt(0, Divide(GetSt(r), GetSt(0))); return; // FDIVR st0,st(r)
        }
    }

    // --- DC register form: st(r) <- st(r) op st0 ---

    private void ArithRegStDest(int x, int r)
    {
        switch (x)
        {
            case 0: SetSt(r, Add(GetSt(r), GetSt(0))); return; // FADD st(r),st0
            case 1: SetSt(r, Multiply(GetSt(r), GetSt(0))); return; // FMUL st(r),st0
            case 4: SetSt(r, Subtract(GetSt(0), GetSt(r))); return; // FSUBR st(r),st0
            case 5: SetSt(r, Subtract(GetSt(r), GetSt(0))); return; // FSUB st(r),st0
            case 6: SetSt(r, Divide(GetSt(0), GetSt(r))); return; // FDIVR st(r),st0
            case 7: SetSt(r, Divide(GetSt(r), GetSt(0))); return; // FDIV st(r),st0
            default: throw Undefined(0xDC, (byte)(0xC0 | (x << 3) | r)); // x=2,3 undefined
        }
    }

    // --- DE register form: st(r) <- st(r) op st0 then pop (P forms), or FCOMPP ---

    private void ArithRegPop(byte fullModRm, int x, int r)
    {
        switch (x)
        {
            case 0: SetSt(r, Add(GetSt(r), GetSt(0))); Pop(); return; // FADDP
            case 1: SetSt(r, Multiply(GetSt(r), GetSt(0))); Pop(); return; // FMULP
            case 3:
                if (r == 1) { Compare(GetSt(0), GetSt(1)); Pop(); Pop(); return; } // FCOMPP — only DE D9
                throw Undefined(0xDE, fullModRm);
            case 4: SetSt(r, Subtract(GetSt(0), GetSt(r))); Pop(); return; // FSUBRP
            case 5: SetSt(r, Subtract(GetSt(r), GetSt(0))); Pop(); return; // FSUBP
            case 6: SetSt(r, Divide(GetSt(0), GetSt(r))); Pop(); return; // FDIVRP
            case 7: SetSt(r, Divide(GetSt(r), GetSt(0))); Pop(); return; // FDIVP
            default: throw Undefined(0xDE, fullModRm); // x=2 undefined
        }
    }

    // --- D9 register form: FLD/FXCH/FNOP + misc1-4 ---

    private void DataOrMiscD9(byte fullModRm, int x, int r)
    {
        switch (x)
        {
            case 0: Push(GetSt(r)); return; // FLD st(r)
            case 1: Fxch(r); return; // FXCH st(r)
            case 2:
                if (r == 0) return; // FNOP
                throw Undefined(0xD9, fullModRm);
            case 4: Misc1(fullModRm); return;
            case 5: Misc2(fullModRm); return;
            case 6: Misc3(fullModRm); return;
            case 7: Misc4(fullModRm); return;
            default: throw Undefined(0xD9, fullModRm); // x=3 undefined
        }
    }

    private void Fxch(int r)
    {
        (double a, double b) = (GetSt(0), GetSt(r));
        SetSt(0, b);
        SetSt(r, a);
    }

    private void Misc1(byte modrm)
    {
        switch (modrm)
        {
            case 0xE0: SetSt(0, -GetSt(0)); return; // FCHS
            case 0xE1: SetSt(0, Math.Abs(GetSt(0))); return; // FABS
            case 0xE4: Compare(GetSt(0), 0.0); return; // FTST
            case 0xE5: Fxam(); return; // FXAM
            default: throw Undefined(0xD9, modrm);
        }
    }

    private void Misc2(byte modrm)
    {
        switch (modrm)
        {
            case 0xE8: Push(1.0); return; // FLD1
            case 0xE9: Push(Math.Log2(10)); return; // FLDL2T
            case 0xEA: Push(Math.Log2(Math.E)); return; // FLDL2E
            case 0xEB: Push(Math.PI); return; // FLDPI
            case 0xEC: Push(Math.Log10(2)); return; // FLDLG2
            case 0xED: Push(Math.Log(2)); return; // FLDLN2
            case 0xEE: Push(0.0); return; // FLDZ
            default: throw Undefined(0xD9, modrm);
        }
    }

    private void Misc3(byte modrm)
    {
        switch (modrm)
        {
            case 0xF0: SetSt(0, Math.Pow(2, GetSt(0)) - 1); return; // F2XM1
            case 0xF1: SetSt(1, GetSt(1) * Math.Log2(GetSt(0))); Pop(); return; // FYL2X
            case 0xF2: SetSt(0, Math.Tan(GetSt(0))); Push(1.0); return; // FPTAN
            case 0xF3: SetSt(1, Math.Atan2(GetSt(1), GetSt(0))); Pop(); return; // FPATAN
            case 0xF4: // FXTRACT: st0 -> exponent, mantissa (pushed as a pair)
            {
                double v = GetSt(0);
                if (v == 0) { SetSt(0, double.NegativeInfinity); Push(0.0); return; }
                int exp = Math.ILogB(v);
                double mantissa = v / Math.Pow(2, exp);
                SetSt(0, exp);
                Push(mantissa);
                return;
            }

            case 0xF6: _state.Top = (_state.Top + 1) & 7; return; // FDECSTP
            case 0xF7: _state.Top = (_state.Top - 1) & 7; return; // FINCSTP
            default: throw Undefined(0xD9, modrm); // F5 (FPREM1) is 80387+, not 8087
        }
    }

    private void Misc4(byte modrm)
    {
        switch (modrm)
        {
            case 0xF8: Fprem(); return; // FPREM
            case 0xF9: SetSt(1, GetSt(1) * Math.Log2(GetSt(0) + 1)); Pop(); return; // FYL2XP1
            case 0xFA: SetSt(0, Sqrt(GetSt(0))); return; // FSQRT
            case 0xFC: SetSt(0, RoundIntegral(GetSt(0))); return; // FRNDINT
            case 0xFD: SetSt(0, GetSt(0) * Math.Pow(2, Math.Truncate(GetSt(1)))); return; // FSCALE
            default: throw Undefined(0xD9, modrm); // FB/FE/FF are 80387+ FSINCOS/FSIN/FCOS, not 8087
        }
    }

    /// <summary>
    /// FPREM: reszta z dzielenia z obcięciem ilorazu (jak fmod). Pełna redukcja w jednym kroku, więc C2 = 0 (redukcja zakończona;
    /// programy w pętli czekają właśnie na C2 = 0, np. sin/cos Borlanda), a trzy najmłodsze bity ilorazu trafiają do C0 (Q2), C3 (Q1) i C1 (Q0).
    /// Dzielnik 0 albo nieskończone/NaN dzielne to wyjątek nieprawidłowej operacji.
    /// </summary>
    private void Fprem()
    {
        double dividend = GetSt(0), divisor = GetSt(1);
        _state.C2 = false;
        if (double.IsNaN(dividend) || double.IsNaN(divisor) || double.IsInfinity(dividend) || divisor == 0)
        {
            RaiseInvalid();
            SetSt(0, double.NaN);
            return;
        }
        var quotient = (long)(Math.Truncate(Math.Abs(dividend / divisor)) % 8.0);
        SetSt(0, dividend % divisor);
        _state.C0 = (quotient & 4) != 0;
        _state.C3 = (quotient & 2) != 0;
        _state.C1 = (quotient & 1) != 0;
    }

    // --- DB register form: misc5 (BIU-hardwired: FENI/FDISI/FCLEX/FINIT) ---

    private void MiscBiu(byte modrm)
    {
        switch (modrm)
        {
            case 0xE0: // FENI, 8087 only
                if (HasInterruptMask && _state.InterruptMask)
                {
                    _state.InterruptMask = false;
                    if (InterruptRequested) UnmaskedErrorRaised?.Invoke();
                }
                return;
            case 0xE1: if (HasInterruptMask) _state.InterruptMask = true; return; // FDISI
            case 0xE2: // FCLEX
                _state.PrecisionError = _state.UnderflowError = _state.OverflowError = false;
                _state.ZeroDivideError = _state.DenormalError = _state.InvalidError = false;
                _state.Busy = false;
                _state.ErrorSummary = false;
                return;
            case 0xE3: _state.Reset(); return; // FINIT
            case 0xE4: SetProtectedEnvironment(); return; // FSETPM — tylko 287 (na 8087 niezdefiniowany)
            default: throw Undefined(0xDB, modrm); // E5-E7 undefined
        }
    }

    // --- DD register form: FFREE/FST/FSTP (register-to-register) ---

    private void DataOrFreeDD(int x, int r)
    {
        switch (x)
        {
            case 0: FreeSt(r); return; // FFREE st(r)
            case 2: SetSt(r, GetSt(0)); return; // FST st(r)
            case 3: SetSt(r, GetSt(0)); Pop(); return; // FSTP st(r)
            default: throw Undefined(0xDD, (byte)(0xC0 | (x << 3) | r)); // x=1,4-7 undefined
        }
    }

    // --- FSTENV/FLDENV/FSAVE/FRSTOR: środowisko (14 B) i pełny stan (94 B = środowisko + ST(0)..ST(7) po 10 B) ---
    // Format rzeczywisty (8087 i 287): słowo 3 = IP, słowo 4 = bity 19–16 adresu rozkazu w bitach 15–12 + kod 11-bitowy,
    // słowo 5 = offset operandu, słowo 6 = bity 19–16 operandu w bitach 15–12.
    // Format chroniony (tylko 287 po FSETPM): słowo 3 = IP offset, 4 = IP selektor, 5 = offset operandu, 6 = selektor operandu.

    /// <summary>Tryb środowiska: false = rzeczywisty. Ustawia go wyłącznie FSETPM w <see cref="Fpu80287"/>.</summary>
    protected virtual bool ProtectedEnvironment => false;

    /// <summary>FSETPM (DB E4): na 8087 nie istnieje.</summary>
    protected virtual void SetProtectedEnvironment() => throw Undefined(0xDB, 0xE4);

    private static bool IsEnvironmentOp(int y, int x, int mod) =>
        mod != 3 && ((y == 1 || y == 5) && (x == 4 || x == 6));

    private static int RealAddress(ushort segment, ushort offset) => ((segment << 4) + offset) & 0xFFFFF;

    private byte ReadByteAt(RmOperand op, int k) => _bus.Read((uint)_host.LinearAddress(op.Segment, unchecked(op.Offset32 + (uint)k)));
    private void WriteByteAt(RmOperand op, int k, byte value) => _bus.Write((uint)_host.LinearAddress(op.Segment, unchecked(op.Offset32 + (uint)k)), value);
    private ushort ReadWordAt(RmOperand op, int k) => (ushort)(ReadByteAt(op, k) | (ReadByteAt(op, k + 1) << 8));

    private void WriteWordAt(RmOperand op, int k, ushort value)
    {
        WriteByteAt(op, k, (byte)value);
        WriteByteAt(op, k + 1, (byte)(value >> 8));
    }

    private ushort TagWord()
    {
        var tags = 0;
        for (var i = 0; i < 8; i++) tags |= Tag(i) << (2 * i);
        return (ushort)tags;
    }

    // 00 poprawna, 01 zero, 10 specjalna (NaN/nieskończoność/denormal), 11 pusta
    private int Tag(int physical)
    {
        if (!_state.SlotOccupied[physical]) return 3;
        var v = _state.Stack[physical];
        if (v == 0) return 1;
        return double.IsNaN(v) || double.IsInfinity(v) || double.IsSubnormal(v) ? 2 : 0;
    }

    private void LoadTagWord(ushort tags)
    {
        for (var i = 0; i < 8; i++) _state.SlotOccupied[i] = ((tags >> (2 * i)) & 3) != 3;
    }

    private void StoreEnvironment(RmOperand op)
    {
        WriteWordAt(op, 0, _state.ControlWord);
        WriteWordAt(op, 2, _state.StatusWord);
        WriteWordAt(op, 4, TagWord());
        if (ProtectedEnvironment)
        {
            WriteWordAt(op, 6, (ushort)_state.IpOffset);
            WriteWordAt(op, 8, _state.IpSelector);
            WriteWordAt(op, 10, (ushort)_state.DataOffset);
            WriteWordAt(op, 12, _state.DataSelector);
            return;
        }

        var ip = RealAddress(_state.IpSelector, (ushort)_state.IpOffset);
        var data = RealAddress(_state.DataSelector, (ushort)_state.DataOffset);
        WriteWordAt(op, 6, (ushort)ip);
        WriteWordAt(op, 8, (ushort)(((ip >> 16) << 12) | (_state.Opcode & 0x7FF)));
        WriteWordAt(op, 10, (ushort)data);
        WriteWordAt(op, 12, (ushort)((data >> 16) << 12));
    }

    private void LoadEnvironment(RmOperand op)
    {
        var wasRequested = InterruptRequested;
        var control = ReadWordAt(op, 0);
        _state.ControlWord = HasInterruptMask ? control : (ushort)(control & ~0x0080);
        _state.StatusWord = ReadWordAt(op, 2);
        RefreshExceptionRequest(wasRequested);
        LoadTagWord(ReadWordAt(op, 4));
        if (ProtectedEnvironment)
        {
            _state.IpOffset = ReadWordAt(op, 6);
            _state.IpSelector = ReadWordAt(op, 8);
            _state.DataOffset = ReadWordAt(op, 10);
            _state.DataSelector = ReadWordAt(op, 12);
            _state.Opcode = 0; // 287 w trybie chronionym nie zapisuje kodu rozkazu
            return;
        }

        var ip = ((ReadWordAt(op, 8) >> 12) << 16) | ReadWordAt(op, 6);
        var data = ((ReadWordAt(op, 12) >> 12) << 16) | ReadWordAt(op, 10);
        // adres liniowy zapisany jako selektor/offset: seg<<4 + off == adres (off 0–15)
        _state.IpSelector = (ushort)(ip >> 4);
        _state.IpOffset = (ushort)(ip & 0xF);
        _state.DataSelector = (ushort)(data >> 4);
        _state.DataOffset = (ushort)(data & 0xF);
        _state.Opcode = (ushort)(ReadWordAt(op, 8) & 0x7FF);
    }

    private void SaveState(RmOperand op)
    {
        StoreEnvironment(op);
        for (var i = 0; i < 8; i++) WriteExtended80(new RmOperand(op.Segment, unchecked(op.Offset32 + (uint)(14 + 10 * i))), GetSt(i));
    }

    private void RestoreState(RmOperand op)
    {
        LoadEnvironment(op);
        for (var i = 0; i < 8; i++) _state.Stack[PhysIndex(i)] = ReadExtended80(new RmOperand(op.Segment, unchecked(op.Offset32 + (uint)(14 + 10 * i))));
    }

    // --- shared: compare, condition codes, FXAM, division-by-zero handling ---

    /// <summary>80387 ignoruje bit IC i zawsze działa afinicznie (tak Landmark odróżnia 387 od 287).</summary>
    protected virtual bool ProjectiveInfinity => true;

    private void Compare(double a, double b)
    {
        bool projective = ProjectiveInfinity && !_state.InfinityControl;
        if (double.IsNaN(a) || double.IsNaN(b) || (projective && double.IsInfinity(a) != double.IsInfinity(b)))
        {
            _state.C3 = true; _state.C2 = true; _state.C0 = true;
            RaiseInvalid();
            return;
        }

        // Tryb projektywny (IC=0 w CW, np. po FINIT: 037Fh): +inf i -inf to ten sam punkt, więc porównują się jako równe.
        // Tryb afiniczny (IC=1, albo zawsze na 387) porządkuje -inf < +inf.
        if (projective && double.IsInfinity(a) && double.IsInfinity(b)) { _state.C3 = true; _state.C2 = false; _state.C0 = false; return; }

        if (a > b) { _state.C3 = false; _state.C2 = false; _state.C0 = false; }
        else if (a < b) { _state.C3 = false; _state.C2 = false; _state.C0 = true; }
        else { _state.C3 = true; _state.C2 = false; _state.C0 = false; }
    }

    private void Fxam()
    {
        double v = GetSt(0);
        bool empty = !_state.SlotOccupied[_state.Top];
        bool negative = double.IsNegative(v);
        _state.C1 = negative;

        if (empty) { _state.C3 = true; _state.C2 = false; _state.C0 = true; } // empty
        else if (double.IsNaN(v)) { _state.C3 = false; _state.C2 = false; _state.C0 = true; } // NaN
        else if (double.IsInfinity(v)) { _state.C3 = false; _state.C2 = true; _state.C0 = true; } // infinity
        else if (v == 0) { _state.C3 = true; _state.C2 = false; _state.C0 = false; } // zero
        else { _state.C3 = false; _state.C2 = true; _state.C0 = false; } // normalized (denormals not distinguished — double never represents an 80-bit denormal boundary exactly)
    }

    private double Sqrt(double v)
    {
        if (v < 0 || (double.IsInfinity(v) && ProjectiveInfinity && !_state.InfinityControl))
        {
            RaiseInvalid();
            return double.NaN;
        }
        return Math.Sqrt(v);
    }

    private double Add(double a, double b) => SumOrDifference(a, b, subtract: false);

    private double Subtract(double a, double b) => SumOrDifference(a, b, subtract: true);

    private double SumOrDifference(double a, double b, bool subtract)
    {
        var result = subtract ? a - b : a + b;
        if (double.IsInfinity(a) && double.IsInfinity(b)
            && ((ProjectiveInfinity && !_state.InfinityControl) || double.IsNaN(result)))
        {
            RaiseInvalid();
            return double.NaN;
        }
        return result;
    }

    private double Multiply(double a, double b)
    {
        if ((double.IsInfinity(a) && b == 0) || (double.IsInfinity(b) && a == 0))
        {
            RaiseInvalid();
            return double.NaN;
        }
        return a * b;
    }

    private double Divide(double a, double b)
    {
        if ((a == 0 && b == 0) || (double.IsInfinity(a) && double.IsInfinity(b)))
        {
            RaiseInvalid();
            return double.NaN;
        }
        if (b == 0 && double.IsFinite(a))
        {
            RaiseZeroDivide();
        }

        return a / b; // IEEE double division already gives +-inf / NaN for the 0-divisor cases
    }
}
