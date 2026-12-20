using System.Buffers.Binary;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.Oric;

public sealed record OricTapBlock(
    string FileName,
    byte FileType,
    bool AutoRun,
    ushort StartAddress,
    ushort EndAddress,
    byte[] Payload);

public static class OricTapLoader
{
    public static IReadOnlyList<OricTapBlock> Parse(ReadOnlySpan<byte> data)
    {
        List<OricTapBlock> blocks = [];
        int pos = 0;

        while (pos < data.Length)
        {
            // Skip sync bytes (0x16) until sync marker 0x24
            while (pos < data.Length && data[pos] == 0x16)
            {
                pos++;
            }

            if (pos >= data.Length)
            {
                break;
            }

            if (data[pos] != 0x24)
            {
                pos++;
                continue;
            }

            pos++; // consume 0x24
            if (pos + 9 > data.Length)
            {
                break;
            }

            byte fileType = data[pos + 2];
            bool autoRun = data[pos + 3] != 0;
            ushort endAddress = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(pos + 4, 2));
            ushort startAddress = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(pos + 6, 2));
            pos += 9;

            int nameStart = pos;
            while (pos < data.Length && data[pos] != 0)
            {
                pos++;
            }

            string fileName = Encoding.ASCII.GetString(data[nameStart..pos]);
            if (pos < data.Length && data[pos] == 0)
            {
                pos++;
            }

            int payloadLength = endAddress >= startAddress ? (endAddress - startAddress + 1) : 0;
            if (payloadLength <= 0 || pos + payloadLength > data.Length)
            {
                break;
            }

            byte[] payload = data.Slice(pos, payloadLength).ToArray();
            pos += payloadLength;
            blocks.Add(new OricTapBlock(fileName, fileType, autoRun, startAddress, endAddress, payload));
        }

        return blocks;
    }
}

/// <summary>
/// Reads Oric Microdisc disk images: headered ORICDISK (side-major) and raw sector dumps.
/// </summary>
public sealed class OricDiskImage : IDiskImage
{
    private const int HeaderSize = 256;
    private const int SectorBytes = 256;

    private readonly byte[] _sectors;
    private readonly bool _sideMajor;
    private byte[]? _fileImage;
    private MediaFileVersion? _version;
    private string? _path;
    private bool _backupCreated;

    private OricDiskImage(int tracks, int sides, int sectorsPerTrack, int sectorSize, int firstSector, byte[] sectors, bool sideMajor)
    {
        Tracks = tracks;
        Sides = sides;
        SectorsPerTrack = sectorsPerTrack;
        SectorSize = sectorSize;
        FirstSector = firstSector;
        _sectors = sectors;
        _sideMajor = sideMajor;
    }

    public int Tracks { get; }
    public int Sides { get; }
    public int SectorsPerTrack { get; }
    public int SectorSize { get; }
    public int FirstSector { get; }
    public bool IsWritable => _version is not null;
    public string? FilePath => _path;

