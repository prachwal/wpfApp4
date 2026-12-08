using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Cia6526;

/// <summary>Everything a save state needs; the four TOD bytes are packed with register 8 lowest.</summary>
public readonly record struct Cia6526State(byte Pra, byte Prb, byte Ddra, byte Ddrb, byte Sdr, byte Cra, byte Crb,
    ushort TimerA, ushort TimerALatch, ushort TimerB, ushort TimerBLatch, byte InterruptFlags, byte InterruptMask,
    uint Tod, uint Alarm, uint TodReadLatch, bool TodLatched, bool TodStopped, Cia6526SerialState? Serial = null);

/// <summary>The shift register mid byte, the input pins' last levels and the PB6/PB7 timer outputs.</summary>
public sealed record Cia6526SerialState(byte Shift, byte Buffer, int BitsIn, int BitsLeft, bool PinHigh, bool OutputHigh,
    bool CntOutputHigh, bool HalfPhase, bool Active, bool Buffered, bool CntHigh, bool FlagHigh, bool TimerAOutput, bool TimerBOutput);

/// <summary>MOS 6526 CIA; with <see cref="Is8520"/> the Amiga's 8520.</summary>
public sealed class Cia6526 : IMemoryMapped
{
    private readonly record struct TimerAdvanceResult(long Underflows, long CyclesSinceLastUnderflow);

    public const int PalClockHz = 985_248; // = C64RegionTiming.Pal.ClockHz (stała, bo służy jako domyślny argument)
    private readonly int _clockHz;
    private readonly byte[] _registers = new byte[16];
    private readonly byte[] _tod = new byte[4], _alarm = new byte[4];
    private ushort _timerA, _timerALatch, _timerB, _timerBLatch;
    private byte _interruptFlags, _interruptMask;
    private bool _timerAPb6, _timerBPb7;
    private long _todCycles;
    private bool _todStopped, _todLatched, _todPinHigh, _todExternallyClocked;
    private int _todInputPulses;
    private bool _cntHigh, _flagHigh;
    // Rejestr szeregowy (SDR, $0C): wejście wsuwa bity z SP na zboczu CNT, wyjście wysuwa je w połowie tempa underflow timera A.
    private byte _serialShift, _serialBuffer;
    private int _serialBitsIn, _serialBitsLeft;
    private bool _spPinHigh, _spOutputLevel, _cntOutputLevel, _serialHalfPhase, _serialActive, _serialBuffered;
    private readonly byte[] _todReadLatch = new byte[4];

    public Cia6526(int clockHz = PalClockHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        _clockHz = clockHz;
        Reset();
    }

    /// <summary>
    /// The 8520: TOD is a 24-bit binary counter that only its pin advances, and writing a timer's high byte in
    /// one-shot mode starts it (Amiga Hardware Reference Manual, appendix F). Everything else is the 6526.
    /// </summary>
    public bool Is8520 { get; init; }
    public string Name => Is8520 ? "CIA 8520" : "CIA 6526";
    /// <summary>The port A pins as read, without the cost of a register access.</summary>
    public byte PortALevels => (byte)((_registers[0] & _registers[2]) | (PortAInput & ~_registers[2]));
    public byte PortAInput { get; set; } = 0xFF;
    public byte PortBInput { get; set; } = 0xFF;
    public event Action<byte>? PortAOutput;
    public event Action<byte>? PortBOutput;

    /// <summary>Impuls /PC po dostępie procesora do portu B.</summary>
    public event Action? PcPulsed;
    public event Action<bool>? SerialOutputChanged;
    public event Action<bool>? CntOutputChanged;
    public bool Irq => (_interruptFlags & _interruptMask) != 0;
    public ushort TimerACounter => _timerA;

    /// <summary>CRA bit 6: SDR pracuje jako wyjście (SP wysuwa dane taktowane timerem A).</summary>
    public bool SerialPortOutput => (_registers[14] & 0x40) != 0;

    /// <summary>Poziom na pinie SP, gdy SDR jest wyjściem.</summary>
    public bool SerialOutputLevel => _spOutputLevel;
    public bool CntOutputLevel => _cntOutputLevel;

