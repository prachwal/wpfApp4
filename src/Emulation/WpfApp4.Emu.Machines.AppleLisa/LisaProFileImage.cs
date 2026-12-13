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
    public const int Dc42HeaderSize = 84;
    public const int Dc42Size5Mb = Dc42HeaderSize + Size5Mb;   // 5,175,380 bytes
    public const int Dc42Size10Mb = Dc42HeaderSize + Size10Mb; // 10,350,676 bytes

    private readonly byte[] _data;
    private readonly bool _isDc42;
    private readonly byte[]? _dc42Header;

    private LisaProFileImage(byte[] data, int blockCount, bool isWidget, byte[]? dc42Header = null)
    {
        _data = data;
        BlockCount = blockCount;
        IsWidget = isWidget;
        _isDc42 = dc42Header is not null;
        _dc42Header = dc42Header;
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
        if (bytes.Length == Size5Mb || bytes.Length == Size10Mb)
            return new LisaProFileImage(bytes.ToArray(), bytes.Length / BlockSize, isWidget || bytes.Length == Size10Mb);

        if ((bytes.Length == Dc42Size5Mb || bytes.Length == Dc42Size10Mb) && bytes[0x52] == 0x01 && bytes[0x53] == 0x00)
        {
            int blocks = (bytes.Length - Dc42HeaderSize) / BlockSize;
            byte[] header = bytes[..Dc42HeaderSize];
            byte[] raw = new byte[blocks * BlockSize];
            int dataOffset = Dc42HeaderSize;
            int tagOffset = Dc42HeaderSize + (blocks * SectorSize);
            for (int i = 0; i < blocks; i++)
            {
                bytes.AsSpan(tagOffset + (i * TagSize), TagSize).CopyTo(raw.AsSpan(i * BlockSize, TagSize));
                bytes.AsSpan(dataOffset + (i * SectorSize), SectorSize).CopyTo(raw.AsSpan((i * BlockSize) + TagSize, SectorSize));
            }
            return new LisaProFileImage(raw, blocks, isWidget || blocks == Blocks10Mb, header);
        }

        throw new InvalidDataException($"Apple Lisa ProFile image must be {Size5Mb}/{Size10Mb} bytes (raw) or {Dc42Size5Mb}/{Dc42Size10Mb} bytes (DC42), got {bytes.Length}.");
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

    public byte[] ToFileBytes()
    {
        if (!_isDc42 || _dc42Header is null)
            return _data.ToArray();

        byte[] output = new byte[Dc42HeaderSize + (BlockCount * BlockSize)];
        _dc42Header.CopyTo(output, 0);
        int dataOffset = Dc42HeaderSize;
        int tagOffset = Dc42HeaderSize + (BlockCount * SectorSize);
        for (int i = 0; i < BlockCount; i++)
        {
            _data.AsSpan(i * BlockSize, TagSize).CopyTo(output.AsSpan(tagOffset + (i * TagSize), TagSize));
            _data.AsSpan((i * BlockSize) + TagSize, SectorSize).CopyTo(output.AsSpan(dataOffset + (i * SectorSize), SectorSize));
        }
        return output;
    }
    public void ClearDirty() => Dirty = false;
}
