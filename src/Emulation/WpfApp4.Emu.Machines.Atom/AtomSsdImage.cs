using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.Atom;

// Acorn single-sided DFS images: ten 256-byte sectors per track, numbered 0–9.
public sealed class AtomSsdImage : IDiskImage
{
    private readonly byte[] _data;
    public AtomSsdImage(byte[] data, bool writable, bool dirty = false)
    {
        if (data.Length is not (102400 or 204800)) throw new InvalidDataException("Invalid SSD size.");
        _data = (byte[])data.Clone();
        IsWritable = writable;
        Dirty = dirty;
    }

    public int Tracks => _data.Length / 2560;
    public int Sides => 1;
    public int SectorsPerTrack => 10;
    public int SectorSize => 256;
    public int FirstSector => 0;
    public bool IsWritable { get; }
    public bool Dirty { get; private set; }
    public byte[] ToArray() => (byte[])_data.Clone();
    public void MarkSaved() => Dirty = false;
    private int Offset(int track, int side, int sector)
    {
        if ((uint)track >= Tracks || side != 0 || (uint)sector >= 10)
            throw new ArgumentOutOfRangeException(nameof(sector));
        return (track * 10 + sector) * 256;
    }
    public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector) => _data.AsMemory(Offset(track, side, sector), 256);
    public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data)
    {
        if (!IsWritable) throw new InvalidOperationException("Disk is write protected.");
        if (data.Length != 256) throw new ArgumentException("Invalid sector size.", nameof(data));
        data.CopyTo(_data.AsSpan(Offset(track, side, sector), 256));
        Dirty = true;
    }
}
