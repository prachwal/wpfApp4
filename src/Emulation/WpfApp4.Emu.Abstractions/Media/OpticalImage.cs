namespace WpfApp4.Emu.Abstractions.Media;

/// <summary>A data disc addressed by 2048-byte logical blocks (ISO 9660 / UDF data track). Read only: an optical drive of this kind never writes.</summary>
public interface IOpticalImage : IDisposable
{
    public const int SectorSize = 2048;

    /// <summary>Number of 2048-byte blocks on the disc.</summary>
    long TotalSectors { get; }

    /// <summary>Reads one block; a block past the end reads as zeros. <paramref name="destination"/> must hold <see cref="SectorSize"/> bytes.</summary>
    void ReadSector(long lba, Span<byte> destination);
}

/// <summary>Provides a content identity for an optical image used in a save state.</summary>
public interface IIdentifiedOpticalImage : IOpticalImage
{
    string GetContentIdentity();
}
