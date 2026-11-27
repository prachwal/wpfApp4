using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>
/// ZX Spectrum .tap cassette deck converting blocks into exact Z80 T-state square-wave pulses.
/// </summary>
public sealed class ZxTapeDeck : IDevice
{
    public const int PilotPulseTStates = 2168;
    public const int HeaderPilotPulses = 8063;
    public const int DataPilotPulses = 3223;
    public const int SyncFirstTStates = 667;
    public const int SyncSecondTStates = 735;
    public const int ZeroBitPulseTStates = 855;
    public const int OneBitPulseTStates = 1710;
    public const int BlockPauseTStates = 3_500_000;

    private readonly Lock _gate = new();
    private int[] _pulses = [];
    private int _pulseIndex;
    private int _pulseRemaining;
    private long _totalTStates;
    private long _elapsedTStates;
    private volatile bool _isPlaying;
    private volatile bool _earLevel;
    private string? _tapeName;

    public string Name => "ZX Tape Deck";

    public bool HasTape
    {
        get
        {
            lock (_gate)
            {
                return _pulses.Length > 0;
            }
        }
    }

    public bool IsPlaying => _isPlaying;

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

    public bool EarLevel => _earLevel;

    public double ProgressPercent
    {
        get
        {
            lock (_gate)
            {
                if (_totalTStates <= 0)
                {
                    return 0.0;
                }

                return Math.Clamp(_elapsedTStates * 100.0 / _totalTStates, 0.0, 100.0);
            }
        }
    }

    public void Load(string name, ReadOnlySpan<byte> data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (data.IsEmpty)
        {
            throw new InvalidDataException("TAP image cannot be empty.");
        }

        int totalPulses = 0;
        long totalTStates = 0;
        int offset = 0;

        while (offset < data.Length)
        {
            if (offset + 2 > data.Length)
            {
                throw new InvalidDataException("Truncated TAP block length header.");
            }

            int blockLength = data[offset] | (data[offset + 1] << 8);
            offset += 2;
            if (offset + blockLength > data.Length)
            {
                throw new InvalidDataException("Truncated TAP block payload.");
            }

            if (blockLength > 0)
            {
                int pilotPulses = (data[offset] & 0x80) == 0 ? HeaderPilotPulses : DataPilotPulses;
                totalPulses += pilotPulses + 2 + (blockLength * 16) + 1;

                totalTStates += (long)pilotPulses * PilotPulseTStates + SyncFirstTStates + SyncSecondTStates + BlockPauseTStates;
                for (int i = 0; i < blockLength; i++)
                {
                    byte b = data[offset + i];
                    for (int bit = 0; bit < 8; bit++)
                    {
                        totalTStates += ((b & (1 << bit)) != 0 ? OneBitPulseTStates : ZeroBitPulseTStates) * 2;
                    }
                }
            }

            offset += blockLength;
        }

        if (totalPulses == 0)
        {
            throw new InvalidDataException("TAP image contains no data blocks.");
        }

        int[] pulses = new int[totalPulses];
        int writeIndex = 0;
        offset = 0;

        while (offset < data.Length)
        {
            int blockLength = data[offset] | (data[offset + 1] << 8);
            offset += 2;

            if (blockLength > 0)
            {
                int pilotPulses = (data[offset] & 0x80) == 0 ? HeaderPilotPulses : DataPilotPulses;
                for (int p = 0; p < pilotPulses; p++)
                {
                    pulses[writeIndex++] = PilotPulseTStates;
                }

                pulses[writeIndex++] = SyncFirstTStates;
                pulses[writeIndex++] = SyncSecondTStates;

                for (int i = 0; i < blockLength; i++)
                {
                    byte b = data[offset + i];
                    for (int bit = 7; bit >= 0; bit--)
                    {
                        int pulseLen = (b & (1 << bit)) != 0 ? OneBitPulseTStates : ZeroBitPulseTStates;
                        pulses[writeIndex++] = pulseLen;
                        pulses[writeIndex++] = pulseLen;
                    }
                }

                pulses[writeIndex++] = BlockPauseTStates;
            }

            offset += blockLength;
        }

        lock (_gate)
        {
            _pulses = pulses;
            _tapeName = name;
            _totalTStates = totalTStates;
            _pulseIndex = 0;
            _pulseRemaining = pulses[0];
            _elapsedTStates = 0;
            _isPlaying = false;
            _earLevel = false;
        }
    }

    public void Play()
    {
        lock (_gate)
        {
            if (_pulses.Length == 0)
            {
                return;
            }

            if (_pulseIndex >= _pulses.Length)
            {
                _pulseIndex = 0;
                _pulseRemaining = _pulses[0];
                _elapsedTStates = 0;
                _earLevel = false;
            }

            _isPlaying = true;
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _isPlaying = false;
            _earLevel = false;
        }
    }

    public void Rewind()
    {
        lock (_gate)
        {
            _isPlaying = false;
            _earLevel = false;
            _pulseIndex = 0;
            _pulseRemaining = _pulses.Length > 0 ? _pulses[0] : 0;
            _elapsedTStates = 0;
        }
    }

    public void Eject()
    {
        lock (_gate)
        {
            _pulses = [];
            _tapeName = null;
            _totalTStates = 0;
            _elapsedTStates = 0;
            _pulseIndex = 0;
            _pulseRemaining = 0;
            _isPlaying = false;
            _earLevel = false;
        }
    }

    public void Reset() => Rewind();

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (!_isPlaying || cycles == 0)
        {
            return;
        }

        lock (_gate)
        {
            if (!_isPlaying || _pulses.Length == 0)
            {
                return;
            }

            long remaining = cycles;
            while (remaining > 0 && _pulseIndex < _pulses.Length)
            {
                if (remaining < _pulseRemaining)
                {
                    _pulseRemaining -= (int)remaining;
                    _elapsedTStates += remaining;
                    return;
                }

                remaining -= _pulseRemaining;
                _elapsedTStates += _pulseRemaining;
                _earLevel = !_earLevel;
                _pulseIndex++;

                if (_pulseIndex < _pulses.Length)
                {
                    _pulseRemaining = _pulses[_pulseIndex];
                }
                else
                {
                    _pulseRemaining = 0;
                    _isPlaying = false;
                    _earLevel = false;
                    return;
                }
            }
        }
    }
}
