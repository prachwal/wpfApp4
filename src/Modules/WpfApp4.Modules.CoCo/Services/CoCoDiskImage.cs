using System.Buffers.Binary;
using System.IO;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Modules.CoCo.Services;

internal sealed class CoCoDiskImage : IDiskImage
{
    private readonly byte[] _data;
    private readonly int _offset;

    public CoCoDiskImage(string path)
    {
        FilePath = Path.GetFullPath(path);
        _data = File.ReadAllBytes(FilePath);
        if (_data.Length >= 12 && _data[0] == 'd' && _data[1] == 'k')
        {
            _offset = BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(2, 2));
            Tracks = _data[8];
            Sides = _data[9];
            if (_offset < 12 || (_data[11] & 0x80) != 0 || Sides is < 1 or > 2 || Tracks is < 1 or > 80
                || _data.Length != _offset + Tracks * Sides * 18 * 256)
                throw new InvalidDataException("Invalid or compressed VDK image.");
        }
        else
        {
            Sides = 1;
            Tracks = _data.Length / (18 * 256);
            if (Tracks is not (35 or 40 or 80) || _data.Length != Tracks * 18 * 256)
                throw new InvalidDataException("Unsupported CoCo disk geometry.");
        }
    }

    public string FilePath { get; }
    public int Tracks { get; }
    public int Sides { get; }
    public int SectorsPerTrack => 18;
    public int SectorSize => 256;
    public int FirstSector => 1;
    public bool IsWritable => false;
    public ReadOnlyMemory<byte> ReadSector(int track, int side, int sector)
    {
        if (track < 0 || track >= Tracks || side < 0 || side >= Sides || sector is < 1 or > 18)
            throw new ArgumentOutOfRangeException(nameof(sector));
        return _data.AsMemory(_offset + (((track * Sides + side) * 18 + sector - 1) * 256), 256);
    }

    public void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data) =>
        throw new InvalidOperationException("Disk image is read-only.");
}
