using System.Buffers.Binary;

namespace WpfApp4.Emu.Machines.Amiga;

/// <summary>
/// Parses UAE extended ADF floppy images (<c>UAE--ADF</c> EXT1 and <c>UAE-1ADF</c> EXT2),
/// supporting mixed AmigaDOS sector tracks and variable-length raw MFM tracks.
/// </summary>
internal sealed class AmigaExtendedDisk
{
    public const int MaxTracks = 160;
    public const int MaxTrackBytesLimit = 65536;
    private static ReadOnlySpan<byte> MagicExt1 => "UAE--ADF"u8;
    private static ReadOnlySpan<byte> MagicExt2 => "UAE-1ADF"u8;

    internal readonly record struct TrackDescriptor(bool IsRawMfm, int TrackWords, int DataOffset, int DataLength, ushort SyncWord);

    private readonly TrackDescriptor[] _tracks;

    private AmigaExtendedDisk(byte[] rawData, TrackDescriptor[] tracks, int maxTrackBytes)
    {
        RawData = rawData;
        _tracks = tracks;
        MaxTrackBytes = maxTrackBytes;
    }

    public byte[] RawData { get; }
    public int MaxTrackBytes { get; }

    public static bool IsExtendedAdf(ReadOnlySpan<byte> data) =>
        data.Length >= 8 && (data[..8].SequenceEqual(MagicExt1) || data[..8].SequenceEqual(MagicExt2));

