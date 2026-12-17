using System.Buffers.Binary;
using System.Text;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Atari800;

/// <summary>
/// Atari 800/800XL SIO cassette deck supporting <c>.cas</c> images (<c>FUJI</c>, <c>baud</c>, <c>data</c>, <c>fsk </c>).
/// Feeds the serial bit stream into <see cref="Atari800Bus.SetSioDataIn"/> while transport is playing and the
/// SIO motor control line (<c>PIA CA2</c> active low) is asserted.
/// </summary>
public sealed class AtariCasTapeDeck : IDevice
{
    private const int DefaultBaudRate = 600;

    private readonly record struct CasPulse(bool Level, long Cycles);

    private readonly Lock _gate = new();
    private readonly Func<bool> _motorOn;
    private readonly Action<bool> _setSioDataIn;
    private readonly int _clockHz;
    private CasPulse[] _pulses = [];
    private int _pulseIndex;
    private long _pulseCyclesRemaining;
    private long _totalCycles;
    private long _elapsedCycles;
    private volatile bool _isPlaying;
    private bool _hasTape;
    private bool _lastDrivenLevel = true;
    private string? _tapeName;
    private string? _description;
    private int _baudRate = DefaultBaudRate;

    public AtariCasTapeDeck(Atari800Bus bus)
        : this(
            (bus ?? throw new ArgumentNullException(nameof(bus))).SioMotorActiveAccessor(),
            bus.SetSioDataIn,
            bus.ClockHz)
    {
    }

    public AtariCasTapeDeck(Func<bool> motorOn, Action<bool> setSioDataIn, int clockHz)
    {
        ArgumentNullException.ThrowIfNull(motorOn);
        ArgumentNullException.ThrowIfNull(setSioDataIn);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);

