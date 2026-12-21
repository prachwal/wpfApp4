using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.SordM5;

// FD-5 uses 40 tracks and 16 256-byte sectors per side.
public sealed class SordFd5DiskImage : IDiskImage
{
    private readonly byte[] _data;

    public SordFd5DiskImage(byte[] data, bool writable, bool dirty = false)
    {
        Sides = data.Length switch { 163840 => 1, 327680 => 2, _ => throw new InvalidDataException("Invalid FD-5 disk size.") };
        _data = (byte[])data.Clone();
        IsWritable = writable;
        Dirty = dirty;
    }

    public int Tracks => 40;
    public int Sides { get; }
    public int SectorsPerTrack => 16;
    public int SectorSize => 256;
    public bool IsWritable { get; }
    public bool Dirty { get; private set; }
    public byte[] ToArray() => (byte[])_data.Clone();
    public void MarkSaved() => Dirty = false;
    public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector) => _data.AsMemory(Offset(track, side, sector), SectorSize);
    public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data)
    {
        if (!IsWritable) throw new InvalidOperationException("Disk is write protected.");
        if (data.Length != SectorSize) throw new ArgumentException("Invalid sector size.", nameof(data));
        data.CopyTo(_data.AsSpan(Offset(track, side, sector), SectorSize));
        Dirty = true;
    }

    private int Offset(int track, int side, int sector)
    {
        if ((uint)track >= Tracks || (uint)side >= Sides || sector < 1 || sector > SectorsPerTrack)
            throw new ArgumentOutOfRangeException(nameof(sector));
        // MAME's upd765 format stores each cylinder's heads consecutively.
        return ((track * Sides + side) * SectorsPerTrack + sector - 1) * SectorSize;
    }
}
