using System.Buffers.Binary;
using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Modules.CoCo.Services;

public sealed record CoCoDiskMediaState(byte[] Data, bool Writable, bool Dirty);

internal sealed class CoCoDiskImage : IDiskImage
{
    private readonly byte[] _data;
    private readonly int _offset;
    private readonly MediaFileVersion _version;

    public CoCoDiskImage(string path, CoCoDiskMediaState? state = null, bool legacyReadOnly = false)
    {
        FilePath = Path.GetFullPath(path);
        bool writable = state?.Writable ?? (!legacyReadOnly
            && (File.GetAttributes(FilePath) & FileAttributes.ReadOnly) == 0);
        _version = state is null && writable ? MediaFileVersion.Of(FilePath) : MediaFileVersion.Unseen();
        _data = state?.Data ?? File.ReadAllBytes(FilePath);
        if (_data.Length >= 12 && _data[0] == 'd' && _data[1] == 'k'
            && (_data.Length % (18 * 256) != 0 || Path.GetExtension(FilePath).Equals(".vdk", StringComparison.OrdinalIgnoreCase)))
        {
            _offset = BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(2, 2));
            Tracks = _data[8];
            Sides = _data[9];
            if (_offset < 12 || (_data[11] & 0x80) != 0 || Sides is < 1 or > 2 || Tracks is < 1 or > 80
                || _data.Length != _offset + Tracks * Sides * 18 * 256)
                throw new InvalidDataException("Invalid or compressed VDK image.");
            // CoCo SDC User Guide v4, VDK Images: byte 10, bit 0 is Write Protect.
            writable &= (_data[10] & 1) == 0;
        }
        else
        {
            Sides = 1;
            Tracks = _data.Length / (18 * 256);
            if (Tracks is not (35 or 40 or 80) || _data.Length != Tracks * 18 * 256)
                throw new InvalidDataException("Unsupported CoCo disk geometry.");
        }
        IsWritable = writable;
        Dirty = state?.Dirty == true;
    }

    public string FilePath { get; private set; }
    public int Tracks { get; }
    public int Sides { get; }
    public int SectorsPerTrack => 18;
    public int SectorSize => 256;
    public int FirstSector => 1;
    public bool IsWritable { get; }
    public bool Dirty { get; private set; }
    public CoCoDiskMediaState Capture() => new((byte[])_data.Clone(), IsWritable, Dirty);
    public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector) =>
        _data.AsMemory(GetSectorOffset(track, side, sector), SectorSize);

    private int GetSectorOffset(int track, int side, int sector)
    {
        if (track < 0 || track >= Tracks || side < 0 || side >= Sides || sector is < 1 or > 18)
            throw new ArgumentOutOfRangeException(nameof(sector));
        return _offset + (((track * Sides + side) * 18 + sector - 1) * 256);
    }

    public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data)
    {
        if (!IsWritable) throw new InvalidOperationException("Disk image is read-only.");
        if (data.Length != SectorSize) throw new ArgumentException("Expected one sector.", nameof(data));
        Span<byte> sectorData = _data.AsSpan(GetSectorOffset(track, side, sector), SectorSize);
        if (data.SequenceEqual(sectorData)) return;
        data.CopyTo(sectorData);
        Dirty = true;
    }

    public string SaveDestination() => _version.PathToWrite(FilePath);

    public void Save(string destination)
    {
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, _data);
            if (destination == FilePath && SaveDestination() != destination)
                throw new IOException("The disk image changed while it was being saved. Save again to keep a conflict copy.");
            File.Move(temporary, destination, overwrite: destination == FilePath);
        }
        finally
        {
            File.Delete(temporary);
        }
        string previous = FilePath;
        FilePath = destination;
        Dirty = false;
        _version.Wrote(previous, destination);
    }
}