    public static IDiskImage Open(string path, bool writable = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string fullPath = Path.GetFullPath(path);
        byte[] data = File.ReadAllBytes(fullPath);

        if (data.Length >= HeaderSize && data.AsSpan(0, 8).SequenceEqual("ORICDISK"u8))
        {
            int sides = Math.Clamp((int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8, 4)), 1, 2);
            int tracks = Math.Clamp((int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12, 4)), 1, 86);
            int sectorsPerTrack = Math.Clamp((int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(16, 4)), 1, 32);
            byte[] payload = new byte[tracks * sides * sectorsPerTrack * SectorBytes];
            int available = Math.Min(payload.Length, data.Length - HeaderSize);
            data.AsSpan(HeaderSize, available).CopyTo(payload);
            OricDiskImage image = new(tracks, sides, sectorsPerTrack, SectorBytes, 1, payload, sideMajor: true);
            if (writable && data.Length >= HeaderSize + payload.Length && !new FileInfo(fullPath).IsReadOnly)
            {
                image._path = fullPath;
                image._version = MediaFileVersion.Of(fullPath);
                image._fileImage = data;
                image._backupCreated = File.Exists(fullPath + ".bak");
            }
            return image;
        }

        if (data.Length >= HeaderSize && data.AsSpan(0, 8).SequenceEqual("MFM_DISK"u8))
        {
            int sides = Math.Clamp((int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8, 4)), 1, 2);
            int tracks = Math.Clamp((int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12, 4)), 1, 86);
            int sectorsPerTrack = 17;
            byte[] payload = new byte[tracks * sides * sectorsPerTrack * SectorBytes];
            ParseMfmDisk(data.AsSpan(HeaderSize), tracks, sides, sectorsPerTrack, payload);
            return new OricDiskImage(tracks, sides, sectorsPerTrack, SectorBytes, 1, payload, sideMajor: true);
        }

        // Fallback to raw sector image (e.g. 40/80 tracks, 1/2 sides, 9/17 sectors, 256 bytes)
        DiskGeometry geometry = ResolveRawGeometry(data.Length);
        return RawDiskImage.Open(fullPath, geometry, writable && !new FileInfo(fullPath).IsReadOnly);
    }

    public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector)
    {
        int offset = GetOffset(track, side, sector);
        return _sectors.AsMemory(offset, SectorSize);
    }

    public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data)
    {
        if (_version is null || _path is null || _fileImage is null)
            throw new InvalidOperationException("Oric disk image is opened read-only.");
        if (data.Length != SectorSize) throw new ArgumentException("Invalid sector size.", nameof(data));
        int offset = GetOffset(track, side, sector);
        string target = _version.PathToWrite(_path);
        if (target == _path && !_backupCreated)
        {
            File.Copy(_path, _path + ".bak");
            _backupCreated = true;
        }
        byte[] updated = (byte[])_fileImage.Clone();
        data.CopyTo(updated.AsSpan(HeaderSize + offset, SectorSize));
        File.WriteAllBytes(target, updated);
        _version.Wrote(_path, target);
        _path = target;
        updated.CopyTo(_fileImage, 0);
        data.CopyTo(_sectors.AsSpan(offset, SectorSize));
    }

    private int GetOffset(int track, int side, int sector)
    {
        if ((uint)track >= Tracks) throw new ArgumentOutOfRangeException(nameof(track));
        if ((uint)side >= Sides) throw new ArgumentOutOfRangeException(nameof(side));
        if (sector < FirstSector || sector >= FirstSector + SectorsPerTrack) throw new ArgumentOutOfRangeException(nameof(sector));

        int trackIndex = _sideMajor
            ? (side * Tracks) + track
            : (track * Sides) + side;
        return ((trackIndex * SectorsPerTrack) + (sector - FirstSector)) * SectorSize;
    }

    private static void ParseMfmDisk(ReadOnlySpan<byte> mfmData, int tracks, int sides, int sectorsPerTrack, byte[] output)
    {
        int totalTracks = tracks * sides;
        if (totalTracks <= 0 || mfmData.IsEmpty)
        {
            return;
        }

        int trackLength = mfmData.Length / totalTracks;
        if (trackLength < 512)
        {
            return;
        }

        for (int t = 0; t < totalTracks; t++)
        {
            ReadOnlySpan<byte> trackSpan = mfmData.Slice(t * trackLength, trackLength);
            int pos = 0;
            while (pos + 6 < trackSpan.Length)
            {
                // Look for MFM sync + IDAM (0xA1 0xA1 0xA1 0xFE)
                if (trackSpan[pos] == 0xA1 && trackSpan[pos + 1] == 0xA1 && trackSpan[pos + 2] == 0xFE)
                {
                    byte secNum = trackSpan[pos + 5];
                    pos += 7;
                    // Search forward for DAM (0xFB)
                    int searchEnd = Math.Min(trackSpan.Length - SectorBytes - 1, pos + 64);
                    while (pos < searchEnd)
                    {
                        if (trackSpan[pos] == 0xFB)
                        {
                            pos++;
                            if (secNum >= 1 && secNum <= sectorsPerTrack && pos + SectorBytes <= trackSpan.Length)
                            {
                                int dst = ((t * sectorsPerTrack) + (secNum - 1)) * SectorBytes;
                                trackSpan.Slice(pos, SectorBytes).CopyTo(output.AsSpan(dst, SectorBytes));
                            }
                            pos += SectorBytes;
                            break;
                        }
                        pos++;
                    }
                }
                else
                {
                    pos++;
                }
            }
        }
    }

    private static DiskGeometry ResolveRawGeometry(long length)
    {
        foreach (int spt in new[] { 17, 18, 16, 10, 9 })
        {
            foreach (int sides in new[] { 2, 1 })
            {
                int trackBytes = sides * spt * SectorBytes;
                if (length > 0 && length % trackBytes == 0)
                {
                    int tracks = (int)(length / trackBytes);
                    if (tracks is >= 35 and <= 86)
                    {
                        return new DiskGeometry(tracks, sides, spt, SectorBytes, FirstSector: 1);
                    }
                }
            }
        }

        return new DiskGeometry(40, 1, 17, SectorBytes, FirstSector: 1);
    }
}