    /// <summary>Poziom na pinie SP widziany przez układ w trybie wejścia; bit jest wsuwany na narastającym zboczu CNT.</summary>
    public void SetSerialPin(bool high) => _spPinHigh = high;
    public ushort TimerBCounter => _timerB;

    public void SetCnt(bool high)
    {
        var rising = high && !_cntHigh;
        _cntHigh = high;
        if (!rising) return;

        if (!SerialPortOutput) ShiftSerialIn();

        if ((_registers[14] & 0x21) == 0x21)
            HandleTimerAUnderflows(AdvanceTimer(ref _timerA, _timerALatch, 1, (_registers[14] & 8) != 0));

        if ((_registers[15] & 1) != 0 && ((_registers[15] >> 5) & 3) == 1)
            HandleTimerBUnderflows(AdvanceTimer(ref _timerB, _timerBLatch, 1, (_registers[15] & 8) != 0), true);
    }

    public void SetFlag(bool high)
    {
        if (_flagHigh && !high) _interruptFlags |= 0x10;
        _flagHigh = high;
    }

    public void SetTod(bool high)
    {
        var rising = high && !_todPinHigh;
        _todPinHigh = high;
        if (rising) AdvanceTodPulses(1);
        else _todExternallyClocked = true;
    }

    public void AdvanceTodPulses(long pulses)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pulses);
        _todExternallyClocked = true;
        if (_todStopped || pulses == 0) return;
        if (Is8520) { AdvanceTodCounter(pulses); return; }

        var pulsesPerTenth = (_registers[14] & 0x80) != 0 ? 5 : 6;
        var tenths = pulses / pulsesPerTenth;
        var inputRemainder = _todInputPulses + (int)(pulses % pulsesPerTenth);
        tenths += inputRemainder / pulsesPerTenth;
        _todInputPulses = inputRemainder % pulsesPerTenth;
        AdvanceTodTicks(tenths);
    }

    public byte Read(uint offset)
    {
        var register = (int)(offset & 0x0F);
        return register switch
        {
            0 => (byte)((_registers[0] & _registers[2]) | (PortAInput & ~_registers[2])),
            1 => ReadPortBWithPulse(),
            4 => (byte)_timerA, 5 => (byte)(_timerA >> 8), 6 => (byte)_timerB, 7 => (byte)(_timerB >> 8),
            8 or 9 or 10 or 11 => ReadTod(register - 8),
            13 => ReadInterruptControl(),
            _ => _registers[register]
        };
    }

    /// <summary>Odczyt rejestru bez skutków ubocznych (ICR nie kasuje flag, odczyt TOD nie zatrzaskuje zegara): do podglądu w UI.</summary>
    public byte Peek(uint offset)
    {
        var register = (int)(offset & 0x0F);
        return register switch
        {
            1 => ReadPortB(),
            8 or 9 or 10 or 11 => _todLatched ? _todReadLatch[register - 8] : _tod[register - 8],
            13 => (byte)(_interruptFlags | (Irq ? 0x80 : 0)),
            _ => Read(offset)
        };
    }

    public void Write(uint offset, byte value)
    {
        var register = (int)(offset & 0x0F);
        switch (register)
        {
            case 0: _registers[0] = value; PortAOutput?.Invoke(GetPortAOutput()); break;
            case 1: _registers[1] = value; PortBOutput?.Invoke(GetPortBOutput()); PcPulsed?.Invoke(); break;
            case 2: _registers[2] = value; PortAOutput?.Invoke(GetPortAOutput()); break;
            case 3: _registers[3] = value; PortBOutput?.Invoke(GetPortBOutput()); break;
            case 4: _timerALatch = (ushort)((_timerALatch & 0xFF00) | value); break;
            case 5:
                _timerALatch = (ushort)((_timerALatch & 0x00FF) | (value << 8));
                if (Is8520 && (_registers[14] & 8) != 0) { _timerA = _timerALatch; Write(14, (byte)(_registers[14] | 1)); }
                else if ((_registers[14] & 1) == 0) _timerA = _timerALatch;
                break;
            case 6: _timerBLatch = (ushort)((_timerBLatch & 0xFF00) | value); break;
            case 7:
                _timerBLatch = (ushort)((_timerBLatch & 0x00FF) | (value << 8));
                if (Is8520 && (_registers[15] & 8) != 0) { _timerB = _timerBLatch; Write(15, (byte)(_registers[15] | 1)); }
                else if ((_registers[15] & 1) == 0) _timerB = _timerBLatch;
                break;
            case 8 or 9 or 10 or 11: WriteTod(register - 8, value); break;
            case 12: WriteSerialData(value); break;
            case 13:
                if ((value & 0x80) != 0) _interruptMask |= (byte)(value & 0x1F);
                else _interruptMask &= (byte)~value;
                break;
            case 14:
            {
                var previousPortBOutput = GetPortBOutput();
                var wasStarted = (_registers[14] & 1) != 0;
                // Turning the serial port round restarts the bit count: the Amiga's keyboard handshake gets back in
                // step this way. Left to the 8520 so that the C64 behaves as before.
                if (Is8520 && ((value ^ _registers[14]) & 0x40) != 0) { _serialBitsIn = 0; _serialShift = 0; }
                _registers[14] = (byte)(value & ~0x10);
                if ((value & 0x10) != 0) _timerA = _timerALatch;
                if ((value & 0x04) == 0) _timerAPb6 = false;
                else if (!wasStarted && (value & 0x01) != 0) _timerAPb6 = true;
                NotifyPortBOutput(previousPortBOutput);
                break;
            }
            case 15:
            {
                var previousPortBOutput = GetPortBOutput();
                var wasStarted = (_registers[15] & 1) != 0;
                _registers[15] = (byte)(value & ~0x10);
                if ((value & 0x10) != 0) _timerB = _timerBLatch;
                if ((value & 0x04) == 0) _timerBPb7 = false;
                else if (!wasStarted && (value & 0x01) != 0) _timerBPb7 = true;
                NotifyPortBOutput(previousPortBOutput);
                break;
            }
        }
    }

    // perf-reviewed 2026-12-08: a running timer that does not underflow is one compare and subtract; no allocation.
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles > 0 && (_timerAPb6 | _timerBPb7)) ClearTimerOutputPulses(); // nothing to clear when both are low
        if ((_registers[14] & 0x21) == 1)
        {
            if (cycles <= _timerA) _timerA -= (ushort)cycles; // the common case, without the underflow bookkeeping
            else HandleTimerAUnderflows(AdvanceTimer(ref _timerA, _timerALatch, cycles, (_registers[14] & 8) != 0));
        }
        if ((_registers[15] & 0x61) == 1) // running and counting the clock
        {
            if (cycles <= _timerB) _timerB -= (ushort)cycles;
            else
            {
                var underflowsB = AdvanceTimer(ref _timerB, _timerBLatch, cycles, (_registers[15] & 8) != 0);
                HandleTimerBUnderflows(underflowsB, underflowsB.CyclesSinceLastUnderflow == 0);
            }
        }
        if (!Is8520) AdvanceTod(cycles);
    }

    public void Reset()
    {
        var portAChanged = GetPortAOutput() != 0;
        var portBChanged = GetPortBOutput() != 0;
        var serialOutputWasHigh = _spOutputLevel;
        var cntOutputWasHigh = _cntOutputLevel;
        Array.Clear(_registers); Array.Clear(_tod); Array.Clear(_alarm); Array.Clear(_todReadLatch);
        _timerA = _timerB = 0;
        _timerALatch = _timerBLatch = ushort.MaxValue;
        _timerAPb6 = _timerBPb7 = false;
        _interruptFlags = _interruptMask = 0; _todCycles = 0; _todInputPulses = 0;
        _todStopped = _todLatched = _todExternallyClocked = false;
        _serialShift = _serialBuffer = 0; _serialBitsIn = _serialBitsLeft = 0;
        _spOutputLevel = _cntOutputLevel = _serialHalfPhase = _serialActive = _serialBuffered = false;
        if (serialOutputWasHigh) SerialOutputChanged?.Invoke(false);
        if (cntOutputWasHigh) CntOutputChanged?.Invoke(false);
        if (portAChanged) PortAOutput?.Invoke(0);
        if (portBChanged) PortBOutput?.Invoke(0);
    }

    private byte GetPortAOutput() => (byte)(_registers[0] & _registers[2]);

    private byte ReadPortBWithPulse()
    {
        byte value = ReadPortB();
        PcPulsed?.Invoke();
        return value;
    }

    private byte ReadPortB()
    {
        var timerMask = GetTimerOutputMask();
        var regularOutputMask = (byte)(_registers[3] & ~timerMask);
        return (byte)((_registers[1] & regularOutputMask)
            | (PortBInput & ~(byte)(_registers[3] | timerMask))
            | (GetTimerOutputValue() & timerMask));
    }

    private byte GetPortBOutput()
    {
        var timerMask = GetTimerOutputMask();
        return (byte)((_registers[1] & _registers[3] & ~timerMask) | (GetTimerOutputValue() & timerMask));
    }

    private byte GetTimerOutputMask() => (byte)(((_registers[14] & 0x02) != 0 ? 0x40 : 0)
        | ((_registers[15] & 0x02) != 0 ? 0x80 : 0));

    private byte GetTimerOutputValue() => (byte)((_timerAPb6 ? 0x40 : 0) | (_timerBPb7 ? 0x80 : 0));

    private void NotifyPortBOutput(byte previousOutput)
    {
        var output = GetPortBOutput();
        if (output != previousOutput) PortBOutput?.Invoke(output);
    }

    private void ClearTimerOutputPulses()
    {
        var previousOutput = GetPortBOutput();
        if ((_registers[14] & 0x04) == 0) _timerAPb6 = false;
        if ((_registers[15] & 0x04) == 0) _timerBPb7 = false;
        NotifyPortBOutput(previousOutput);
    }

    private void HandleTimerAUnderflows(TimerAdvanceResult advance)
    {
        var underflows = advance.Underflows;
        if (underflows == 0) return;
        var previousPortBOutput = GetPortBOutput();
        if ((_registers[14] & 0x04) != 0)
        {
            if ((underflows & 1) != 0) _timerAPb6 = !_timerAPb6;
        }
        else
        {
            _timerAPb6 = advance.CyclesSinceLastUnderflow == 0;
            if (!_timerAPb6) EmitTimerPulse(true, 0x40);
        }
        NotifyPortBOutput(previousPortBOutput);
        _interruptFlags |= 1;
        if ((_registers[14] & 8) != 0) _registers[14] &= 0xFE;
        for (var index = 0L; _serialActive && index < Math.Min(underflows, 64); index++) ClockSerialOut();

        var timerBMode = (_registers[15] >> 5) & 3;
        if ((_registers[15] & 1) != 0 && (timerBMode == 2 || (timerBMode == 3 && _cntHigh)))
        {
            var timerBAdvance = AdvanceTimer(ref _timerB, _timerBLatch, underflows, (_registers[15] & 8) != 0);
            var timerBUnderflowAtEnd = timerBAdvance.CyclesSinceLastUnderflow == 0
                && advance.CyclesSinceLastUnderflow == 0;
            HandleTimerBUnderflows(timerBAdvance, timerBUnderflowAtEnd);
        }
    }

    private void HandleTimerBUnderflows(TimerAdvanceResult advance, bool underflowAtEnd)
    {
        var underflows = advance.Underflows;
        if (underflows == 0) return;
        var previousPortBOutput = GetPortBOutput();
        if ((_registers[15] & 0x04) != 0)
        {
            if ((underflows & 1) != 0) _timerBPb7 = !_timerBPb7;
        }
        else
        {
            _timerBPb7 = underflowAtEnd;
            if (!_timerBPb7) EmitTimerPulse(false, 0x80);
        }
        NotifyPortBOutput(previousPortBOutput);
        _interruptFlags |= 2;
        if ((_registers[15] & 8) != 0) _registers[15] &= 0xFE;
    }

    private void EmitTimerPulse(bool timerA, byte pinMask)
    {
        var control = _registers[timerA ? 14 : 15];
        if ((control & 0x02) == 0) return;
        var output = GetPortBOutput();
        PortBOutput?.Invoke((byte)(output | pinMask));
        PortBOutput?.Invoke(output);
    }

    private static TimerAdvanceResult AdvanceTimer(ref ushort counter, ushort latch, long cycles, bool oneShot)
    {
        if (cycles <= counter) { counter -= (ushort)cycles; return new TimerAdvanceResult(0, 0); }
        var firstPeriod = (long)counter + 1;
        if (oneShot)
        {
            counter = latch;
            return new TimerAdvanceResult(1, cycles - firstPeriod);
        }
        var elapsedPastExpiry = cycles - firstPeriod;
        var period = (long)latch + 1;
        var underflows = 1 + elapsedPastExpiry / period;
        var cyclesSinceLastUnderflow = elapsedPastExpiry % period;
        counter = (ushort)(latch - cyclesSinceLastUnderflow);
        return new TimerAdvanceResult(underflows, cyclesSinceLastUnderflow);
    }

    private byte ReadInterruptControl()
    {
        var value = _interruptFlags;
        if (Irq) value |= 0x80;
        _interruptFlags = 0;
        return value;
    }

    private byte ReadTod(int index)
    {
        if (Is8520 && index == 3) return 0xFF; // no fourth register
        if (index == (Is8520 ? 2 : 3) && !_todLatched)
        {
            Array.Copy(_tod, _todReadLatch, 4);
            _todLatched = true;
        }
        var value = _todLatched ? _todReadLatch[index] : _tod[index];
        if (index == 0) _todLatched = false;
        return value;
    }

    private void WriteTod(int index, byte value)
    {
        if (Is8520 && index == 3) return;
        var target = (_registers[15] & 0x80) != 0 ? _alarm : _tod;
        if (target == _tod && (Is8520 ? index != 0 : index == 3)) _todStopped = true;
        target[index] = value;
        if (target == _tod && index == 0) _todStopped = false;
    }

    private void AdvanceTod(long cycles)
    {
        if (_todStopped || _todExternallyClocked) return;
        var elapsedSeconds = cycles / _clockHz;
        var fractionalNumerator = _todCycles + (cycles % _clockHz) * 10;
        var tenths = elapsedSeconds > long.MaxValue / 10 ? long.MaxValue : elapsedSeconds * 10;
        var fractionalTenths = fractionalNumerator / _clockHz;
        tenths = tenths > long.MaxValue - fractionalTenths ? long.MaxValue : tenths + fractionalTenths;
        _todCycles = fractionalNumerator % _clockHz;

        AdvanceTodTicks(tenths);
    }

    private void AdvanceTodCounter(long pulses)
    {
        var now = Pack(_tod);
        var untilAlarm = (Pack(_alarm) - now) & 0xFFFFFF;
        if (pulses >= (untilAlarm == 0 ? 0x1000000 : untilAlarm)) _interruptFlags |= 4;
        Unpack((uint)(now + pulses) & 0xFFFFFF, _tod);
    }

    private static uint Pack(ReadOnlySpan<byte> bytes) => (uint)(bytes[0] | (bytes[1] << 8) | (bytes[2] << 16) | (bytes[3] << 24));
    private static void Unpack(uint value, Span<byte> bytes)
    {
        for (var i = 0; i < 4; i++) bytes[i] = (byte)(value >> (8 * i));
    }

    // Not captured: the 6526's own TOD divider.
    public Cia6526State Capture() => new(_registers[0], _registers[1], _registers[2], _registers[3], _registers[12],
        _registers[14], _registers[15], _timerA, _timerALatch, _timerB, _timerBLatch, _interruptFlags, _interruptMask,
        Pack(_tod), Pack(_alarm), Pack(_todReadLatch), _todLatched, _todStopped,
        new(_serialShift, _serialBuffer, _serialBitsIn, _serialBitsLeft, _spPinHigh, _spOutputLevel, _cntOutputLevel,
            _serialHalfPhase, _serialActive, _serialBuffered, _cntHigh, _flagHigh, _timerAPb6, _timerBPb7));

    public void Restore(in Cia6526State state)
    {
        Reset();
        (_registers[0], _registers[1], _registers[2], _registers[3]) = (state.Pra, state.Prb, state.Ddra, state.Ddrb);
        (_registers[12], _registers[14], _registers[15]) = (state.Sdr, state.Cra, state.Crb);
        (_timerA, _timerALatch, _timerB, _timerBLatch) = (state.TimerA, state.TimerALatch, state.TimerB, state.TimerBLatch);
        (_interruptFlags, _interruptMask) = (state.InterruptFlags, state.InterruptMask);
        Unpack(state.Tod, _tod); Unpack(state.Alarm, _alarm); Unpack(state.TodReadLatch, _todReadLatch);
        (_todLatched, _todStopped) = (state.TodLatched, state.TodStopped);
        if (state.Serial is not { } serial) return;
        (_serialShift, _serialBuffer, _serialBitsIn, _serialBitsLeft) = (serial.Shift, serial.Buffer, serial.BitsIn, serial.BitsLeft);
        (_spPinHigh, _spOutputLevel, _cntOutputLevel) = (serial.PinHigh, serial.OutputHigh, serial.CntOutputHigh);
        (_serialHalfPhase, _serialActive, _serialBuffered) = (serial.HalfPhase, serial.Active, serial.Buffered);
        (_cntHigh, _flagHigh, _timerAPb6, _timerBPb7) = (serial.CntHigh, serial.FlagHigh, serial.TimerAOutput, serial.TimerBOutput);
    }

    private void AdvanceTodTicks(long tenths)
    {
        if (tenths <= 10_000)
        {
            while (tenths-- > 0) AdvanceTodTenth();
            return;
        }

        while (tenths > 0 && !IsTodValid()) { AdvanceTodTenth(); tenths--; }
        if (tenths > 0) AdvanceTodTenths(tenths);
    }

    private void AdvanceTodTenth()
    {
        _tod[0] = BcdIncrement(_tod[0], 9, out var carry);
        if (carry) _tod[1] = BcdIncrement(_tod[1], 59, out carry);
        if (carry) _tod[2] = BcdIncrement(_tod[2], 59, out carry);
        if (carry) _tod[3] = IncrementTodHour(_tod[3]);
        if (_tod.AsSpan().SequenceEqual(_alarm)) _interruptFlags |= 4;
    }

    private void AdvanceTodTenths(long tenths)
    {
        const long tenthsPerDay = 24 * 60 * 60 * 10;
        var current = GetTodTenths(_tod);
        var tenthsToHourChange = 36_000 - (current % 36_000);
        var preserveUnsetHour = (_tod[3] & 0x7F) == 0 && tenths < tenthsToHourChange;
        if (TryGetTodTenths(_alarm, allowZeroHour: false, out var alarm))
        {
            var untilAlarm = (alarm - current + tenthsPerDay) % tenthsPerDay;
            if (untilAlarm == 0) untilAlarm = tenthsPerDay;
            if (tenths >= untilAlarm) _interruptFlags |= 4;
        }

        var value = (current + tenths % tenthsPerDay) % tenthsPerDay;
        var hour24 = (int)(value / 36_000);
        var hour12 = hour24 % 12;
        if (hour12 == 0) hour12 = 12;
        _tod[0] = ToBcd((int)(value % 10));
        _tod[1] = ToBcd((int)(value / 10 % 60));
        _tod[2] = ToBcd((int)(value / 600 % 60));
        _tod[3] = preserveUnsetHour
            ? (byte)(_tod[3] & 0x80)
            : (byte)(ToBcd(hour12) | (hour24 >= 12 ? 0x80 : 0));
    }

    private bool IsTodValid() => TryGetTodTenths(_tod, allowZeroHour: true, out _);

    private static long GetTodTenths(ReadOnlySpan<byte> time)
    {
        TryGetTodTenths(time, allowZeroHour: true, out var tenths);
        return tenths;
    }

    private static bool TryGetTodTenths(ReadOnlySpan<byte> time, bool allowZeroHour, out long tenths)
    {
        tenths = 0;
        if (!TryGetBcd(time[0], 9, out var tenth)
            || !TryGetBcd(time[1], 59, out var second)
            || !TryGetBcd(time[2], 59, out var minute)
            || !TryGetBcd((byte)(time[3] & 0x7F), 12, out var hour)
            || (!allowZeroHour && hour == 0)) return false;

        var hour24 = (hour % 12) + ((time[3] & 0x80) != 0 ? 12 : 0);
        tenths = (((hour24 * 60L + minute) * 60 + second) * 10) + tenth;
        return true;
    }

    private static bool TryGetBcd(byte value, int maximum, out int result)
    {
        var high = (value >> 4) & 0x0F;
        var low = value & 0x0F;
        result = high * 10 + low;
        return high <= 9 && low <= 9 && result <= maximum;
    }

    private static byte ToBcd(int value) => (byte)(((value / 10) << 4) | (value % 10));

    private static byte IncrementTodHour(byte value)
    {
        var hour = ((value & 0x70) >> 4) * 10 + (value & 0x0F);
        var isPm = (value & 0x80) != 0;
        if (hour == 11)
        {
            hour = 12;
            isPm = !isPm;
        }
        else if (hour == 12 || hour == 0 || hour > 12)
        {
            hour = 1;
        }
        else hour++;

        var bcd = (byte)(((hour / 10) << 4) | (hour % 10));
        return (byte)(bcd | (isPm ? 0x80 : 0));
    }

    private static byte BcdIncrement(byte value, int maximum, out bool carry)
    {
        var binary = (value >> 4) * 10 + (value & 0x0F) + 1;
        if (binary > maximum) { carry = true; return 0; }
        carry = false;
        return (byte)(((binary / 10) << 4) | (binary % 10));
    }

    // Datasheet: po 8 impulsach CNT dane z rejestru przesuwnego trafiają do SDR i zgłaszane jest przerwanie (flaga 3), MSB pierwszy.
    private void ShiftSerialIn()
    {
        _serialShift = (byte)((_serialShift << 1) | (_spPinHigh ? 1 : 0));
        if (++_serialBitsIn < 8) return;
        _serialBitsIn = 0;
        _registers[12] = _serialShift;
        _serialShift = 0;
        _interruptFlags |= 0x08;
    }

    // Datasheet: transmisja startuje po zapisie SDR, gdy timer A pracuje w trybie ciągłym; kolejny bajt zapisany w trakcie trafia do bufora.
    private void WriteSerialData(byte value)
    {
        _registers[12] = value;
        if (!SerialPortOutput || (_registers[14] & 1) == 0 || (_registers[14] & 8) != 0) return;
        if (_serialActive)
        {
            _serialBuffer = value;
            _serialBuffered = true;
            return;
        }
        _serialShift = value;
        _serialBitsLeft = 8;
        _serialHalfPhase = false;
        _serialActive = true;
        SetSerialOutput((_serialShift & 0x80) != 0);
    }

    // Dane wychodzą na SP w połowie tempa underflow timera A: pierwszy underflow przygotowuje fazę, drugi wysuwa bit.
    private void ClockSerialOut()
    {
        if (!_serialActive) return;
        if (!_serialHalfPhase)
        {
            _serialHalfPhase = true;
            _cntOutputLevel = true;
            CntOutputChanged?.Invoke(true);
            return;
        }
        _serialHalfPhase = false;
        _cntOutputLevel = false;
        CntOutputChanged?.Invoke(false);
        _serialShift = (byte)(_serialShift << 1);
        if (--_serialBitsLeft > 0) { SetSerialOutput((_serialShift & 0x80) != 0); return; }
        _interruptFlags |= 0x08;
        if (_serialBuffered)
        {
            _serialBuffered = false;
            _serialShift = _serialBuffer;
            _serialBitsLeft = 8;
            SetSerialOutput((_serialShift & 0x80) != 0);
        }
        else _serialActive = false;
    }

    private void SetSerialOutput(bool high)
    {
        if (_spOutputLevel == high) return;
        _spOutputLevel = high;
        SerialOutputChanged?.Invoke(high);
    }
}
