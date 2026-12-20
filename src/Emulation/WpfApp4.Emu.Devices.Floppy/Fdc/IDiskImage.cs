namespace WpfApp4.Emu.Devices.Fdc;

public interface IDiskImage
{
    int Tracks { get; }
    int Sides { get; }
    int SectorsPerTrack { get; }
    int SectorSize { get; }
    int FirstSector => 1;
    int GetSectorCount(int track, int side) => SectorsPerTrack;
    int GetSectorSize(int track, int side, int sector) => SectorSize;
    bool IsWritable { get; }
    ReadOnlyMemory<byte> ReadSector(int track, int side, int sector);
    void WriteSector(int track, int side, int sector, ReadOnlySpan<byte> data);
}

public readonly record struct DiskGeometry(int Tracks, int Sides, int SectorsPerTrack, int SectorSize, int FirstSector = 1);
