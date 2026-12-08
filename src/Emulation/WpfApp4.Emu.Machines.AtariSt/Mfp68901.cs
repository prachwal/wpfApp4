using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.AtariSt;

public sealed class Mfp68901 : IDevice
{
    public const int ClockHz = 2_457_600;
    private static readonly int[] Prescalers = [0, 4, 10, 16, 50, 64, 100, 200];
    private readonly byte[] _registers = new byte[24];
    private readonly int _cpuClockHz;
    private readonly int[] _timerCount = new int[4];
    private readonly long[] _timerDivider = new long[4];
    private readonly long[] _timerPhase = new long[4];
    private long _clockRemainder;
    private byte _input = 0xFF;
    private byte _previousInput = 0xFF;

    public Mfp68901(int cpuClockHz = 8_021_247)
    {
        _cpuClockHz = cpuClockHz > 0 ? cpuClockHz : throw new ArgumentOutOfRangeException(nameof(cpuClockHz));
        Reset();
    }

    public string Name => "MFP 68901";
    public byte GpipInput { get => _input; set { _input = value; DetectEdges(); } }
    public bool InterruptPending => FindPendingSource() >= 0;
    public int InterruptLevel => InterruptPending ? 6 : 0;
    public byte[] CaptureState()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(_registers);
        for (var i = 0; i < 4; i++) writer.Write(_timerCount[i]);
        for (var i = 0; i < 4; i++) writer.Write(_timerDivider[i]);
        for (var i = 0; i < 4; i++) writer.Write(_timerPhase[i]);
        writer.Write(_clockRemainder); writer.Write(_input); writer.Write(_previousInput);
        return stream.ToArray();
    }

    public void RestoreState(ReadOnlySpan<byte> state)
    {
        using var stream = new MemoryStream(state.ToArray(), writable: false);
        using var reader = new BinaryReader(stream);
        if (state.Length != 24 + 4 * (sizeof(int) + sizeof(long) * 2) + sizeof(long) + 2)
            throw new ArgumentException("Invalid MFP snapshot.", nameof(state));
        reader.Read(_registers);
        for (var i = 0; i < 4; i++) _timerCount[i] = reader.ReadInt32();
        for (var i = 0; i < 4; i++) _timerDivider[i] = reader.ReadInt64();
        for (var i = 0; i < 4; i++) _timerPhase[i] = reader.ReadInt64();
        _clockRemainder = reader.ReadInt64(); _input = reader.ReadByte(); _previousInput = reader.ReadByte();
    }

    public byte Read(int register)
    {
        var index = register & 0x1F;
        if (index >= _registers.Length) return 0xFF;
        if (index >= 0x0F && index <= 0x12) return (byte)(_timerCount[index - 0x0F] & 0xFF);
        if (index == 0) return (byte)((_input & ~_registers[2]) | (_registers[0] & _registers[2]));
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
            default:
                _registers[index] = value;
                break;
        }
    }

    public byte Acknowledge()
    {
        var source = FindPendingSource();
        if (source < 0) return 0xFF;
        var reg = source >= 8 ? 5 : 6;
        var bit = 1 << (source & 7);
        _registers[reg] &= (byte)~bit;
        if ((_registers[0x0B] & 0x08) == 0)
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
    }

    public void Advance(long cycles)
    {
        var scaled = cycles * ClockHz + _clockRemainder;
        var mfpCycles = scaled / _cpuClockHz;
        _clockRemainder = scaled % _cpuClockHz;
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
        var enabled = (ushort)((_registers[3] << 8) | _registers[4]);
        var pending = (ushort)((_registers[5] << 8) | _registers[6]);
        var mask = (ushort)((_registers[9] << 8) | _registers[10]);
        var service = (ushort)((_registers[7] << 8) | _registers[8]);
        var ready = (ushort)(enabled & pending & mask);
        var highestInService = -1;
        for (var source = 15; source >= 0; source--) if ((service & (1 << source)) != 0) { highestInService = source; break; }
        for (var source = 15; source >= 0; source--)
            if (source > highestInService && (ready & (1 << source)) != 0) return source;
        return -1;
    }
}
