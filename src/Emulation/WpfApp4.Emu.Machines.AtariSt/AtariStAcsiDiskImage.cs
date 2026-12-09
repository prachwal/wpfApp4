namespace WpfApp4.Emu.Machines.AtariSt;

/// <summary>Raw 512-byte-sector disk used by the Atari ST ACSI bus.</summary>
public sealed class AtariStAcsiDiskImage
{
    public const int SectorSize = 512;
    public const int MaximumSectors = 1 << 21;
    private readonly byte[] _contents;
    private bool _dirty;

    private AtariStAcsiDiskImage(byte[] contents, bool writable)
    {
        _contents = contents;
        IsWritable = writable;
    }

    public int SectorCount => _contents.Length / SectorSize;
    public bool IsWritable { get; }
    public bool Dirty => _dirty;

    public static AtariStAcsiDiskImage Open(string path, bool writable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Parse(File.ReadAllBytes(path), writable);
    }

    public static AtariStAcsiDiskImage Parse(ReadOnlySpan<byte> contents, bool writable)
    {
        if (contents.Length < SectorSize || contents.Length % SectorSize != 0 || contents.Length / SectorSize > MaximumSectors)
            throw new InvalidDataException("ACSI image must contain 1 to 2^21 whole 512-byte sectors.");
        return new AtariStAcsiDiskImage(contents.ToArray(), writable);
    }

    public bool TryReadSector(int lba, Span<byte> destination)
    {
        if ((uint)lba >= (uint)SectorCount || destination.Length != SectorSize) return false;
        _contents.AsSpan(lba * SectorSize, SectorSize).CopyTo(destination);
        return true;
    }

    public bool TryWriteSector(int lba, ReadOnlySpan<byte> source)
    {
        if (!IsWritable || (uint)lba >= (uint)SectorCount || source.Length != SectorSize) return false;
        source.CopyTo(_contents.AsSpan(lba * SectorSize, SectorSize));
        _dirty = true;
        return true;
    }

    public byte[] CopyContents() => (byte[])_contents.Clone();
    public void MarkSaved() => _dirty = false;
    public void RestoreDirty(bool dirty) => _dirty = dirty;
}
