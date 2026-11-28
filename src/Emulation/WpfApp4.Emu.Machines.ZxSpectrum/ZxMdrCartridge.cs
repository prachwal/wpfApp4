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

    private ZxMdrCartridge(byte[] data, bool isWriteProtected)
    {
        Data = data;
        IsWriteProtected = isWriteProtected;
    }

    public byte[] Data { get; }

    public int SectorCount => Data.Length / SectorLength;

    /// <summary>The write-protect byte stored in the image.</summary>
    public bool IsWriteProtected { get; }

    public static ZxMdrCartridge Parse(ReadOnlySpan<byte> image)
    {
        int sectors = image.Length / SectorLength;
        int trailing = image.Length % SectorLength;
        if (sectors is < MinSectors or > MaxSectors || trailing > 1)
        {
            throw new InvalidDataException(
                $"Not a .mdr image: expected {MinSectors}–{MaxSectors} sectors of {SectorLength} bytes with an optional write-protect byte, got {image.Length} bytes.");
        }

        return new ZxMdrCartridge(
            image[..(sectors * SectorLength)].ToArray(),
            trailing == 1 && image[^1] != 0);
    }
}
