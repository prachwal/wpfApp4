using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.Trs80;

/// <summary>Read only sectors of a DMK image with the 35 track, single sided TRS-80 geometry.</summary>
public sealed class DmkDiskImage : IDiskImage
{
    private const int HeaderSize = 16;
    private const int TrackHeaderSize = 128;
    private const int ExpectedTracks = 35;
    private const int ExpectedSides = 1;
    private const int ExpectedSectorsPerTrack = 10;
    private const int ExpectedSectorSize = 256;
    private readonly byte[][] _sectors;
    private readonly byte[] _marks;

    private DmkDiskImage(byte[][] sectors, byte[] marks)
    {
        _sectors = sectors;
        _marks = marks;
    }

    /// <summary>The data address mark of a sector as stored in the image: $FB normal, $FA or $F8.</summary>
    public byte DataMark(int track, int sector) => _marks[(track * ExpectedSectorsPerTrack) + sector];

    public int Tracks => ExpectedTracks;
    public int Sides => ExpectedSides;
    public int SectorsPerTrack => ExpectedSectorsPerTrack;
    public int SectorSize => ExpectedSectorSize;
    public int FirstSector => 0;
    public bool IsWritable => false;

    public static DmkDiskImage Open(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < HeaderSize)
            throw new InvalidDataException("Not a DMK image.");

        var tracks = bytes[1];
        var trackLength = bytes[2] | bytes[3] << 8;
        var sides = (bytes[4] & 0x10) != 0 ? 1 : 2;
        if (tracks != ExpectedTracks || sides != ExpectedSides || trackLength <= TrackHeaderSize
            || bytes.Length != HeaderSize + tracks * sides * trackLength)
            throw new InvalidDataException("The DMK image is not a 35 track, single sided TRS-80 disk.");

        var sectors = new byte[ExpectedTracks * ExpectedSectorsPerTrack][];
        var marks = new byte[ExpectedTracks * ExpectedSectorsPerTrack];
        var offset = HeaderSize;
        for (var track = 0; track < tracks; track++, offset += trackLength)
            ReadTrack(bytes.AsSpan(offset, trackLength), track, sectors, marks, (bytes[4] & 0xC0) != 0);

        return new DmkDiskImage(sectors, marks);
    }

    public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector)
    {
        if ((uint)track >= Tracks) throw new ArgumentOutOfRangeException(nameof(track));
        ArgumentOutOfRangeException.ThrowIfNotEqual(0, side);
        if ((uint)sector >= SectorsPerTrack) throw new ArgumentOutOfRangeException(nameof(sector));
        return _sectors[track * SectorsPerTrack + sector]
            ?? throw new ArgumentOutOfRangeException(nameof(sector), "The sector is not in the DMK image.");
    }

    public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data) =>
        throw new InvalidOperationException("DMK images are read only.");

    private static void ReadTrack(ReadOnlySpan<byte> trackData, int track, byte[][] sectors, byte[] marks, bool singleByteSingleDensity)
    {
        for (var pointerIndex = 0; pointerIndex < TrackHeaderSize; pointerIndex += 2)
        {
            var pointer = trackData[pointerIndex] | trackData[pointerIndex + 1] << 8;
            if (pointer == 0) break;
            var doubleDensity = (pointer & 0x8000) != 0;
            var idOffset = pointer & 0x3FFF;
            var doubled = !doubleDensity && !singleByteSingleDensity;
            var unit = doubled ? 2 : 1;
            if (idOffset < TrackHeaderSize || idOffset + 7 * unit > trackData.Length)
                throw new InvalidDataException("The DMK image has a broken IDAM pointer.");

            if (trackData[idOffset] != 0xFE) continue;
            var idTrack = trackData[idOffset + unit];
            var side = trackData[idOffset + 2 * unit];
            var sector = trackData[idOffset + 3 * unit];
            var sizeCode = trackData[idOffset + 4 * unit];
            if (idTrack != track || side != 0 || sector >= ExpectedSectorsPerTrack || sizeCode != 1) continue;

            var searchStart = idOffset + 7 * unit;
            var nextIdOffset = trackData.Length;
            for (var nextIndex = pointerIndex + 2; nextIndex < TrackHeaderSize; nextIndex += 2)
            {
                var nextPointer = trackData[nextIndex] | trackData[nextIndex + 1] << 8;
                if (nextPointer == 0) break;
                nextIdOffset = Math.Min(nextIdOffset, nextPointer & 0x3FFF);
            }

            for (var pos = searchStart; pos < nextIdOffset; pos += unit)
            {
                var mark = trackData[pos];
                if (mark is not (0xFB or 0xFA or 0xF8)) continue;
                if (pos + unit * (ExpectedSectorSize + 3) > trackData.Length) break;
                var data = new byte[ExpectedSectorSize];
                for (var i = 0; i < data.Length; i++) data[i] = trackData[pos + unit * (i + 1)];
                sectors[track * ExpectedSectorsPerTrack + sector] = data;
                marks[track * ExpectedSectorsPerTrack + sector] = mark;
                break;
            }
        }
    }
}