    public static AmigaExtendedDisk Parse(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length >= 8 && data.AsSpan(0, 8).SequenceEqual(MagicExt1))
            return ParseExt1(data);
        if (data.Length >= 12 && data.AsSpan(0, 8).SequenceEqual(MagicExt2))
            return ParseExt2(data);
        throw new InvalidDataException("Not an extended UAE ADF image.");
    }

    public int TrackWords(int track) =>
        (uint)track < (uint)_tracks.Length ? _tracks[track].TrackWords : AmigaMfm.TrackWords;

    public void EncodeTrack(int track, Span<byte> destination)
    {
        if ((uint)track >= (uint)_tracks.Length)
        {
            destination.Slice(0, AmigaMfm.TrackBytes).Clear();
            return;
        }

        TrackDescriptor desc = _tracks[track];
        int bytes = desc.TrackWords * 2;
        Span<byte> target = destination.Slice(0, bytes);
        if (desc.DataLength == 0)
        {
            target.Clear();
            return;
        }

        ReadOnlySpan<byte> payload = RawData.AsSpan(desc.DataOffset, desc.DataLength);
        if (!desc.IsRawMfm)
        {
            if (payload.Length != AmigaMfm.SectorsPerTrack * AmigaMfm.SectorBytes)
                throw new InvalidDataException($"AmigaDOS track {track} in extended ADF must be 5632 bytes.");
            AmigaMfm.EncodeTrackSectors(payload, track, target);
            return;
        }

        int copyBytes = Math.Min(bytes, payload.Length);
        payload.Slice(0, copyBytes).CopyTo(target);
        if (copyBytes < bytes) target.Slice(copyBytes).Clear();
    }

    private static AmigaExtendedDisk ParseExt1(byte[] data)
    {
        const int tableOffset = 8;
        const int headerSize = tableOffset + MaxTracks * 4; // 648
        if (data.Length < headerSize)
            throw new InvalidDataException("Truncated UAE--ADF header.");

        TrackDescriptor[] tracks = new TrackDescriptor[MaxTracks];
        int payloadOffset = headerSize;
        int maxTrackBytes = AmigaMfm.TrackBytes;

        for (int i = 0; i < MaxTracks; i++)
        {
            int entry = tableOffset + i * 4;
            ushort sync = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(entry, 2));
            ushort len = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(entry + 2, 2));
            if (payloadOffset + len > data.Length)
                throw new InvalidDataException($"Truncated UAE--ADF track {i} payload.");

            bool isRaw = sync != 0;
            int trackWords;
            if (!isRaw)
            {
                if (len != 0 && len != AmigaMfm.SectorsPerTrack * AmigaMfm.SectorBytes)
                    throw new InvalidDataException($"UAE--ADF AmigaDOS track {i} has unexpected length {len}.");
                trackWords = AmigaMfm.TrackWords;
            }
            else
            {
                trackWords = len > 0 ? Math.Max(1, (len + 1) / 2) : AmigaMfm.TrackWords;
            }

            tracks[i] = new TrackDescriptor(isRaw, trackWords, payloadOffset, len, sync);
            payloadOffset += len;
            maxTrackBytes = Math.Max(maxTrackBytes, trackWords * 2);
        }

        return new AmigaExtendedDisk(data, tracks, maxTrackBytes);
    }

    private static AmigaExtendedDisk ParseExt2(byte[] data)
    {
        int trackCount = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(10, 2));
        if (trackCount == 0 || trackCount > 168)
            throw new InvalidDataException($"Invalid UAE-1ADF track count {trackCount}.");

        int tableOffset = 12;
        int headerSize = tableOffset + trackCount * 12;
        if (data.Length < headerSize)
            throw new InvalidDataException("Truncated UAE-1ADF track table.");

        TrackDescriptor[] tracks = new TrackDescriptor[MaxTracks];
        for (int i = 0; i < MaxTracks; i++)
            tracks[i] = new TrackDescriptor(false, AmigaMfm.TrackWords, 0, 0, 0);

        int payloadOffset = headerSize;
        int maxTrackBytes = AmigaMfm.TrackBytes;

        for (int i = 0; i < trackCount; i++)
        {
            int entry = tableOffset + i * 12;
            ushort typeWord = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(entry + 2, 2));
            uint availableBytes = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(entry + 4, 4));
            uint trackBits = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(entry + 8, 4));

            if ((availableBytes & 1) != 0 || availableBytes > MaxTrackBytesLimit)
                throw new InvalidDataException($"UAE-1ADF track {i} has invalid buffer size {availableBytes}.");
            if ((long)payloadOffset + availableBytes > data.Length)
                throw new InvalidDataException($"Truncated UAE-1ADF track {i} payload.");

            int type = typeWord & 0xFF;
            if (i < MaxTracks)
            {
                if (type == 0)
                {
                    if (availableBytes != 0 && availableBytes != AmigaMfm.SectorsPerTrack * AmigaMfm.SectorBytes)
                        throw new InvalidDataException($"UAE-1ADF AmigaDOS track {i} has unexpected length {availableBytes}.");
                    tracks[i] = new TrackDescriptor(false, AmigaMfm.TrackWords, payloadOffset, (int)availableBytes, 0);
                }
                else if (type == 1)
                {
                    if (trackBits > (uint)(MaxTrackBytesLimit * 8))
                        throw new InvalidDataException($"UAE-1ADF raw track {i} exceeds maximum supported size.");
                    int byteLen = trackBits > 0 ? Math.Min((int)availableBytes, (int)((trackBits + 7) / 8)) : 0;
                    int trackWords = trackBits > 0 ? Math.Max(1, (int)((trackBits + 15) / 16)) : AmigaMfm.TrackWords;
                    if (trackWords * 2 > MaxTrackBytesLimit)
                        throw new InvalidDataException($"UAE-1ADF raw track {i} exceeds maximum supported size.");
                    tracks[i] = new TrackDescriptor(true, trackWords, payloadOffset, byteLen, 0);
                    maxTrackBytes = Math.Max(maxTrackBytes, trackWords * 2);
                }
                else
                {
                    throw new NotSupportedException($"UAE-1ADF track type {type} is not supported.");
                }
            }

            payloadOffset += (int)availableBytes;
        }

        return new AmigaExtendedDisk(data, tracks, maxTrackBytes);
    }
}
