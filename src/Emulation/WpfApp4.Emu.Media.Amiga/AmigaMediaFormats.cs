using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using WpfApp4.Emu.Abstractions.Media;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.Media.Amiga;

internal static class AmigaMediaHelper
{
    internal const int Tracks = 80;
    internal const int Sides = 2;
    internal const int SectorsPerTrack = 11;
    internal const int SectorSize = 512;
    internal const int RootBlockSector = 880; // Track 40, Side 0, Sector 0

    internal static IMediaImage OpenStandardAdf(string fileName, string formatName, byte[] adf, IReadOnlyList<KeyValuePair<string, string>>? extraProperties = null)
    {
        string fs = ReadBootBlockSignature(adf);
        string volumeName = ReadVolumeName(adf);
        string title = string.IsNullOrWhiteSpace(volumeName) ? Path.GetFileName(fileName) : volumeName;

        List<KeyValuePair<string, string>> properties =
        [
            new("Format", formatName),
            new("Filesystem", fs),
            new("Size", string.Create(CultureInfo.InvariantCulture, $"{adf.Length} B ({adf.Length / 1024} KiB)")),
            new("Geometry", "80 tracks × 2 sides × 11 sectors × 512 B")
        ];
        if (extraProperties is not null)
        {
            properties.AddRange(extraProperties);
        }

        DiskGeometryInfo geometry = new(Tracks, Sides, SectorSize, static (_, _) => SectorsPerTrack);
        return new RawDiskMediaImage(
            formatName,
            "Commodore Amiga",
            title,
            properties,
            geometry,
            (side, track, sector) =>
            {
                if ((uint)track >= Tracks || (uint)side >= Sides || (uint)sector >= SectorsPerTrack)
                    return ReadOnlyMemory<byte>.Empty;
                int offset = (((track * Sides) + side) * SectorsPerTrack + sector) * SectorSize;
                return adf.AsMemory(offset, SectorSize);
            },
            (side, track, sector) =>
            {
                int lba = ((track * Sides) + side) * SectorsPerTrack + sector;
                if (lba is 0 or 1) return new SectorInfo(SectorState.System, Note: "Bootblock");
                if (lba == RootBlockSector) return new SectorInfo(SectorState.System, Note: "Root block");
                return new SectorInfo(SectorState.Used);
            });
    }

    internal static IMediaImage OpenExtendedAdf(string fileName, string formatName, byte[] extAdf, IReadOnlyList<KeyValuePair<string, string>>? extraProperties = null)
    {
        string magic = extAdf.Length >= 8 ? Encoding.ASCII.GetString(extAdf, 0, 8) : "EXT";
        List<KeyValuePair<string, string>> properties =
        [
            new("Format", formatName),
            new("Container", magic),
            new("Size", string.Create(CultureInfo.InvariantCulture, $"{extAdf.Length} B ({extAdf.Length / 1024} KiB)"))
        ];
        if (extraProperties is not null)
        {
            properties.AddRange(extraProperties);
        }

        // Parse track slices for UAE--ADF (EXT1) or UAE-1ADF (EXT2) directly for track browsing.
        (int Offset, int Length)[] slices = ParseExtendedSlices(extAdf);
        DiskGeometryInfo geometry = new(Tracks, Sides, 512, static (_, _) => 1);
        return new RawDiskMediaImage(
            formatName,
            "Commodore Amiga",
            Path.GetFileName(fileName),
            properties,
            geometry,
            (side, track, sector) =>
            {
                if (sector != 0) return ReadOnlyMemory<byte>.Empty;
                int idx = track * Sides + side;
                if ((uint)idx >= (uint)slices.Length) return ReadOnlyMemory<byte>.Empty;
                (int offset, int length) = slices[idx];
                if (length <= 0 || (long)offset + length > extAdf.Length) return ReadOnlyMemory<byte>.Empty;
                return extAdf.AsMemory(offset, length);
            });
    }

    private static (int Offset, int Length)[] ParseExtendedSlices(byte[] data)
    {
        (int Offset, int Length)[] slices = new (int, int)[Tracks * Sides];
        if (data.Length >= 8 + Tracks * Sides * 4 && data.AsSpan(0, 8).SequenceEqual("UAE--ADF"u8))
        {
            int payload = 8 + Tracks * Sides * 4;
            for (int i = 0; i < slices.Length; i++)
            {
                int len = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(8 + i * 4 + 2, 2));
                if (payload + len <= data.Length)
                {
                    slices[i] = (payload, len);
                    payload += len;
                }
            }
        }
        else if (data.Length >= 12 && data.AsSpan(0, 8).SequenceEqual("UAE-1ADF"u8))
        {
            int count = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(10, 2));
            int headerEnd = 12 + count * 12;
            int payload = headerEnd;
            if (headerEnd <= data.Length)
            {
                for (int i = 0; i < count; i++)
                {
                    uint avail = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(12 + i * 12 + 4, 4));
                    if (i < slices.Length && (long)payload + avail <= data.Length)
                    {
                        slices[i] = (payload, (int)avail);
                    }
                    payload += (int)avail;
                }
            }
        }
        return slices;
    }

    private static string ReadBootBlockSignature(byte[] adf)
    {
        if (adf.Length < 4 || adf[0] != (byte)'D' || adf[1] != (byte)'O' || adf[2] != (byte)'S')
            return "Custom / Non-DOS";
        return adf[3] switch
        {
            0 => "OFS (DOS\\0)",
            1 => "FFS (DOS\\1)",
            2 => "OFS INTL (DOS\\2)",
            3 => "FFS INTL (DOS\\3)",
            4 => "OFS DC (DOS\\4)",
            5 => "FFS DC (DOS\\5)",
            _ => string.Create(CultureInfo.InvariantCulture, $"DOS\\{adf[3]}")
        };
    }

    private static string ReadVolumeName(byte[] adf)
    {
        int offset = RootBlockSector * SectorSize;
        if (adf.Length < offset + SectorSize) return string.Empty;
        // AmigaDOS root block stores BCPL volume name at offset 0x1B0 (length byte + ASCII chars).
        int nameLen = adf[offset + 0x1B0];
        if (nameLen is <= 0 or > 30) return string.Empty;
        for (int i = 0; i < nameLen; i++)
        {
            byte b = adf[offset + 0x1B1 + i];
            if (b is < 0x20 or > 0x7E) return string.Empty;
        }
        return Encoding.ASCII.GetString(adf, offset + 0x1B1, nameLen);
    }
}

