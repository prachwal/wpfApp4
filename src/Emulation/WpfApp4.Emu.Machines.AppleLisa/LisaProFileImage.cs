namespace WpfApp4.Emu.Machines.AppleLisa;

/// <summary>
/// Raw Apple ProFile (5 MB / 10 MB) or Lisa 2/10 Widget (10 MB) disk image.
/// Each block is 532 bytes: 20 bytes of tag metadata followed by 512 bytes of sector data.
/// </summary>
public sealed class LisaProFileImage
{
    public const int TagSize = 20;
    public const int SectorSize = 512;
    public const int BlockSize = TagSize + SectorSize; // 532 bytes
    public const int Blocks5Mb = 9_728;
    public const int Blocks10Mb = 19_456;
    public const int Size5Mb = Blocks5Mb * BlockSize;   // 5,175,296 bytes
    public const int Size10Mb = Blocks10Mb * BlockSize; // 10,350,592 bytes

    private readonly byte[] _data;

    private LisaProFileImage(byte[] data, int blockCount, bool isWidget)
    {
        _data = data;
        BlockCount = blockCount;
        IsWidget = isWidget;
    }

    public int BlockCount { get; }
    public bool IsWidget { get; }
    public bool WriteProtected { get; set; }
    public bool Dirty { get; private set; }
    public int ByteLength => _data.Length;

    public static LisaProFileImage CreateBlank(bool tenMegabyte = false, bool isWidget = false)
    {
        int blocks = tenMegabyte || isWidget ? Blocks10Mb : Blocks5Mb;
        return new LisaProFileImage(new byte[blocks * BlockSize], blocks, isWidget);
    }

    public static LisaProFileImage Load(byte[] bytes, bool isWidget = false)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length != Size5Mb && bytes.Length != Size10Mb)
            throw new InvalidDataException($"Apple Lisa ProFile image must be {Size5Mb} bytes (5 MB) or {Size10Mb} bytes (10 MB), got {bytes.Length}.");

        return new LisaProFileImage(bytes.ToArray(), bytes.Length / BlockSize, isWidget || bytes.Length == Size10Mb);
    }

    public bool TryReadBlock(int blockIndex, Span<byte> destination532)
    {
        if ((uint)blockIndex >= (uint)BlockCount || destination532.Length < BlockSize)
            return false;

        _data.AsSpan(blockIndex * BlockSize, BlockSize).CopyTo(destination532);
        return true;
    }

    public bool TryWriteBlock(int blockIndex, ReadOnlySpan<byte> source532)
    {
        if (WriteProtected || (uint)blockIndex >= (uint)BlockCount || source532.Length < BlockSize)
            return false;

        source532[..BlockSize].CopyTo(_data.AsSpan(blockIndex * BlockSize, BlockSize));
        Dirty = true;
        return true;
    }

    public byte[] ToFileBytes() => _data.ToArray();
    public void ClearDirty() => Dirty = false;
}
