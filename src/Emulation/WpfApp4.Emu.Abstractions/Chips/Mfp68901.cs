using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Serial;

namespace WpfApp4.Emu.Abstractions.Chips;

public sealed class Mfp68901 : IDevice
{
    public const int ClockHz = 2_457_600;
    private static readonly int[] Prescalers = [0, 4, 10, 16, 50, 64, 100, 200];
    private readonly byte[] _registers = new byte[24];
    private readonly int _cpuClockHz;
    private readonly int _clockHz;
    private readonly bool _serialClockFromTimerB;
    private readonly int[] _timerCount = new int[4];
    private readonly long[] _timerDivider = new long[4];
    private readonly long[] _timerPhase = new long[4];
    private long _clockRemainder;
    private byte _input = 0xFF;
    private byte _previousInput = 0xFF;
    private byte _receiveData;
    private byte _receiveStatus;
    private byte _transmitStatus = 0x80;
    private byte _transmitBuffer;
    private bool _transmitBufferFull;
    private byte _transmitShift;
    private int _transmitBit;
    private int _transmitBitCount;
    private int _transmitDataBits;
    private bool _transmitParity;
    private int _transmitStopBits;
    private bool _timerDOutput;
    private bool _timerBOutput;
    private int _usartClockDivider;
    private bool _underrunReadPending;
    private bool _usartClockNeeded;
    private Action? _serialClock;

    private const int LegacySnapshotLength = 24 + 4 * (sizeof(int) + sizeof(long) * 2) + sizeof(long) + 2;

    public Mfp68901(int cpuClockHz = 8_021_247, int clockHz = ClockHz, bool serialClockFromTimerB = false)
    {
        _cpuClockHz = cpuClockHz > 0 ? cpuClockHz : throw new ArgumentOutOfRangeException(nameof(cpuClockHz));
        _clockHz = clockHz > 0 ? clockHz : throw new ArgumentOutOfRangeException(nameof(clockHz));
        _serialClockFromTimerB = serialClockFromTimerB;
        Reset();
    }