        _motorOn = motorOn;
        _setSioDataIn = setSioDataIn;
        _clockHz = clockHz;
    }

    public string Name => "Atari CAS cassette deck";

    public bool HasTape
    {
        get
        {
            lock (_gate)
            {
                return _hasTape;
            }
        }
    }

    public bool IsPlaying => _isPlaying;

    public bool MotorOn => _motorOn();

    public string? TapeName
    {
        get
        {
            lock (_gate)
            {
                return _tapeName;
            }
        }
    }

    public string? Description
    {
        get
        {
            lock (_gate)
            {
                return _description;
            }
        }
    }

    public int BaudRate
    {
        get
        {
            lock (_gate)
            {
                return _baudRate;
            }
        }
    }

    public long TotalCycles
    {
        get
        {
            lock (_gate)
            {
                return _totalCycles;
            }
        }
    }

    public long ElapsedCycles
    {
        get
        {
            lock (_gate)
            {
                return _elapsedCycles;
            }
        }
    }

    public int PulseCount
    {
        get
        {
            lock (_gate)
            {
                return _pulses.Length;
            }
        }
    }

    public double ProgressPercent
    {
        get
        {
            lock (_gate)
            {
                if (_totalCycles <= 0)
                {
                    return 0.0;
                }

                return Math.Clamp(_elapsedCycles * 100.0 / _totalCycles, 0.0, 100.0);
            }
        }
    }

    public bool CurrentLevel
    {
        get
        {
            lock (_gate)
            {
                return _lastDrivenLevel;
            }
        }
    }

    public void Load(string name, ReadOnlySpan<byte> data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        CasPulse[] pulses = ParseCas(data, _clockHz, out string? description, out int lastBaudRate, out long totalCycles);

        lock (_gate)
        {
            _pulses = pulses;
            _hasTape = true;
            _tapeName = name;
            _description = description;
            _baudRate = lastBaudRate;
            _totalCycles = totalCycles;
            _elapsedCycles = 0;
            _pulseIndex = 0;
            _pulseCyclesRemaining = pulses.Length > 0 ? pulses[0].Cycles : 0;
            _isPlaying = false;
            DriveLineLocked(true);
        }
    }

    public bool Play()
    {
        lock (_gate)
        {
            if (!_hasTape)
            {
                return false;
            }

            if (_pulseIndex >= _pulses.Length)
            {
                _pulseIndex = 0;
                _pulseCyclesRemaining = _pulses.Length > 0 ? _pulses[0].Cycles : 0;
                _elapsedCycles = 0;
            }

            _isPlaying = true;
            if (_motorOn() && _pulses.Length > 0)
            {
                DriveLineLocked(_pulses[_pulseIndex].Level);
            }

            return true;
        }
    }

    public bool Stop()
    {
        lock (_gate)
        {
            if (!_hasTape)
            {
                return false;
            }

            _isPlaying = false;
            DriveLineLocked(true);
            return true;
        }
    }

    public bool Rewind()
    {
        lock (_gate)
        {
            if (!_hasTape)
            {
                return false;
            }

            _isPlaying = false;
            _pulseIndex = 0;
            _pulseCyclesRemaining = _pulses.Length > 0 ? _pulses[0].Cycles : 0;
            _elapsedCycles = 0;
            DriveLineLocked(true);
            return true;
        }
    }

    public bool Eject()
    {
        lock (_gate)
        {
            bool hadTape = _hasTape;
            _pulses = [];
            _hasTape = false;
            _tapeName = null;
            _description = null;
            _baudRate = DefaultBaudRate;
            _totalCycles = 0;
            _elapsedCycles = 0;
            _pulseIndex = 0;
            _pulseCyclesRemaining = 0;
            _isPlaying = false;
            DriveLineLocked(true);
            return hadTape;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _isPlaying = false;
            _pulseIndex = 0;
            _pulseCyclesRemaining = _pulses.Length > 0 ? _pulses[0].Cycles : 0;
            _elapsedCycles = 0;
            _lastDrivenLevel = true;
            _setSioDataIn(true);
        }
    }

    // perf-reviewed 2026-12-17: fast-path volatile _isPlaying check avoids lock/delegate overhead while tape is stopped; SetSioDataIn is called only on signal transitions.
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (!_isPlaying || cycles == 0)
        {
            return;
        }

        lock (_gate)
        {
            if (!_isPlaying || !_hasTape)
            {
                return;
            }

            if (!_motorOn())
            {
                DriveLineLocked(true);
                return;
            }

            if (_pulseIndex >= _pulses.Length)
            {
                _isPlaying = false;
                DriveLineLocked(true);
                return;
            }

            DriveLineLocked(_pulses[_pulseIndex].Level);

            long remaining = cycles;
            while (remaining > 0 && _pulseIndex < _pulses.Length)
            {
                if (remaining < _pulseCyclesRemaining)
                {
                    _pulseCyclesRemaining -= remaining;
                    _elapsedCycles += remaining;
                    return;
                }

                remaining -= _pulseCyclesRemaining;
                _elapsedCycles += _pulseCyclesRemaining;
                _pulseIndex++;

                if (_pulseIndex < _pulses.Length)
                {
                    _pulseCyclesRemaining = _pulses[_pulseIndex].Cycles;
                    DriveLineLocked(_pulses[_pulseIndex].Level);
                }
                else
                {
                    _pulseCyclesRemaining = 0;
                    _isPlaying = false;
                    DriveLineLocked(true);
                    return;
                }
            }
        }
    }

    private void DriveLineLocked(bool level)
    {
        if (_lastDrivenLevel == level)
        {
            return;
        }

        _lastDrivenLevel = level;
        _setSioDataIn(level);
    }

    private static CasPulse[] ParseCas(
        ReadOnlySpan<byte> data,
        int clockHz,
        out string? description,
        out int lastBaudRate,
        out long totalCycles)
    {
        if (data.Length < 8)
        {
            throw new InvalidDataException("CAS image is empty or truncated.");
        }

        if (!data[..4].SequenceEqual("FUJI"u8))
        {
            throw new InvalidDataException("CAS image must begin with a FUJI chunk.");
        }

        List<CasPulse> pulses = [];
        description = null;
        int currentBaud = DefaultBaudRate;
        double elapsedSeconds = 0.0;
        long emittedCycles = 0;

        int offset = 0;
        while (offset < data.Length)
        {
            if (offset + 8 > data.Length)
            {
                throw new InvalidDataException("Truncated CAS chunk header.");
            }

            ReadOnlySpan<byte> chunkId = data.Slice(offset, 4);
            int length = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 4, 2));
            int aux = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 6, 2));
            offset += 8;

            if (offset + length > data.Length)
            {
                throw new InvalidDataException("Truncated CAS chunk payload.");
            }

            ReadOnlySpan<byte> payload = data.Slice(offset, length);
            offset += length;

            if (chunkId.SequenceEqual("FUJI"u8))
            {
                if (description is null && length > 0)
                {
                    string text = Encoding.ASCII.GetString(payload).TrimEnd('\0');
                    if (text.Length > 0)
                    {
                        description = text;
                    }
                }
            }
            else if (chunkId.SequenceEqual("baud"u8))
            {
                int parsedBaud = aux > 0
                    ? aux
                    : (length == 2 ? BinaryPrimitives.ReadUInt16LittleEndian(payload) : 0);
                currentBaud = parsedBaud > 0 ? parsedBaud : DefaultBaudRate;
            }
            else if (chunkId.SequenceEqual("data"u8))
            {
                if (aux > 0)
                {
                    AddPulse(pulses, true, aux / 1000.0, clockHz, ref elapsedSeconds, ref emittedCycles);
                }

                double bitPeriod = 1.0 / currentBaud;
                for (int i = 0; i < payload.Length; i++)
                {
                    byte b = payload[i];
                    // 8N1 async serial frame: start bit (0), 8 data bits LSB first, stop bit (1).
                    AddPulse(pulses, false, bitPeriod, clockHz, ref elapsedSeconds, ref emittedCycles);
                    for (int bit = 0; bit < 8; bit++)
                    {
                        bool level = ((b >> bit) & 1) != 0;
                        AddPulse(pulses, level, bitPeriod, clockHz, ref elapsedSeconds, ref emittedCycles);
                    }

                    AddPulse(pulses, true, bitPeriod, clockHz, ref elapsedSeconds, ref emittedCycles);
                }
            }
            else if (chunkId.SequenceEqual("fsk "u8))
            {
                if ((length & 1) != 0)
                {
                    throw new InvalidDataException("CAS fsk chunk length must be even.");
                }

                if (aux > 0)
                {
                    AddPulse(pulses, true, aux / 1000.0, clockHz, ref elapsedSeconds, ref emittedCycles);
                }

                bool level = false;
                for (int i = 0; i < length; i += 2)
                {
                    ushort ticks100Us = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(i, 2));
                    if (ticks100Us > 0)
                    {
                        AddPulse(pulses, level, ticks100Us / 10_000.0, clockHz, ref elapsedSeconds, ref emittedCycles);
                    }

                    level = !level;
                }
            }
        }

        lastBaudRate = currentBaud;
        totalCycles = emittedCycles;
        return [.. pulses];
    }

    private static void AddPulse(
        List<CasPulse> pulses,
        bool level,
        double durationSeconds,
        int clockHz,
        ref double elapsedSeconds,
        ref long emittedCycles)
    {
        elapsedSeconds += durationSeconds;
        long targetTotalCycles = (long)Math.Round(elapsedSeconds * clockHz);
        long cycles = targetTotalCycles - emittedCycles;
        if (cycles <= 0)
        {
            return;
        }

        emittedCycles = targetTotalCycles;
        if (pulses.Count > 0 && pulses[^1].Level == level)
        {
            CasPulse last = pulses[^1];
            pulses[^1] = new CasPulse(level, last.Cycles + cycles);
        }
        else
        {
            pulses.Add(new CasPulse(level, cycles));
        }
    }
}

internal static class Atari800BusMotorExtensions
{
    public static Func<bool> SioMotorActiveAccessor(this Atari800Bus bus) => () => bus.SioMotorActive;
}
