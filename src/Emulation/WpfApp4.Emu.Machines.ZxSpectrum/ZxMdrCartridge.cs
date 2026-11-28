namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>
/// A Microdrive cartridge image (.mdr): 10–254 sectors of 543 bytes, optionally followed by one
/// write-protect byte. The bytes are the tape loop; the Interface 1 ROM interprets them.
/// </summary>
public sealed class ZxMdrCartridge
{
    public const int SectorLength = 543;
    public const int MinSectors = 10;
    public const int MaxSectors = 254;

    /// <summary>Tape length of a new cartridge: about the usual 90 KB.</summary>
    public const int DefaultSectors = 180;

    /// <summary>Preamble count of a block that carries a sync signal, as in Fuse.</summary>
    internal const byte Formatted = 0xFF;

    private bool _isWriteProtected;

    private ZxMdrCartridge(byte[] data, bool isWriteProtected, byte preamble)
    {
        Data = data;
        _isWriteProtected = isWriteProtected;
        int sectors = data.Length / SectorLength;
        HeaderPreambles = new byte[sectors];
        RecordPreambles = new byte[sectors];
        Array.Fill(HeaderPreambles, preamble);
        Array.Fill(RecordPreambles, preamble);
    }

    public byte[] Data { get; }

    // How far each block's preamble has been written; the state travels with the tape, not the drive.
    internal byte[] HeaderPreambles { get; }

    internal byte[] RecordPreambles { get; }

    /// <summary>True when the cartridge differs from the image last loaded or saved.</summary>
    public bool IsModified { get; internal set; }

    public int SectorCount => Data.Length / SectorLength;

    /// <summary>The write-protect byte stored in the image (the tab broken off the cartridge).</summary>
    public bool IsWriteProtected
    {
        get => _isWriteProtected;
        set
        {
            if (_isWriteProtected != value)
            {
                _isWriteProtected = value;
                IsModified = true;
            }
        }
    }

    /// <summary>A new, unformatted cartridge; BASIC has to FORMAT it before use.</summary>
    public static ZxMdrCartridge CreateBlank(int sectors = DefaultSectors)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sectors, MinSectors);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sectors, MaxSectors);
        byte[] data = new byte[sectors * SectorLength];
        Array.Fill(data, (byte)0xFF);
        return new ZxMdrCartridge(data, false, preamble: 0);
    }

    /// <summary>The .mdr file contents: the tape followed by the write-protect byte.</summary>
    public byte[] ToImage()
    {
        byte[] image = new byte[Data.Length + 1];
        Data.CopyTo(image, 0);
        image[^1] = _isWriteProtected ? (byte)1 : (byte)0;
        return image;
    }

    public void MarkSaved() => IsModified = false;

    public static ZxMdrCartridge Parse(ReadOnlySpan<byte> image)
    {
        int sectors = image.Length / SectorLength;
        int trailing = image.Length % SectorLength;
        if (sectors is < MinSectors or > MaxSectors || trailing > 1)
        {
            throw new InvalidDataException(
                $"Not a .mdr image: expected {MinSectors}–{MaxSectors} sectors of {SectorLength} bytes with an optional write-protect byte, got {image.Length} bytes.");
        }

        // A stored image has no preambles; like Fuse, treat every block of it as formatted.
        return new ZxMdrCartridge(
            image[..(sectors * SectorLength)].ToArray(),
            trailing == 1 && image[^1] != 0,
            Formatted);
    }
}
