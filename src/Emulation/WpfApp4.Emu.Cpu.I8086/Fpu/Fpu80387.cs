using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I8086.Fpu;

/// <summary>
/// Intel 80387 additions on the shared 8087 execution core. The stack remains represented by
/// <see cref="Fpu8087State"/>; transcendental operations use the host double-precision Math library.
/// Instruction timing is approximate and uses representative 80387 costs.
/// </summary>
public sealed class Fpu80387 : Fpu8087, ICoprocessor8087
{
    private const double TrigLimit = 9_223_372_036_854_775_808.0; // 2^63, the 387 range-reduction limit
    private readonly Fpu8087State _state;
    private readonly IBus _bus;
    private readonly ICoprocessorHost _host;
    private int _busyCycles;
    private bool _skipNextElapse;

    public Fpu80387(Fpu8087State state, IBus bus, ICoprocessorHost host) : base(state, bus, host)
    {
        _state = state;
        _bus = bus;
        _host = host;
    }

    public override void Reset()
    {
        base.Reset();
        _busyCycles = 0;
        _skipNextElapse = false;
    }

    protected override bool ProjectiveInfinity => false;
    protected override bool HasInterruptMask => false;

    public Fpu80387Snapshot Capture80387Snapshot() => new(CaptureSnapshot(), _busyCycles, _skipNextElapse);

