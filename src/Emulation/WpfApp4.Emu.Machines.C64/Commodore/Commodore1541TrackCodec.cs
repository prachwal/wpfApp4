namespace WpfApp4.Emu.Machines.Commodore;

/// <summary>Builds and reads standard 1541 GCR tracks from sector-based D64 images.</summary>
public static class Commodore1541TrackCodec
{
    public readonly record struct TrackGeometry(int Sectors, int BytesPerRevolution, int SpeedZone);

    private const int SyncLength = 5;
    private const int HeaderGapLength = 9;
    private const int EncodedHeaderLength = 10;
    private const int EncodedDataLength = 325;
    private const int EncodedSectorLength = SyncLength + EncodedHeaderLength + HeaderGapLength + SyncLength + EncodedDataLength;

    public static TrackGeometry GetGeometry(int track) => track switch
    {
        >= 1 and <= 17 => new(21, 7692, 3),
        >= 18 and <= 24 => new(19, 7142, 2),
        >= 25 and <= 30 => new(18, 6666, 1),
        >= 31 and <= 40 => new(17, 6250, 0),
        _ => throw new ArgumentOutOfRangeException(nameof(track))
    };

    public static byte[] EncodeTrack(D64Image image, int track) => EncodeTrack(image, track, track, image.DiskId);

    internal static byte[] EncodeTrack(D64Image image, int track, int logicalTrack, (byte Id1, byte Id2) diskId)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(track, image.Tracks);

        var geometry = GetGeometry(track);
        var trackData = new byte[geometry.BytesPerRevolution];
        var gapBytes = geometry.BytesPerRevolution - (geometry.Sectors * EncodedSectorLength);
        var gapPerSector = gapBytes / geometry.Sectors;
        var extraGapBytes = gapBytes % geometry.Sectors;
        var offset = 0;
        Span<byte> header = stackalloc byte[8];
        Span<byte> block = stackalloc byte[D64Image.SectorSize + 4];

        for (var sector = 0; sector < geometry.Sectors; sector++)
        {
            Fill(trackData, ref offset, 0xFF, SyncLength);
            header[0] = 0x08;
            header[1] = (byte)(sector ^ logicalTrack ^ diskId.Id2 ^ diskId.Id1);
            header[2] = (byte)sector;
            header[3] = (byte)logicalTrack;
            header[4] = diskId.Id2;
            header[5] = diskId.Id1;
            header[6] = 0x0F;
            header[7] = 0x0F;
            Write(trackData, ref offset, Commodore1541Gcr.Encode(header));
            Fill(trackData, ref offset, 0x55, HeaderGapLength);
            Fill(trackData, ref offset, 0xFF, SyncLength);

            var data = image.ReadSector(track, sector);
            block[0] = 0x07;
            data.CopyTo(block[1..]);
            byte checksum = 0;
            foreach (var value in data) checksum ^= value;
            block[^3] = checksum;
            block[^2] = 0;
            block[^1] = 0;
            Write(trackData, ref offset, Commodore1541Gcr.Encode(block));

            Fill(trackData, ref offset, 0x55, gapPerSector + (sector < extraGapBytes ? 1 : 0));
        }

