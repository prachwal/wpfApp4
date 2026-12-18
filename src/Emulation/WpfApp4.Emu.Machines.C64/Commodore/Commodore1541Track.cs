namespace WpfApp4.Emu.Machines.Commodore;

public sealed record Commodore1541TrackState(byte[] Data, byte SpeedZone, byte[]? PackedSpeedZones, int BitPosition, bool Modified);

/// <summary>A rotating raw 1541 track with one speed zone per bitcell.</summary>
public sealed class Commodore1541Track
{
    private readonly byte[] _data;
    private readonly byte[]? _packedSpeedZones;
    private readonly byte _constantSpeedZone;

    public Commodore1541Track(ReadOnlySpan<byte> data, byte speedZone)
        : this(data, speedZone, null)
    {
    }

    internal Commodore1541Track(ReadOnlySpan<byte> data, byte speedZone, byte[]? packedSpeedZones)
    {
        if (data.IsEmpty) throw new ArgumentException("A track must contain at least one byte.", nameof(data));
        if (speedZone > 3) throw new ArgumentOutOfRangeException(nameof(speedZone));
        _data = data.ToArray();
        _constantSpeedZone = speedZone;
        _packedSpeedZones = packedSpeedZones?.ToArray();
        if (_packedSpeedZones is not null && _packedSpeedZones.Length < (_data.Length + 3) / 4)
            throw new ArgumentException("Packed speed map is too short for this track.", nameof(packedSpeedZones));
    }

    public ReadOnlyMemory<byte> Data => _data;
    public int BitLength => checked(_data.Length * 8);
    public int BitPosition { get; private set; }
    public bool IsModified { get; private set; }
    public byte? ConstantSpeedZone => _packedSpeedZones is null ? _constantSpeedZone : null;

    internal Commodore1541TrackState CaptureState() => new((byte[])_data.Clone(), _constantSpeedZone,
        _packedSpeedZones?.ToArray(), BitPosition, IsModified);

    internal static Commodore1541Track RestoreState(Commodore1541TrackState state)
    {
        Commodore1541Track track = new(state.Data, state.SpeedZone, state.PackedSpeedZones);
        if (state.BitPosition < 0 || state.BitPosition >= track.BitLength) throw new InvalidDataException("Invalid track position.");
        track.BitPosition = state.BitPosition;
        track.IsModified = state.Modified;
        return track;
    }

    public bool ReadBit()
    {
        var value = ReadBitAt(BitPosition);
        BitPosition = BitPosition + 1 == BitLength ? 0 : BitPosition + 1;
        return value;
    }

    public void WriteBit(bool fluxTransition)
    {
        var byteIndex = BitPosition >> 3;
        var mask = (byte)(0x80 >> (BitPosition & 7));
        var wasTransition = (_data[byteIndex] & mask) != 0;
        if (fluxTransition != wasTransition)
        {
            if (fluxTransition) _data[byteIndex] |= mask;
            else _data[byteIndex] &= (byte)~mask;
            IsModified = true;
        }
        BitPosition = BitPosition + 1 == BitLength ? 0 : BitPosition + 1;
    }

    public bool ReadBitAt(int bitPosition)
    {
        var normalized = ((bitPosition % BitLength) + BitLength) % BitLength;
        var value = _data[normalized >> 3];
        return (value & (0x80 >> (normalized & 7))) != 0;
    }

    public void AdvanceBits(long count) => BitPosition = (int)(((BitPosition + count) % BitLength + BitLength) % BitLength);

    public byte GetSpeedZoneAtBit(int bitPosition)
    {
        var normalized = ((bitPosition % BitLength) + BitLength) % BitLength;
        if (_packedSpeedZones is null) return _constantSpeedZone;
        var byteIndex = normalized >> 3;
        var packed = _packedSpeedZones[byteIndex >> 2];
        return (byte)((packed >> ((byteIndex & 3) * 2)) & 0x03);
    }
}
