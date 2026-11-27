using System.Buffers.Binary;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>
/// ZX Spectrum .tap and .tzx cassette deck converting blocks into exact Z80 T-state square-wave pulses.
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
    public const int TStatesPerMillisecond = 3_500;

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

    public static bool IsTzx(ReadOnlySpan<byte> data) =>
        data.Length >= 10
        && data[0] == (byte)'Z'
        && data[1] == (byte)'X'
        && data[2] == (byte)'T'
        && data[3] == (byte)'a'
        && data[4] == (byte)'p'
        && data[5] == (byte)'e'
        && data[6] == (byte)'!'
        && data[7] == 0x1A;

    public void Load(string name, ReadOnlySpan<byte> data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (data.IsEmpty)
        {
            throw new InvalidDataException("Tape image cannot be empty.");
        }

        int[] pulses;
        long totalTStates;
        if (IsTzx(data))
        {
            ParseTzx(data, out pulses, out totalTStates);
        }
        else
        {
            ParseTap(data, out pulses, out totalTStates);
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

    private static void ParseTap(ReadOnlySpan<byte> data, out int[] pulses, out long totalTStates)
    {
        int totalPulses = 0;
        totalTStates = 0;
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

        pulses = new int[totalPulses];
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
    }

    private static void ParseTzx(ReadOnlySpan<byte> data, out int[] pulses, out long totalTStates)
    {
        PulseBuffer acc = new(4096);
        Stack<(int StartIndex, int RepeatCount)> loops = new();
        int offset = 10;

        while (offset < data.Length)
        {
            byte blockId = data[offset++];
            switch (blockId)
            {
                case 0x10: // Standard Speed Data Block
                {
                    if (offset + 4 > data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x10 block header.");
                    }

                    int pauseMs = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));
                    int blockLen = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 2, 2));
                    offset += 4;
                    if (offset + blockLen > data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x10 block payload.");
                    }

                    ReadOnlySpan<byte> blockData = data.Slice(offset, blockLen);
                    offset += blockLen;

                    if (blockLen > 0)
                    {
                        int pilotCount = (blockData[0] & 0x80) == 0 ? HeaderPilotPulses : DataPilotPulses;
                        acc.AddRepeated(PilotPulseTStates, pilotCount);
                        acc.Add(SyncFirstTStates);
                        acc.Add(SyncSecondTStates);
                        EmitDataBytes(ref acc, blockData, ZeroBitPulseTStates, OneBitPulseTStates, usedBitsInLastByte: 8);
                    }

                    if (pauseMs > 0)
                    {
                        acc.Add(pauseMs * TStatesPerMillisecond);
                    }

                    break;
                }

                case 0x11: // Turbo Speed Data Block
                {
                    if (offset + 18 > data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x11 block header.");
                    }

                    int pilotLen = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));
                    int sync1Len = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 2, 2));
                    int sync2Len = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 4, 2));
                    int zeroLen = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 6, 2));
                    int oneLen = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 8, 2));
                    int pilotCount = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 10, 2));
                    byte usedBits = data[offset + 12];
                    int pauseMs = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 13, 2));
                    int dataLen = data[offset + 15] | (data[offset + 16] << 8) | (data[offset + 17] << 16);
                    offset += 18;
                    if (offset + dataLen > data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x11 block payload.");
                    }

                    ReadOnlySpan<byte> blockData = data.Slice(offset, dataLen);
                    offset += dataLen;

                    acc.AddRepeated(pilotLen, pilotCount);
                    acc.Add(sync1Len);
                    acc.Add(sync2Len);
                    EmitDataBytes(ref acc, blockData, zeroLen, oneLen, usedBits);
                    if (pauseMs > 0)
                    {
                        acc.Add(pauseMs * TStatesPerMillisecond);
                    }

                    break;
                }

                case 0x12: // Pure Tone
                {
                    if (offset + 4 > data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x12 block.");
                    }

                    int pulseLen = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));
                    int pulseCount = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 2, 2));
                    offset += 4;
                    acc.AddRepeated(pulseLen, pulseCount);
                    break;
                }

                case 0x13: // Pulse Sequence
                {
                    if (offset >= data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x13 block.");
                    }

                    int count = data[offset++];
                    if (offset + (count * 2) > data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x13 pulse sequence.");
                    }

                    for (int i = 0; i < count; i++)
                    {
                        int pulseLen = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + (i * 2), 2));
                        acc.Add(pulseLen);
                    }

                    offset += count * 2;
                    break;
                }

                case 0x14: // Pure Data Block
                {
                    if (offset + 10 > data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x14 block header.");
                    }

                    int zeroLen = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));
                    int oneLen = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 2, 2));
                    byte usedBits = data[offset + 4];
                    int pauseMs = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 5, 2));
                    int dataLen = data[offset + 7] | (data[offset + 8] << 8) | (data[offset + 9] << 16);
                    offset += 10;
                    if (offset + dataLen > data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x14 block payload.");
                    }

                    ReadOnlySpan<byte> blockData = data.Slice(offset, dataLen);
                    offset += dataLen;

                    EmitDataBytes(ref acc, blockData, zeroLen, oneLen, usedBits);
                    if (pauseMs > 0)
                    {
                        acc.Add(pauseMs * TStatesPerMillisecond);
                    }

                    break;
                }

                case 0x20: // Pause (silence) or 'Stop the Tape'
                {
                    if (offset + 2 > data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x20 pause block.");
                    }

                    int pauseMs = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));
                    offset += 2;
                    if (pauseMs > 0)
                    {
                        acc.Add(pauseMs * TStatesPerMillisecond);
                    }

                    break;
                }

                case 0x21: // Group Start
                {
                    if (offset >= data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x21 group block.");
                    }

                    int len = data[offset++];
                    if (offset + len > data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x21 group name.");
                    }

                    offset += len;
                    break;
                }

                case 0x22: // Group End
                    break;

                case 0x24: // Loop Start
                {
                    if (offset + 2 > data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x24 loop block.");
                    }

                    int repeatCount = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));
                    offset += 2;
                    loops.Push((acc.Count, repeatCount));
                    break;
                }

                case 0x25: // Loop End
                {
                    if (loops.Count == 0)
                    {
                        throw new InvalidDataException("Unmatched TZX 0x25 loop end block.");
                    }

                    (int startIdx, int repeatCount) = loops.Pop();
                    if (repeatCount == 0)
                    {
                        acc.Truncate(startIdx);
                    }
                    else if (repeatCount > 1)
                    {
                        acc.RepeatSlice(startIdx, repeatCount - 1);
                    }

                    break;
                }

                case 0x30: // Text Description
                {
                    if (offset >= data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x30 text block.");
                    }

                    int len = data[offset++];
                    if (offset + len > data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x30 text payload.");
                    }

                    offset += len;
                    break;
                }

                case 0x31: // Message Block
                {
                    if (offset + 2 > data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x31 message block.");
                    }

                    int len = data[offset + 1];
                    offset += 2;
                    if (offset + len > data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x31 message payload.");
                    }

                    offset += len;
                    break;
                }

                case 0x32: // Archive Info
                {
                    if (offset + 2 > data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x32 archive info block.");
                    }

                    int len = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));
                    offset += 2;
                    if (offset + len > data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x32 archive info payload.");
                    }

                    offset += len;
                    break;
                }

                case 0x33: // Hardware Type
                {
                    if (offset >= data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x33 hardware type block.");
                    }

                    int count = data[offset++];
                    int byteLen = count * 3;
                    if (offset + byteLen > data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x33 hardware entries.");
                    }

                    offset += byteLen;
                    break;
                }

                case 0x35: // Custom Info Block
                {
                    if (offset + 20 > data.Length)
                    {
                        throw new InvalidDataException("Truncated TZX 0x35 custom info block.");
                    }

                    uint len = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset + 16, 4));
                    offset += 20;
                    if (len > (uint)(data.Length - offset))
                    {
                        throw new InvalidDataException("Truncated TZX 0x35 custom info payload.");
                    }

                    offset += (int)len;
                    break;
                }

                default:
                    throw new InvalidDataException($"Unsupported TZX block ID: 0x{blockId:X2}.");
            }
        }

        if (acc.Count == 0)
        {
            throw new InvalidDataException("TZX image contains no playable pulse data.");
        }

        pulses = acc.ToArray();
        totalTStates = acc.TotalTStates;
    }

    private static void EmitDataBytes(ref PulseBuffer acc, ReadOnlySpan<byte> data, int zeroLen, int oneLen, byte usedBitsInLastByte)
    {
        if (data.IsEmpty)
        {
            return;
        }

        int lastByteBits = usedBitsInLastByte == 0 ? 8 : Math.Clamp((int)usedBitsInLastByte, 1, 8);
        int lastIndex = data.Length - 1;
        acc.EnsureCapacity(acc.Count + (data.Length * 16));

        for (int i = 0; i < data.Length; i++)
        {
            byte b = data[i];
            int bits = i == lastIndex ? lastByteBits : 8;
            for (int bit = 0; bit < bits; bit++)
            {
                int pulseLen = (b & (0x80 >> bit)) != 0 ? oneLen : zeroLen;
                acc.Add(pulseLen);
                acc.Add(pulseLen);
            }
        }
    }

    private struct PulseBuffer(int initialCapacity)
    {
        private int[] _items = new int[initialCapacity];
        private int _count = 0;
        private long _totalTStates = 0;

        public readonly int Count => _count;

        public readonly long TotalTStates => _totalTStates;

        public void EnsureCapacity(int required)
        {
            if (required <= _items.Length)
            {
                return;
            }

            int next = _items.Length;
            while (next < required)
            {
                next *= 2;
            }

            Array.Resize(ref _items, next);
        }

        public void Add(int pulseTStates)
        {
            if (pulseTStates <= 0)
            {
                return;
            }

            EnsureCapacity(_count + 1);
            _items[_count++] = pulseTStates;
            _totalTStates += pulseTStates;
        }

        public void AddRepeated(int pulseTStates, int count)
        {
            if (pulseTStates <= 0 || count <= 0)
            {
                return;
            }

            EnsureCapacity(_count + count);
            _items.AsSpan(_count, count).Fill(pulseTStates);
            _count += count;
            _totalTStates += (long)pulseTStates * count;
        }

        public void RepeatSlice(int startIndex, int extraIterations)
        {
            int sliceLen = _count - startIndex;
            if (sliceLen <= 0 || extraIterations <= 0)
            {
                return;
            }

            long sliceSum = 0;
            for (int i = 0; i < sliceLen; i++)
            {
                sliceSum += _items[startIndex + i];
            }

            EnsureCapacity(_count + (sliceLen * extraIterations));
            for (int iter = 0; iter < extraIterations; iter++)
            {
                Array.Copy(_items, startIndex, _items, _count, sliceLen);
                _count += sliceLen;
            }

            _totalTStates += sliceSum * extraIterations;
        }

        public void Truncate(int newCount)
        {
            if (newCount >= _count)
            {
                return;
            }

            for (int i = newCount; i < _count; i++)
            {
                _totalTStates -= _items[i];
            }

            _count = newCount;
        }

        public readonly int[] ToArray()
        {
            int[] result = new int[_count];
            Array.Copy(_items, result, _count);
            return result;
        }
    }
}