        return trackData;
    }

    public static Commodore1541Track EncodeTrackForDrive(D64Image image, int track)
    {
        var geometry = GetGeometry(track);
        return new Commodore1541Track(EncodeTrack(image, track), (byte)geometry.SpeedZone);
    }

    public static byte[][] DecodeTrack(ReadOnlySpan<byte> trackData, int track)
        => DecodeTrack(trackData, track, validateGapBytes: true);

    public static byte[][] DecodeTrackSectors(ReadOnlySpan<byte> trackData, int track) => DecodeTrackSectors(trackData, track, track);

    internal static byte[][] DecodeTrackSectors(ReadOnlySpan<byte> trackData, int track, int logicalTrack)
    {
        var geometry = GetGeometry(track);
        if (trackData.Length != geometry.BytesPerRevolution)
            throw new ArgumentException("Track length does not match 1541 geometry.", nameof(trackData));

        var sectors = new byte[geometry.Sectors][];
        var currentSector = -1;
        var bitLength = trackData.Length * 8;
        for (var bitPosition = 0; bitPosition < bitLength; bitPosition++)
        {
            var previousPosition = bitPosition == 0 ? bitLength - 1 : bitPosition - 1;
            if (!ReadBit(trackData, bitPosition) || (bitPosition != 0 && ReadBit(trackData, previousPosition))) continue;

            var syncLength = 0;
            while (syncLength < bitLength && ReadBit(trackData, bitPosition + syncLength)) syncLength++;
            if (syncLength < 10) continue;

            var blockStart = (bitPosition + syncLength) % bitLength;
            try
            {
                var header = Commodore1541Gcr.Decode(ReadGcrBytes(trackData, blockStart, 10), 8);
                var headerChecksum = (byte)(header[2] ^ header[3] ^ header[4] ^ header[5]);
                if (header[0] == 0x08 && header[1] == headerChecksum && header[3] == logicalTrack
                    && header[2] < sectors.Length && header[6] == 0x0F && header[7] == 0x0F)
                {
                    currentSector = header[2];
                    continue;
                }
            }
            catch (InvalidDataException) { }

            if (currentSector < 0) continue;
            try
            {
                var block = Commodore1541Gcr.Decode(ReadGcrBytes(trackData, blockStart, 323), D64Image.SectorSize + 2);
                if (block[0] != 0x07) continue;
                byte checksum = 0;
                for (var index = 1; index <= D64Image.SectorSize; index++) checksum ^= block[index];
                if (block[^1] != checksum) continue;
                sectors[currentSector] = block[1..^1];
                currentSector = -1;
            }
            catch (InvalidDataException) { }
        }

        if (sectors.Any(static sector => sector is null))
            throw new InvalidDataException("Track is missing a valid sector data block or checksum.");
        return sectors;
    }

    private static byte[] ReadGcrBytes(ReadOnlySpan<byte> source, int startBit, int byteCount)
    {
        var result = new byte[byteCount];
        for (var byteIndex = 0; byteIndex < byteCount; byteIndex++)
            for (var bit = 0; bit < 8; bit++)
                result[byteIndex] |= (byte)(ReadBit(source, startBit + (byteIndex * 8) + bit)
                    ? 0x80 >> bit : 0);
        return result;
    }

    private static bool ReadBit(ReadOnlySpan<byte> source, int bitPosition)
    {
        var bitLength = source.Length * 8;
        var normalized = ((bitPosition % bitLength) + bitLength) % bitLength;
        return (source[normalized >> 3] & (0x80 >> (normalized & 7))) != 0;
    }

    private static byte[][] DecodeTrack(ReadOnlySpan<byte> trackData, int track, bool validateGapBytes)
    {
        var geometry = GetGeometry(track);
        if (trackData.Length != geometry.BytesPerRevolution)
            throw new ArgumentException("Track length does not match 1541 geometry.", nameof(trackData));

        var sectors = new byte[geometry.Sectors][];
        var gapBytes = geometry.BytesPerRevolution - (geometry.Sectors * EncodedSectorLength);
        var gapPerSector = gapBytes / geometry.Sectors;
        var extraGapBytes = gapBytes % geometry.Sectors;
        var offset = 0;
        for (var sector = 0; sector < geometry.Sectors; sector++)
        {
            ExpectFill(trackData, ref offset, 0xFF, SyncLength);
            var header = Commodore1541Gcr.Decode(trackData.Slice(offset, EncodedHeaderLength), 8);
            offset += EncodedHeaderLength;
            var headerChecksum = (byte)(header[2] ^ header[3] ^ header[4] ^ header[5]);
            if (header[0] != 0x08 || header[1] != headerChecksum || header[2] != sector || header[3] != track || header[6] != 0x0F || header[7] != 0x0F)
                throw new InvalidDataException("Invalid 1541 sector header.");

            if (validateGapBytes) ExpectFill(trackData, ref offset, 0x55, HeaderGapLength);
            else offset += HeaderGapLength;
            ExpectFill(trackData, ref offset, 0xFF, SyncLength);
            var block = Commodore1541Gcr.Decode(trackData.Slice(offset, EncodedDataLength), D64Image.SectorSize + 4);
            offset += EncodedDataLength;
            if (block[0] != 0x07 || block[^2] != 0 || block[^1] != 0)
                throw new InvalidDataException("Invalid 1541 sector data block.");
            byte checksum = 0;
            for (var index = 1; index <= D64Image.SectorSize; index++) checksum ^= block[index];
            if (block[^3] != checksum)
                throw new InvalidDataException("Invalid 1541 sector data checksum.");
            sectors[sector] = block[1..^3];

            var gapLength = gapPerSector + (sector < extraGapBytes ? 1 : 0);
            if (validateGapBytes) ExpectFill(trackData, ref offset, 0x55, gapLength);
            else offset += gapLength;
        }
        return sectors;
    }

    private static void Write(Span<byte> destination, ref int offset, ReadOnlySpan<byte> bytes)
    {
        bytes.CopyTo(destination[offset..]);
        offset += bytes.Length;
    }

    private static void Fill(Span<byte> destination, ref int offset, byte value, int count)
    {
        destination.Slice(offset, count).Fill(value);
        offset += count;
    }

    private static void ExpectFill(ReadOnlySpan<byte> source, ref int offset, byte value, int count)
    {
        for (var end = offset + count; offset < end; offset++)
            if (source[offset] != value) throw new InvalidDataException("Invalid 1541 track framing.");
    }
}
