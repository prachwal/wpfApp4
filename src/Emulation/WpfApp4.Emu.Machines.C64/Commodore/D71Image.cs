namespace WpfApp4.Emu.Machines.Commodore;

/// <summary>Two-sided Commodore GCR disk image, with logical tracks numbered 1–70.</summary>
public sealed class D71Image
{
    public const int SideSize = D64Image.StandardSize;
    private readonly byte[] _data;
    private readonly int[] _offsets = new int[36];

    public D71Image(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length is not (349_696 or 351_062)) throw new InvalidDataException("Invalid D71 image size.");
        _data = (byte[])data.Clone();
        for (int track = 1; track <= 35; track++)
            _offsets[track] = _offsets[track - 1] + D64Image.SectorsIn(track) * 256;
    }

    public bool IsDirty { get; private set; }
    public (byte Id1, byte Id2) DiskId => (ReadSector(18, 0).Span[0xA2], ReadSector(18, 0).Span[0xA3]);
    public byte[] ToBytes() => (byte[])_data.Clone();
    public void MarkSaved() => IsDirty = false;

    private int Offset(int track, int sector)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(track, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(track, 70);
        int side = (track - 1) / 35;
        int local = (track - 1) % 35 + 1;
        ArgumentOutOfRangeException.ThrowIfNegative(sector);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(sector, D64Image.SectorsIn(local));
        return side * SideSize + _offsets[local - 1] + sector * 256;
    }

    public ReadOnlyMemory<byte> ReadSector(int track, int sector) => _data.AsMemory(Offset(track, sector), 256);

    public void WriteSector(int track, int sector, ReadOnlySpan<byte> data)
    {
        if (data.Length != 256) throw new ArgumentException("A sector contains 256 bytes.", nameof(data));
        data.CopyTo(_data.AsSpan(Offset(track, sector), 256));
        IsDirty = true;
    }

    internal D64Image SideImage(int side) => new(_data.AsSpan(side * SideSize, SideSize).ToArray());
}
