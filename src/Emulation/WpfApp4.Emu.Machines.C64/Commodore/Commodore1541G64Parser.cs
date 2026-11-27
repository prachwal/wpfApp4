using System.Buffers.Binary;

namespace WpfApp4.Emu.Machines.Commodore;

/// <summary>Reads the single-sided GCR-1541 G64 track table into raw rotating tracks.</summary>
public static class Commodore1541G64Parser
{
    private const int HeaderSize = 12;
    private const int Maximum1541TrackSlots = 84;

    public sealed class DiskImage(IReadOnlyList<Commodore1541Track?> tracks, int maximumTrackBytes)
    {
        public IReadOnlyList<Commodore1541Track?> Tracks { get; } = tracks;
        public int MaximumTrackBytes { get; } = maximumTrackBytes;
        private readonly byte[]? _sourceImage;
        private readonly uint[]? _trackOffsets;

        internal DiskImage(IReadOnlyList<Commodore1541Track?> tracks, int maximumTrackBytes, byte[] sourceImage, uint[] trackOffsets)
            : this(tracks, maximumTrackBytes)
        {
            _sourceImage = sourceImage;
            _trackOffsets = trackOffsets;
        }

        public bool TrySerializeModifiedTracks(out byte[] image)
        {
            image = [];
            if (_sourceImage is null || _trackOffsets is null || !Tracks.Any(static track => track?.IsModified == true)) return false;

            image = _sourceImage.ToArray();
            for (var index = 0; index < Tracks.Count; index++)
            {
                var track = Tracks[index];
                var offset = _trackOffsets[index];
                if (track?.IsModified != true || offset == 0) continue;
                var length = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan((int)offset, 2));
                if (length != track.Data.Length)
                    throw new InvalidOperationException("Modified G64 track length no longer matches its stored block.");
                if (_trackOffsets.Count(candidate => candidate == offset) == 1)
                {
                    track.Data.Span.CopyTo(image.AsSpan((int)offset + 2, length));
                    continue;
                }

                var appendedOffset = image.Length;
                Array.Resize(ref image, checked(image.Length + sizeof(ushort) + length));
                BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(HeaderSize + (index * sizeof(uint)), sizeof(uint)), (uint)appendedOffset);
                BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(appendedOffset, sizeof(ushort)), length);
                track.Data.Span.CopyTo(image.AsSpan(appendedOffset + sizeof(ushort), length));
            }

            return true;
        }
    }

    public static DiskImage Parse(ReadOnlySpan<byte> image)
    {
        if (image.Length < HeaderSize || !image[..8].SequenceEqual("GCR-1541"u8))
            throw new InvalidDataException("Invalid G64 header.");
        if (image[8] != 0) throw new InvalidDataException("Unsupported G64 version.");

        var trackCount = image[9];
        var maximumTrackBytes = BinaryPrimitives.ReadUInt16LittleEndian(image.Slice(10, 2));
        if (trackCount is 0 or > Maximum1541TrackSlots || maximumTrackBytes == 0)
            throw new InvalidDataException("Invalid G64 track geometry.");

        var trackTableOffset = HeaderSize;
        var speedTableOffset = checked(trackTableOffset + trackCount * sizeof(uint));
        var tablesEnd = checked(speedTableOffset + trackCount * sizeof(uint));
        if (tablesEnd > image.Length) throw new InvalidDataException("Truncated G64 track tables.");

        var packedSpeedLength = (maximumTrackBytes + 3) / 4;
        var tracks = new Commodore1541Track?[trackCount];
        var trackOffsets = new uint[trackCount];
        for (var index = 0; index < trackCount; index++)
        {
            var trackOffset = ReadOffset(image, trackTableOffset + index * sizeof(uint));
            trackOffsets[index] = trackOffset;
            var speedEntry = ReadOffset(image, speedTableOffset + index * sizeof(uint));
            byte[]? speedMap = null;
            byte speedZone = 0;

            if (speedEntry <= 3)
                speedZone = (byte)speedEntry;
            else
            {
                ValidateRange(speedEntry, packedSpeedLength, image.Length, tablesEnd, "G64 speed map");
                speedMap = image.Slice((int)speedEntry, packedSpeedLength).ToArray();
            }

            if (trackOffset == 0) continue;
            ValidateRange(trackOffset, 2, image.Length, tablesEnd, "G64 track block");
            var trackLength = BinaryPrimitives.ReadUInt16LittleEndian(image.Slice((int)trackOffset, 2));
            if (trackLength == 0 || trackLength > maximumTrackBytes)
                throw new InvalidDataException("Invalid G64 stored track length.");
            ValidateRange(trackOffset + 2, trackLength, image.Length, tablesEnd, "G64 track data");
            tracks[index] = new Commodore1541Track(image.Slice((int)trackOffset + 2, trackLength), speedZone, speedMap);
        }

        return new DiskImage(tracks, maximumTrackBytes, image.ToArray(), trackOffsets);
    }

    private static uint ReadOffset(ReadOnlySpan<byte> image, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(image.Slice(offset, 4));

    private static void ValidateRange(uint offset, int length, int imageLength, int minimumOffset, string description)
    {
        if (offset < minimumOffset || (ulong)offset + (uint)length > (uint)imageLength)
            throw new InvalidDataException($"Invalid {description} bounds.");
    }
}
