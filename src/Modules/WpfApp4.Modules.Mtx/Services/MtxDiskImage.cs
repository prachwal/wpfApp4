using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.Mtx;
using WpfApp4.Services;

namespace WpfApp4.Modules.Mtx.Services;

public sealed record MtxDiskState(byte[] Data, bool Writable, bool Dirty);

internal sealed class MtxDiskImage : IDiskImage
{
    private readonly byte[] _data;
    private readonly MtxImdImage? _imd;
    private readonly MediaFileVersion _version;
    public string FilePath { get; private set; }
    public int Tracks { get; }
    public int Sides { get; }
    public int SectorsPerTrack => _imd?.SectorsPerTrack ?? 16;
    public int SectorSize => _imd?.SectorSize ?? 256;
    public int FirstSector => 1;
    public bool IsWritable { get; }
    public bool Dirty { get; private set; }

    public MtxDiskImage(string path, MtxDiskState? state = null)
    {
        FilePath = Path.GetFullPath(path);
        _data = state?.Data ?? File.ReadAllBytes(FilePath);
        IsWritable = state?.Writable ?? (File.GetAttributes(FilePath) & FileAttributes.ReadOnly) == 0;
        if (MtxImdImage.IsImage(_data))
        {
            _imd = new(_data, IsWritable);
            (Tracks, Sides) = (_imd.Tracks, _imd.Sides);
        }
        else
            (Tracks, Sides) = _data.Length switch
            {
                163840 => (40, 1),
                327680 => (40, 2),
                655360 => (80, 2),
                _ => throw new InvalidDataException("Unsupported MTX disk size.")
            };
        Dirty = state?.Dirty == true;
        _version = state is null && IsWritable ? MediaFileVersion.Of(FilePath) : MediaFileVersion.Unseen();
    }

    private int Offset(int track, int side, int sector)
    {
        if ((uint)track >= Tracks || (uint)side >= Sides || sector is < 1 or > 16)
            throw new ArgumentOutOfRangeException(nameof(sector));
        return ((track * Sides + side) * 16 + sector - 1) * 256;
    }

    public int GetSectorCount(int track, int side) => _imd?.GetSectorCount(track, side) ?? 16;
    public int GetSectorSize(int track, int side, int sector) => _imd?.GetSectorSize(track, side, sector) ?? 256;
    public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector) =>
        _imd?.ReadSector(track, side, sector) ?? _data.AsMemory(Offset(track, side, sector), 256);

    public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data)
    {
        if (!IsWritable) throw new InvalidOperationException("Disk is read-only.");
        if (_imd is { } imd)
        {
            if (imd.ReadSector(track, side, sector).Span.SequenceEqual(data)) return;
            imd.WriteSector(track, side, sector, data);
            Dirty = true;
            return;
        }
        if (data.Length != 256) throw new ArgumentException("Expected 256 bytes.", nameof(data));
        Span<byte> target = _data.AsSpan(Offset(track, side, sector), 256);
        if (target.SequenceEqual(data)) return;
        data.CopyTo(target);
        Dirty = true;
    }

    public MtxDiskState Capture() => new(_imd?.ToArray() ?? (byte[])_data.Clone(), IsWritable, Dirty);

    public void Save()
    {
        if (!IsWritable) throw new InvalidOperationException("Disk is read-only.");
        string destination = _version.PathToWrite(FilePath);
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, _imd?.ToArray() ?? _data);
            if (destination == FilePath && _version.PathToWrite(FilePath) != destination)
                throw new IOException("Disk changed externally. Save again to keep a conflict copy.");
            File.Move(temporary, destination, overwrite: destination == FilePath);
        }
        finally { File.Delete(temporary); }
        _version.Wrote(FilePath, destination);
        FilePath = destination;
        Dirty = false;
    }
}