    public string Name => "MFP 68901";
    /// <summary>Raised after a complete asynchronous character has left the transmitter.</summary>
    public event Action<byte>? Transmitted;
    /// <summary>Raised for each internal USART baud clock from Timer D (after optional divide-by-16).</summary>
    public event Action? SerialClock
    {
        add { _serialClock += value; UpdateUsartClockNeeded(); }
        remove { _serialClock -= value; UpdateUsartClockNeeded(); }
    }
    public bool SerialOutput { get; private set; } = true;
    public SerialLineSettings TransmitSettings => GetSerialSettings();
    public SerialLineSettings ReceiveSettings => GetSerialSettings();
    public int SerialBaudRate
    {
        get
        {
            int timer = _serialClockFromTimerB ? 1 : 3;
            int prescaler = (int)_timerDivider[timer];
            if (prescaler == 0) return 0;
            int count = _registers[0x0F + timer] == 0 ? 256 : _registers[0x0F + timer];
            int divider = (_registers[0x14] & 0x80) != 0 ? 32 : 2;
            return _clockHz / (prescaler * count * divider);
        }
    }
    public byte GpipInput { get => _input; set { _input = value; DetectEdges(); } }
    /// <summary>Clocks Timer A in event-count mode on its selected input edge.</summary>
    public void ClockTimerAEvent(bool rising, long count = 1)
    {
        if ((_registers[0x0C] & 15) != 8 || rising != ((_registers[1] & 0x10) != 0)) return;
        if (count < _timerCount[0]) { _timerCount[0] -= (int)count; return; }
        int reload = _registers[0x0F] == 0 ? 256 : _registers[0x0F];
        _timerCount[0] = reload - (int)((count - _timerCount[0]) % reload);
        SetPending(13);
    }
    public bool InterruptPending => FindPendingSource() >= 0;
    public int InterruptLevel => InterruptPending ? 6 : 0;
    public bool ReceiveBufferFull => (_receiveStatus & 0x80) != 0;
    public bool ReceiveEnabled => (_receiveStatus & 0x01) != 0;
    public byte[] CaptureState()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(_registers);
        for (var i = 0; i < 4; i++) writer.Write(_timerCount[i]);
        for (var i = 0; i < 4; i++) writer.Write(_timerDivider[i]);
        for (var i = 0; i < 4; i++) writer.Write(_timerPhase[i]);
        writer.Write(_clockRemainder); writer.Write(_input); writer.Write(_previousInput);
        writer.Write(_receiveData); writer.Write(_receiveStatus); writer.Write(_transmitStatus);
        writer.Write(_transmitBuffer); writer.Write(_transmitBufferFull); writer.Write(_transmitShift);
        writer.Write(_transmitBit); writer.Write(_transmitBitCount); writer.Write(_transmitDataBits);
        writer.Write(_transmitParity); writer.Write(_transmitStopBits); writer.Write(_timerDOutput);
        writer.Write(_usartClockDivider); writer.Write(SerialOutput); writer.Write(_underrunReadPending); writer.Write(_timerBOutput);
        return stream.ToArray();
    }

    public void RestoreState(ReadOnlySpan<byte> state)
    {
        using var stream = new MemoryStream(state.ToArray(), writable: false);
        using var reader = new BinaryReader(stream);
        if (state.Length < LegacySnapshotLength || state.Length > LegacySnapshotLength + 32)
            throw new ArgumentException("Invalid MFP snapshot.", nameof(state));
        reader.Read(_registers);
        for (var i = 0; i < 4; i++) _timerCount[i] = reader.ReadInt32();
        for (var i = 0; i < 4; i++) _timerDivider[i] = reader.ReadInt64();
        for (var i = 0; i < 4; i++) _timerPhase[i] = reader.ReadInt64();
        _clockRemainder = reader.ReadInt64(); _input = reader.ReadByte(); _previousInput = reader.ReadByte();
        _receiveData = 0; _receiveStatus = 0; _transmitStatus = 0x80; _transmitBuffer = 0;
        _transmitBufferFull = false; _transmitShift = 0; _transmitBit = _transmitBitCount = _transmitDataBits = 0;
        _transmitParity = false; _transmitStopBits = 0; _timerDOutput = _timerBOutput = false; _usartClockDivider = 0; SerialOutput = true; _underrunReadPending = false;
        if (stream.Position == stream.Length) { UpdateUsartClockNeeded(); return; } // Pre-USART snapshots contain only the original MFP state.
        _receiveData = reader.ReadByte(); _receiveStatus = reader.ReadByte(); _transmitStatus = reader.ReadByte();
        _transmitBuffer = reader.ReadByte(); _transmitBufferFull = reader.ReadBoolean(); _transmitShift = reader.ReadByte();
        _transmitBit = reader.ReadInt32(); _transmitBitCount = reader.ReadInt32(); _transmitDataBits = reader.ReadInt32();
        _transmitParity = reader.ReadBoolean(); _transmitStopBits = reader.ReadInt32(); _timerDOutput = reader.ReadBoolean();
        _usartClockDivider = reader.ReadInt32(); SerialOutput = reader.ReadBoolean(); _underrunReadPending = reader.ReadBoolean();
        _timerBOutput = stream.Position < stream.Length && reader.ReadBoolean();
        UpdateUsartClockNeeded();
    }

    public byte Read(int register)
    {
        var index = register & 0x1F;
        if (index >= _registers.Length) return 0xFF;
        if (index >= 0x0F && index <= 0x12) return (byte)(_timerCount[index - 0x0F] & 0xFF);
        if (index == 0) return (byte)((_input & ~_registers[2]) | (_registers[0] & _registers[2]));
        if (index == 0x15) { byte result = (byte)(_receiveStatus | (_registers[index] & 0x09)); _receiveStatus &= 0xBF; return result; }
        if (index == 0x16)
        {
            byte result = _transmitStatus;
            if ((_transmitStatus & 0x40) != 0) { _underrunReadPending = true; UpdateUsartClockNeeded(); }
            return result;
        }
        if (index == 0x17) { byte result = _receiveData; _receiveStatus &= 0x7F; return result; }
        if (index == 0x14) return (byte)(_registers[index] & 0xFE);
        return _registers[index];
    }

    public void Write(int register, byte value)
    {
        var index = register & 0x1F;
        if (index >= _registers.Length) return;
        switch (index)
        {
            case 5: case 6: // pending is cleared by writing zero
                _registers[index] &= value;
                break;
            case 7: case 8: // in-service is cleared by writing zero
                _registers[index] &= value;
                break;
            case 0x0C: case 0x0D: case 0x0E:
                _registers[index] = value;
                ConfigureTimers();
                break;
            case >= 0x0F and <= 0x12:
                _registers[index] = value;
                _timerCount[index - 0x0F] = value == 0 ? 256 : value;
                break;
            case 0x0B:
                _registers[index] = (byte)(value & 0xF8);
                break;
            case 0x14:
                _registers[index] = (byte)(value & 0xFE);
                break;
            case 0x15:
                _receiveStatus = (byte)((_receiveStatus & 0x70) | (value & 0x09));
                if ((value & 0x40) == 0) _receiveStatus &= 0xBF;
                break;
            case 0x16:
                WriteTransmitStatus(value);
                break;
            case 0x17:
                _transmitBuffer = value;
                _transmitBufferFull = true;
                _transmitStatus &= 0x7F;
                _registers[index] = value;
                UpdateUsartClockNeeded();
                break;
            default:
                _registers[index] = value;
                break;
        }
    }

    public byte Acknowledge()
    {
        var source = FindPendingSource();
        if (source < 0) return 0xFF;
        var reg = source >= 8 ? 5 : 6; // channels 15..8 live in the A registers, 7..0 in the B registers
        var bit = 1 << (source & 7);
        _registers[reg] &= (byte)~bit;
        if ((_registers[0x0B] & 0x08) != 0) // VR bit 3 (S): software end of interrupt sets the in-service bit
        {
            var serviceReg = source >= 8 ? 7 : 8;
            _registers[serviceReg] |= (byte)bit;
        }
        return (byte)((_registers[0x0B] & 0xF0) | source);
    }

    public void Reset()
    {
        Array.Clear(_registers);
        Array.Clear(_timerPhase);
        Array.Clear(_timerDivider);
        Array.Clear(_timerCount);
        _clockRemainder = 0;
        _input = _previousInput = 0xFF;
        _registers[0x0B] = 0x40;
        _receiveData = _receiveStatus = 0; _transmitStatus = 0x80; _transmitBuffer = 0;
        _transmitBufferFull = false; _transmitShift = 0; _transmitBit = _transmitBitCount = _transmitDataBits = 0;
        _transmitParity = false; _transmitStopBits = 0; _timerDOutput = _timerBOutput = false; _usartClockDivider = 0; SerialOutput = true; _underrunReadPending = false;
        UpdateUsartClockNeeded();
    }

    // perf-reviewed 2026-12-09: USART-off uses the legacy Timer A-D loop; paired Release A/B, same process, best of five per round, 500k Advance(128): legacy 24.655–24.878 ms, current 25.132–25.586 ms, 0 B (1.6–3.8%, about 1 ns/call).
    public void Advance(long cycles)
    {
        var scaled = cycles * _clockHz + _clockRemainder;
        var mfpCycles = scaled / _cpuClockHz;
        _clockRemainder = scaled % _cpuClockHz;
        if (!_usartClockNeeded)
        {
            for (var timer = 0; timer < 4; timer++)
            {
                var divider = _timerDivider[timer];
                if (divider == 0) continue;
                var timerCycles = _timerPhase[timer] + mfpCycles;
                var ticks = timerCycles / divider;
                _timerPhase[timer] = timerCycles % divider;
                while (ticks-- > 0)
                {
                    if (--_timerCount[timer] <= 0)
                    {
                        _timerCount[timer] = _registers[0x0F + timer] == 0 ? 256 : _registers[0x0F + timer];
                        SetPending(timer switch { 0 => 13, 1 => 8, 2 => 5, _ => 4 });
                    }
                }
            }
            return;
        }

        int serialTimer = _serialClockFromTimerB ? 1 : 3;
        int serialCountBefore = _timerCount[serialTimer];
        long serialPhaseBefore = _timerPhase[serialTimer];
        for (var timer = 0; timer < 4; timer++)
        {
            var divider = _timerDivider[timer];
            if (divider == 0) continue;
            var timerCycles = _timerPhase[timer] + mfpCycles;
            var ticks = timerCycles / divider;
            _timerPhase[timer] = timerCycles % divider;
            while (ticks-- > 0)
            {
                if (--_timerCount[timer] <= 0)
                {
                    _timerCount[timer] = _registers[0x0F + timer] == 0 ? 256 : _registers[0x0F + timer];
                    SetPending(timer switch { 0 => 13, 1 => 8, 2 => 5, _ => 4 });
                }
            }
        }
        ClockTimerUsart(serialTimer, mfpCycles, serialCountBefore, serialPhaseBefore);
    }

    private void ConfigureTimers()
    {
        Configure(0, _registers[0x0C] & 7);
        Configure(1, _registers[0x0D] & 7);
        Configure(2, (_registers[0x0E] >> 4) & 7);
        Configure(3, _registers[0x0E] & 7);
    }
    private void Configure(int timer, int mode)
    { _timerDivider[timer] = Prescalers[mode]; _timerPhase[timer] = 0; }
    private void SetPending(int source)
    { var reg = source >= 8 ? 5 : 6; _registers[reg] |= (byte)(1 << (source & 7)); }
    private void DetectEdges()
    {
        var edges = (byte)((_previousInput ^ _input) & (_registers[1] ^ _previousInput));
        for (var bit = 0; bit < 8; bit++)
        {
            if ((edges & (1 << bit)) != 0)
            {
                SetPending(bit switch { < 4 => bit, 4 => 6, 5 => 7, _ => 8 + bit });
            }
        }
        _previousInput = _input;
    }
    private int FindPendingSource()
    {
        var highestInService = -1;
        for (var source = 15; source >= 0; source--)
        {
            var bank = source >= 8 ? 1 : 0;
            var bit = 1 << (source & 7);
            if ((_registers[bank == 1 ? 7 : 8] & bit) != 0) { highestInService = source; break; }
        }
        for (var source = 15; source >= 0; source--)
        {
            var bank = source >= 8 ? 1 : 0;
            var bit = 1 << (source & 7);
            if ((_registers[bank == 1 ? 3 : 4] & _registers[bank == 1 ? 5 : 6] & _registers[bank == 1 ? 9 : 10] & bit) != 0 && source > highestInService)
                return source;
        }
        return -1;
    }

    /// <summary>Offers a completed character from the serial input pin.</summary>
    public void Receive(byte value, bool framingError = false, bool parityError = false)
    {
        if ((_receiveStatus & 1) == 0) return;
        if ((_receiveStatus & 0x80) != 0 || (_receiveStatus & 0x40) != 0)
        {
            _receiveStatus |= 0x40;
            SetPending(11);
            return;
        }
        _receiveData = value;
        _receiveStatus = (byte)((_receiveStatus & 0x09) | 0x80 | (framingError ? 0x10 : 0) | (parityError ? 0x20 : 0));
        SetPending(12);
        if (framingError || parityError) SetPending(11);
    }

    private void WriteTransmitStatus(byte value)
    {
        byte previous = _transmitStatus;
        _transmitStatus = (byte)((_transmitStatus & 0xC0) | (value & 0x3F));
        if ((value & 0x01) == 0)
        {
            _transmitBit = _transmitBitCount = 0;
            SerialOutput = (_transmitStatus & 0x04) != 0;
            _transmitStatus |= 0x10;
        }
        else
        {
            _transmitStatus &= 0xEF;
            if ((previous & 1) == 0) _transmitStatus |= 0x80;
        }
        UpdateUsartClockNeeded();
    }

    private void ClockUsart()
    {
        bool divideBy16 = (_registers[0x14] & 0x80) != 0;
        if (divideBy16 && ++_usartClockDivider < 16) return;
        _usartClockDivider = 0;
        _serialClock?.Invoke();
        if (_underrunReadPending && (_transmitStatus & 0x40) != 0)
        {
            _transmitStatus &= 0xBF;
            _underrunReadPending = false;
            UpdateUsartClockNeeded();
        }
        if ((_transmitStatus & 1) == 0) return;

        if (_transmitBitCount == 0)
        {
            if (!_transmitBufferFull) return;
            _transmitShift = _transmitBuffer;
            _transmitBufferFull = false;
            _transmitDataBits = 8 - ((_registers[0x14] >> 5) & 3);
            int format = (_registers[0x14] >> 3) & 3;
            _transmitStopBits = format switch { 1 => 1, 2 => divideBy16 ? 2 : 1, 3 => 2, _ => 1 };
            bool parityEnabled = (_registers[0x14] & 4) != 0;
            _transmitParity = parityEnabled && ((System.Numerics.BitOperations.PopCount((uint)(_transmitShift & ((1 << _transmitDataBits) - 1))) & 1) == ((_registers[0x14] & 2) == 0 ? 0 : 1));
            _transmitBitCount = 1 + _transmitDataBits + (parityEnabled ? 1 : 0) + _transmitStopBits;
            _transmitBit = 0;
            _transmitStatus |= 0x80;
            if ((_registers[3] & 0x04) != 0 && (_registers[5] & 0x04) == 0) SetPending(10);
        }

        if (_transmitBit == 0) SerialOutput = false;
        else if (_transmitBit <= _transmitDataBits) SerialOutput = ((_transmitShift >> (_transmitBit - 1)) & 1) != 0;
        else if ((_registers[0x14] & 4) != 0 && _transmitBit == _transmitDataBits + 1) SerialOutput = _transmitParity;
        else SerialOutput = true;
        _transmitBit++;
        if (_transmitBit >= _transmitBitCount)
        {
            byte sent = (byte)(_transmitShift & ((1 << _transmitDataBits) - 1));
            _transmitBitCount = 0;
            if (_transmitBufferFull) _transmitStatus &= 0x7F;
            else
            {
                _transmitStatus |= 0x40;
                if ((_registers[3] & 0x02) != 0 && (_registers[5] & 0x02) == 0) SetPending(9);
            }
            SerialOutput = true;
            Transmitted?.Invoke(sent);
        }
        UpdateUsartClockNeeded();
    }

    private void ClockTimerUsart(int timer, long mfpCycles, int countBefore, long phaseBefore)
    {
        int divider = (int)_timerDivider[timer];
        if (divider == 0) return;
        long ticks = (phaseBefore + mfpCycles) / divider;
        int reload = _registers[0x0F + timer] == 0 ? 256 : _registers[0x0F + timer];
        long underflows = ticks < countBefore ? 0 : (ticks - countBefore) / reload + 1;
        if (underflows == 0) return;
        ref bool output = ref (timer == 1 ? ref _timerBOutput : ref _timerDOutput);
        long baudClocks = (output ? underflows : underflows + 1) / 2;
        if ((underflows & 1) != 0) output = !output;
        while (baudClocks-- > 0) ClockUsart();
    }

    private SerialLineSettings GetSerialSettings()
    {
        int dataBits = 8 - ((_registers[0x14] >> 5) & 3);
        int format = (_registers[0x14] >> 3) & 3;
        int stopBits = format switch { 1 => 1, 2 => (_registers[0x14] & 0x80) != 0 ? 2 : 1, 3 => 2, _ => 1 };
        SerialParity parity = (_registers[0x14] & 4) == 0 ? SerialParity.None : (_registers[0x14] & 2) != 0 ? SerialParity.Even : SerialParity.Odd;
        return new SerialLineSettings(Math.Max(1, SerialBaudRate), dataBits, parity, stopBits);
    }

    private void UpdateUsartClockNeeded() =>
        _usartClockNeeded = _serialClock is not null || ((_transmitStatus & 1) != 0 && (_transmitBufferFull || _transmitBitCount != 0 || _underrunReadPending));
}