    public static void Validate80387Snapshot(Fpu80387Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Core is null || snapshot.BusyCycles is < 0 or > 1_000)
            throw new InvalidDataException("Stan koprocesora 80387 ma nieprawidłowy rdzeń lub czas.");
        ValidateSnapshot(snapshot.Core);
    }

    public void Restore80387Snapshot(Fpu80387Snapshot snapshot)
    {
        Validate80387Snapshot(snapshot);
        RestoreSnapshot(snapshot.Core);
        _busyCycles = snapshot.BusyCycles;
        _skipNextElapse = snapshot.SkipNextElapse;
    }

    public new bool Busy => _busyCycles > 0;

    public new int DrainBusyCycles()
    {
        var remaining = _busyCycles;
        _busyCycles = 0;
        return remaining;
    }

    public new void Elapse(int cycles)
    {
        if (_skipNextElapse) { _skipNextElapse = false; return; }
        _busyCycles = Math.Max(0, _busyCycles - cycles);
    }

    public new void Execute(byte esc, byte modrm, RmOperand operand)
    {
        var x = (modrm >> 3) & 7;
        if (operand.IsMemory && _host.OperandSize32 && esc is 0xD9 or 0xDD && x is 4 or 6)
        {
            if (esc == 0xD9)
            {
                if (x == 4) LoadEnvironment32(operand);
                else StoreEnvironment32(operand);
            }
            else if (x == 4) RestoreState32(operand);
            else { SaveState32(operand); _state.Reset(); }
            _busyCycles = Fpu8087Timing.Cycles387(esc, modrm);
            _skipNextElapse = true;
            return;
        }

        var handled = esc switch
        {
            0xD9 when modrm == 0xFE => Trig(Math.Sin),       // FSIN
            0xD9 when modrm == 0xFF => Trig(Math.Cos),       // FCOS
            0xD9 when modrm == 0xFB => SinCos(),             // FSINCOS
            0xD9 when modrm == 0xF5 => Prem1(),               // FPREM1
            0xDD when (modrm & 0xF8) == 0xE0 => Compare(modrm & 7, pop: false), // FUCOM ST(i)
            0xDD when (modrm & 0xF8) == 0xE8 => Compare(modrm & 7, pop: true),  // FUCOMP ST(i)
            0xDA when modrm == 0xE9 => ComparePopTwice(),     // FUCOMPP
            0xDB when modrm == 0xE4 => true,                 // FSETPM is ignored by the 80387
            _ => false
        };

        if (!handled)
        {
            base.Execute(esc, modrm, operand);
            _busyCycles = Fpu8087Timing.Cycles387(esc, modrm);
        }
        else
        {
            _state.IpSelector = _host.CodeSegment;
            _state.IpOffset = _host.InstructionOffset32;
            _state.Opcode = (ushort)(((esc - 0xD8) << 8) | modrm);
            _busyCycles = Fpu8087Timing.Cycles387(esc, modrm);
        }
        _skipNextElapse = true;
    }

    private bool Trig(Func<double, double> function)
    {
        var value = GetSt(0);
        if (double.IsNaN(value))
        {
            RaiseInvalid();
            SetSt(0, double.NaN);
            return true;
        }
        if (double.IsInfinity(value))
        {
            RaiseInvalid();
            SetSt(0, double.NaN);
            _state.C2 = false;
            return true;
        }
        if (Math.Abs(value) >= TrigLimit)
        {
            _state.C2 = true;
            return true;
        }
        SetSt(0, function(value));
        _state.C2 = false;
        _state.C1 = false;
        return true;
    }

    private bool SinCos()
    {
        var value = GetSt(0);
        if (double.IsNaN(value))
        {
            RaiseInvalid();
            SetSt(0, double.NaN);
            return true;
        }
        if (double.IsInfinity(value))
        {
            RaiseInvalid();
            SetSt(0, double.NaN);
            _state.C2 = false;
            return true;
        }
        if (Math.Abs(value) >= TrigLimit)
        {
            _state.C2 = true;
            return true;
        }
        var sine = Math.Sin(value);
        var cosine = Math.Cos(value);
        SetSt(0, cosine);
        Push(sine);
        _state.C2 = false;
        _state.C1 = false;
        return true;
    }

    private bool Prem1()
    {
        var dividend = GetSt(0);
        var divisor = GetSt(1);
        if (double.IsNaN(dividend) || double.IsNaN(divisor) || double.IsInfinity(dividend) || divisor == 0)
        {
            RaiseInvalid();
            SetSt(0, double.NaN);
            _state.C2 = false;
            return true;
        }
        if (double.IsInfinity(divisor))
        {
            _state.C0 = _state.C1 = _state.C3 = _state.C2 = false;
            return true;
        }
        var exponentDifference = Math.ILogB(Math.Abs(dividend)) - Math.ILogB(Math.Abs(divisor));
        if (exponentDifference >= 64)
        {
            var scaledDivisor = Math.ScaleB(divisor, exponentDifference - 31);
            var partialQuotient = Math.Truncate(dividend / scaledDivisor);
            SetSt(0, dividend - partialQuotient * scaledDivisor);
            _state.C2 = true;
            return true;
        }
        var quotient = Math.Round(dividend / divisor, MidpointRounding.ToEven);
        if (!double.IsFinite(quotient))
        {
            _state.C2 = true;
            return true;
        }
        SetSt(0, dividend - quotient * divisor);
        var quotientBits = (int)(quotient % 8) & 7;
        _state.C0 = (quotientBits & 4) != 0;
        _state.C3 = (quotientBits & 2) != 0;
        _state.C1 = (quotientBits & 1) != 0;
        _state.C2 = false;
        return true;
    }

    private bool Compare(int index, bool pop)
    {
        SetCompareFlags(GetSt(0), GetSt(index));
        if (pop) Pop();
        return true;
    }

    private bool ComparePopTwice()
    {
        SetCompareFlags(GetSt(0), GetSt(1));
        Pop();
        Pop();
        return true;
    }

    private void SetCompareFlags(double left, double right)
    {
        _state.C0 = _state.C1 = _state.C2 = _state.C3 = false;
        if (double.IsNaN(left) || double.IsNaN(right))
        {
            _state.C0 = _state.C2 = _state.C3 = true;
        }
        else if (left < right) _state.C0 = true;
        else if (left == right) _state.C3 = true;
    }

    private int PhysicalIndex(int index) => (_state.Top + index) & 7;
    private double GetSt(int index)
    {
        var physical = PhysicalIndex(index);
        if (_state.SlotOccupied[physical]) return _state.Stack[physical];
        RaiseInvalid();
        return double.NaN;
    }

    private void SetSt(int index, double value)
    {
        var physical = PhysicalIndex(index);
        _state.Stack[physical] = value;
        _state.SlotOccupied[physical] = true;
    }

    private void Push(double value)
    {
        var nextTop = (_state.Top - 1) & 7;
        if (_state.SlotOccupied[nextTop])
        {
            RaiseInvalid();
            value = double.NaN;
        }
        _state.Top = nextTop;
        _state.Stack[_state.Top] = value;
        _state.SlotOccupied[_state.Top] = true;
    }

    private void Pop()
    {
        if (!_state.SlotOccupied[_state.Top])
        {
            RaiseInvalid();
            return;
        }
        _state.SlotOccupied[_state.Top] = false;
        _state.Top = (_state.Top + 1) & 7;
    }

    private int Address(RmOperand operand, int offset) =>
        _host.LinearAddress(operand.Segment, unchecked(operand.Offset32 + (uint)offset));

    private byte ReadByte(RmOperand operand, int offset) => _bus.Read((uint)Address(operand, offset));
    private void WriteByte(RmOperand operand, int offset, byte value) => _bus.Write((uint)Address(operand, offset), value);

    private ushort ReadWord(RmOperand operand, int offset) =>
        (ushort)(ReadByte(operand, offset) | ReadByte(operand, offset + 1) << 8);

    private uint ReadDword(RmOperand operand, int offset) =>
        (uint)(ReadWord(operand, offset) | (uint)ReadWord(operand, offset + 2) << 16);

    private void WriteWord(RmOperand operand, int offset, ushort value)
    {
        WriteByte(operand, offset, (byte)value);
        WriteByte(operand, offset + 1, (byte)(value >> 8));
    }

    private void WriteDword(RmOperand operand, int offset, uint value)
    {
        WriteWord(operand, offset, (ushort)value);
        WriteWord(operand, offset + 2, (ushort)(value >> 16));
    }

    private ushort TagWord()
    {
        ushort tags = 0;
        for (var i = 0; i < 8; i++)
        {
            var value = _state.Stack[i];
            var tag = !_state.SlotOccupied[i] ? 3 : value == 0 ? 1 :
                double.IsNaN(value) || double.IsInfinity(value) || double.IsSubnormal(value) ? 2 : 0;
            tags |= (ushort)(tag << (i * 2));
        }
        return tags;
    }

    private void LoadTagWord(ushort tags)
    {
        for (var i = 0; i < 8; i++)
            _state.SlotOccupied[i] = ((tags >> (i * 2)) & 3) != 3;
    }

    private void StoreEnvironment32(RmOperand operand)
    {
        WriteWord(operand, 0, _state.ControlWord);
        WriteWord(operand, 2, 0);
        WriteWord(operand, 4, _state.StatusWord);
        WriteWord(operand, 6, 0);
        WriteWord(operand, 8, TagWord());
        WriteWord(operand, 10, 0);
        WriteDword(operand, 12, _state.IpOffset);
        WriteWord(operand, 16, _state.IpSelector);
        WriteWord(operand, 18, _state.Opcode);
        WriteDword(operand, 20, _state.DataOffset);
        WriteWord(operand, 24, _state.DataSelector);
        WriteWord(operand, 26, 0);
    }

    private void LoadEnvironment32(RmOperand operand)
    {
        _state.ControlWord = (ushort)(ReadWord(operand, 0) & ~0x0080);
        _state.StatusWord = ReadWord(operand, 4);
        LoadTagWord(ReadWord(operand, 8));
        _state.IpOffset = ReadDword(operand, 12);
        _state.IpSelector = ReadWord(operand, 16);
        _state.Opcode = (ushort)(ReadWord(operand, 18) & 0x7FF);
        _state.DataOffset = ReadDword(operand, 20);
        _state.DataSelector = ReadWord(operand, 24);
    }

    private void SaveState32(RmOperand operand)
    {
        StoreEnvironment32(operand);
        for (var i = 0; i < 8; i++) WriteExtended80(operand, 28 + 10 * i, GetSt(i));
    }

    private void RestoreState32(RmOperand operand)
    {
        LoadEnvironment32(operand);
        for (var i = 0; i < 8; i++) _state.Stack[PhysicalIndex(i)] = ReadExtended80(operand, 28 + 10 * i);
    }

    private double ReadExtended80(RmOperand operand, int offset)
    {
        ulong significand = 0;
        for (var i = 0; i < 8; i++) significand |= (ulong)ReadByte(operand, offset + i) << (i * 8);
        var signExponent = ReadWord(operand, offset + 8);
        var sign = (signExponent & 0x8000) != 0;
        var exponent = signExponent & 0x7FFF;
        if (exponent == 0 && significand == 0) return sign ? -0.0 : 0.0;
        if (exponent == 0x7FFF)
            return (significand & 0x7FFFFFFFFFFFFFFFUL) == 0
                ? sign ? double.NegativeInfinity : double.PositiveInfinity
                : double.NaN;
        var doubleExponent = exponent - 16383 + 1023;
        if (doubleExponent <= 0) return sign ? -0.0 : 0.0;
        if (doubleExponent >= 0x7FF) return sign ? double.NegativeInfinity : double.PositiveInfinity;
        var fraction = (long)((significand & 0x7FFFFFFFFFFFFFFFUL) >> 11);
        var bits = ((long)(sign ? 1 : 0) << 63) | ((long)doubleExponent << 52) | fraction;
        return BitConverter.Int64BitsToDouble(bits);
    }

    private void WriteExtended80(RmOperand operand, int offset, double value)
    {
        var bits = BitConverter.DoubleToInt64Bits(value);
        var sign = bits < 0;
        var exponent = (int)((bits >> 52) & 0x7FF);
        var fraction = (ulong)(bits & 0xFFFFFFFFFFFFF);
        ushort extExponent;
        ulong significand;
        if (exponent == 0 && fraction == 0) { extExponent = 0; significand = 0; }
        else if (exponent == 0x7FF)
        {
            extExponent = 0x7FFF;
            significand = fraction == 0 ? 0x8000000000000000UL : 0xC000000000000000UL | (fraction << 11);
        }
        else
        {
            extExponent = (ushort)(exponent - 1023 + 16383);
            significand = 0x8000000000000000UL | (fraction << 11);
        }
        for (var i = 0; i < 8; i++) WriteByte(operand, offset + i, (byte)(significand >> (i * 8)));
        WriteWord(operand, offset + 8, (ushort)((sign ? 0x8000 : 0) | extExponent));
    }
}
