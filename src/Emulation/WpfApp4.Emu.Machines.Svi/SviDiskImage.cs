using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.Svi;

/// <summary>SVI raw disk: track 0 side 0 is 18 × 128 FM, other tracks 17 × 256 MFM.
/// Geometry reference: https://www.kernelcrash.com/blog/emulating-floppy-drives-on-the-spectravideo-sv-318/2020/08/09/</summary>
public sealed class SviDiskImage : IDiskImage
{
    private const int FirstTrackBytes = 18 * 128;
    private const int TrackBytes = 17 * 256;
    private readonly byte[] _data;

    public SviDiskImage(byte[] data, bool writable, bool dirty = false)
    {
        ArgumentNullException.ThrowIfNull(data);
        Sides = data.Length switch { 172032 => 1, 346112 => 2, _ => throw new InvalidDataException("Invalid SVI disk size.") };
        _data = (byte[])data.Clone();
        IsWritable = writable;
        Dirty = dirty;
    }

    public int Tracks => 40;
    public int Sides { get; }
    public int SectorsPerTrack => 17;
    public int SectorSize => 256;
    public bool IsWritable { get; }
    public bool Dirty { get; private set; }
    public void MarkSaved() => Dirty = false;
    public int GetSectorCount(int track, int side) => track == 0 && side == 0 ? 18 : 17;
    public int GetSectorSize(int track, int side, int sector) => track == 0 && side == 0 ? 128 : 256;
    public byte[] ToArray() => (byte[])_data.Clone();

    public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector)
    {
        int offset = Offset(track, side, sector);
        return _data.AsMemory(offset, GetSectorSize(track, side, sector));
    }

    public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data)
    {
        if (!IsWritable) throw new InvalidOperationException("Disk is write protected.");
        int offset = Offset(track, side, sector);
        int size = GetSectorSize(track, side, sector);
        if (data.Length != size) throw new ArgumentException("Invalid sector size.", nameof(data));
        data.CopyTo(_data.AsSpan(offset, size));
        Dirty = true;
    }

    private int Offset(int track, int side, int sector)
    {
        if ((uint)track >= Tracks || (uint)side >= Sides || sector < 1 || sector > GetSectorCount(track, side))
            throw new ArgumentOutOfRangeException(nameof(sector));
        int trackIndex = track * Sides + side;
        return trackIndex == 0 ? (sector - 1) * 128 : FirstTrackBytes + (trackIndex - 1) * TrackBytes + (sector - 1) * 256;
    }
}