public sealed class AmigaAdfMediaFormat : IMediaFormat
{
    public string Id => "amiga-adf";
    public string Name => "ADF (Amiga Disk File)";
    public string System => "Commodore Amiga";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".adf"];

    public int Probe(string fileName, ReadOnlySpan<byte> data)
    {
        if (AmigaFloppy.IsExtendedAdf(data)) return 98;
        if (data.Length == AmigaFloppy.ImageBytes)
            return fileName.EndsWith(".adf", StringComparison.OrdinalIgnoreCase) ? 95 : 50;
        return 0;
    }

    public IMediaImage Open(string fileName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (AmigaFloppy.IsExtendedAdf(data))
            return AmigaMediaHelper.OpenExtendedAdf(fileName, "Extended ADF", data);
        if (data.Length != AmigaFloppy.ImageBytes)
            throw new InvalidDataException($"An ADF image must be {AmigaFloppy.ImageBytes} bytes (got {data.Length}).");
        return AmigaMediaHelper.OpenStandardAdf(fileName, "ADF", data);
    }
}

public sealed class AmigaDmsMediaFormat : IMediaFormat
{
    public string Id => "amiga-dms";
    public string Name => "DMS (Disk Masher)";
    public string System => "Commodore Amiga";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".dms"];

    public int Probe(string fileName, ReadOnlySpan<byte> data) =>
        AmigaDmsDecoder.IsDms(data) ? 98 : 0;

    public IMediaImage Open(string fileName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        byte[] adf = AmigaDmsDecoder.DecodeToAdf(data);
        return AmigaMediaHelper.OpenStandardAdf(fileName, "DMS (decoded)", adf,
            [new("Source size", string.Create(CultureInfo.InvariantCulture, $"{data.Length} B"))]);
    }
}

public sealed class AmigaScpMediaFormat : IMediaFormat
{
    public string Id => "amiga-scp";
    public string Name => "SCP (SuperCard Pro Flux)";
    public string System => "Commodore Amiga";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".scp"];

    public int Probe(string fileName, ReadOnlySpan<byte> data) =>
        AmigaScpDecoder.IsScp(data) ? 98 : 0;

    public IMediaImage Open(string fileName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        byte[] extAdf = AmigaScpDecoder.DecodeToExtendedAdf(data);
        return AmigaMediaHelper.OpenExtendedAdf(fileName, "SCP (decoded MFM)", extAdf,
            [new("Source flux size", string.Create(CultureInfo.InvariantCulture, $"{data.Length} B"))]);
    }
}

public sealed class AmigaHdfMediaFormat : IMediaFormat
{
    private const int SectorSize = 512;

    public string Id => "amiga-hdf";
    public string Name => "HDF (Amiga Hard Disk)";
    public string System => "Commodore Amiga";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".hdf"];

    public int Probe(string fileName, ReadOnlySpan<byte> data)
    {
        if (!fileName.EndsWith(".hdf", StringComparison.OrdinalIgnoreCase)) return 0;
        return data.Length >= SectorSize && data.Length % SectorSize == 0 ? 90 : 0;
    }

    public IMediaImage Open(string fileName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        int totalSectors = data.Length / SectorSize;
        const int sectorsPerTrack = 32;
        int tracks = Math.Max(1, Math.Min(totalSectors / sectorsPerTrack, 256));
        bool isRdb = data.Length >= 4 && data.AsSpan(0, 4).SequenceEqual("RDSK"u8);

        List<KeyValuePair<string, string>> properties =
        [
            new("Format", "HDF"),
            new("Partitioning", isRdb ? "RDB (RDSK)" : "Single volume / Raw"),
            new("Size", string.Create(CultureInfo.InvariantCulture, $"{data.Length} B ({data.Length / 1024 / 1024} MiB)")),
            new("Sectors", totalSectors.ToString(CultureInfo.InvariantCulture))
        ];

        DiskGeometryInfo geometry = new(tracks, 1, SectorSize, static (_, _) => sectorsPerTrack);
        return new RawDiskMediaImage(
            "HDF",
            "Commodore Amiga",
            Path.GetFileName(fileName),
            properties,
            geometry,
            (_, track, sector) =>
            {
                long offset = ((long)track * sectorsPerTrack + sector) * SectorSize;
                if (offset < 0 || offset + SectorSize > data.Length) return ReadOnlyMemory<byte>.Empty;
                return data.AsMemory((int)offset, SectorSize);
            });
    }
}
