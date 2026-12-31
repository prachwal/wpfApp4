using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using WpfApp4.Emu.Abstractions.Media;

namespace WpfApp4.Emu.Media.Generic;

/// <summary>Atari 8-bit ATR/XFD disk image viewer.</summary>
public sealed class AtariAtrMediaFormat : IMediaFormat
{
    public string Id => "atari-atr";
    public string Name => "ATR / XFD";
    public string System => "Atari 8-bit";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".atr", ".xfd"];

    public int Probe(string fileName, ReadOnlySpan<byte> data)
    {
        if (data.Length >= 16 && data[0] == 0x96 && data[1] == 0x02) return 95;
        if (fileName.EndsWith(".xfd", StringComparison.OrdinalIgnoreCase) && data.Length >= 128 && data.Length % 128 == 0) return 85;
        return 0;
    }

    public IMediaImage Open(string fileName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        bool hasAtrHeader = data.Length >= 16 && data[0] == 0x96 && data[1] == 0x02;
        int headerSize = hasAtrHeader ? 16 : 0;
        int sectorSize = hasAtrHeader ? (data[4] | (data[5] << 8)) : (data.Length is 183_936 or 184_320 ? 256 : 128);
        if (sectorSize is not (128 or 256)) sectorSize = 128;

        int payloadLen = data.Length - headerSize;
        int totalSectors = sectorSize == 128 ? payloadLen / 128 : (payloadLen >= 384 ? 3 + (payloadLen - 384) / 256 : payloadLen / 256);
        int tracks = Math.Max(1, (totalSectors + 17) / 18);

        List<KeyValuePair<string, string>> props =
        [
            new("Format", hasAtrHeader ? "ATR" : "XFD"),
            new("Sector size", string.Create(CultureInfo.InvariantCulture, $"{sectorSize} B")),
            new("Sectors", totalSectors.ToString(CultureInfo.InvariantCulture)),
            new("Size", string.Create(CultureInfo.InvariantCulture, $"{data.Length} B"))
        ];

        return new RawDiskMediaImage(
            hasAtrHeader ? "ATR" : "XFD",
            System,
            Path.GetFileName(fileName),
            props,
            new DiskGeometryInfo(tracks, 1, sectorSize, static (_, _) => 18, FirstTrack: 0, FirstSector: 1),
            (_, track, sector) =>
            {
                int lba = track * 18 + (sector - 1);
                if (lba < 0 || lba >= totalSectors) return ReadOnlyMemory<byte>.Empty;
                int offset = headerSize + (sectorSize == 128 || lba < 3 ? lba * 128 : 384 + (lba - 3) * 256);
                int len = sectorSize == 256 && lba < 3 && data.Length - headerSize != 184_320 ? 128 : sectorSize;
                if (offset + len > data.Length) return ReadOnlyMemory<byte>.Empty;
                return data.AsMemory(offset, len);
            });
    }
}

/// <summary>Atari ST (.st, .msa) disk image viewer.</summary>
public sealed class AtariStMediaFormat : IMediaFormat
{
    public string Id => "atari-st";
    public string Name => "ST / MSA";
    public string System => "Atari ST";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".st", ".msa"];

    public int Probe(string fileName, ReadOnlySpan<byte> data)
    {
        if (fileName.EndsWith(".msa", StringComparison.OrdinalIgnoreCase) && data.Length >= 10 && data[0] == 0x0E && data[1] == 0x0F) return 95;
        if (fileName.EndsWith(".st", StringComparison.OrdinalIgnoreCase) && data.Length >= 512 && data.Length % 512 == 0) return 90;
        return 0;
    }

    public IMediaImage Open(string fileName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        bool isMsa = data.Length >= 10 && data[0] == 0x0E && data[1] == 0x0F;
        if (isMsa)
        {
            return new RawDiskMediaImage(
                "MSA",
                System,
                Path.GetFileName(fileName),
                [new("Format", "MSA (compressed)"), new("Size", string.Create(CultureInfo.InvariantCulture, $"{data.Length} B"))],
                new DiskGeometryInfo(1, 1, Math.Min(data.Length, 4096), static (_, _) => 1),
                (_, track, sector) => track == 0 && sector == 0 ? data.AsMemory(0, Math.Min(data.Length, 4096)) : ReadOnlyMemory<byte>.Empty);
        }

        (int tracks, int sides, int spt) = data.Length switch
        {
            368_640 => (80, 1, 9),
            409_600 => (80, 1, 10),
            737_280 => (80, 2, 9),
            819_200 => (80, 2, 10),
            1_474_560 => (80, 2, 18),
            _ => (Math.Max(1, data.Length / (512 * 9 * 2)), 2, 9)
        };

        return new RawDiskMediaImage(
            "ST",
            System,
            Path.GetFileName(fileName),
            [
                new("Format", "ST"),
                new("Size", string.Create(CultureInfo.InvariantCulture, $"{data.Length} B ({data.Length / 1024} KiB)")),
                new("Geometry", string.Create(CultureInfo.InvariantCulture, $"{tracks} tracks × {sides} sides × {spt} sectors × 512 B"))
            ],
            new DiskGeometryInfo(tracks, sides, 512, (_, _) => spt),
            (side, track, sector) =>
            {
                int offset = (((track * sides) + side) * spt + sector) * 512;
                if (offset < 0 || offset + 512 > data.Length) return ReadOnlyMemory<byte>.Empty;
                return data.AsMemory(offset, 512);
            });
    }
}

/// <summary>ZX Spectrum TR-DOS (.trd) disk image viewer.</summary>
public sealed class ZxTrdMediaFormat : IMediaFormat
{
    private const int SectorSize = 256;
    private const int SectorsPerTrack = 16;
    private const int DiskTypeOffset = (8 * SectorSize) + 0xE3;

    public string Id => "zx-trd";
    public string Name => "TRD (TR-DOS)";
    public string System => "ZX Spectrum";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".trd"];

    public int Probe(string fileName, ReadOnlySpan<byte> data)
    {
        if (data.Length < 9 * SectorSize || data.Length % SectorSize != 0) return 0;
        if (data[DiskTypeOffset] is not (0x16 or 0x17 or 0x18 or 0x19)) return 0;
        return fileName.EndsWith(".trd", StringComparison.OrdinalIgnoreCase) ? 95 : 55;
    }

    public IMediaImage Open(string fileName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        (int tracks, int sides) = data.Length > DiskTypeOffset ? data[DiskTypeOffset] switch
        {
            0x16 => (80, 2),
            0x17 => (40, 2),
            0x18 => (80, 1),
            0x19 => (40, 1),
            _ => (80, 2)
        } : (80, 2);

        return new RawDiskMediaImage(
            "TRD",
            System,
            Path.GetFileName(fileName),
            [
                new("Format", "TR-DOS (.trd)"),
                new("Size", string.Create(CultureInfo.InvariantCulture, $"{data.Length} B ({data.Length / 1024} KiB)")),
                new("Geometry", string.Create(CultureInfo.InvariantCulture, $"{tracks} tracks × {sides} sides × {SectorsPerTrack} sectors × {SectorSize} B"))
            ],
            new DiskGeometryInfo(tracks, sides, SectorSize, static (_, _) => SectorsPerTrack, FirstTrack: 0, FirstSector: 1),
            (side, track, sector) =>
            {
                int offset = ((((track * sides) + side) * SectorsPerTrack) + (sector - 1)) * SectorSize;
                if (offset < 0 || offset + SectorSize > data.Length) return ReadOnlyMemory<byte>.Empty;
                return data.AsMemory(offset, SectorSize);
            });
    }
}

/// <summary>Acorn Atom / BBC Micro SSD/DSD disk image viewer.</summary>
public sealed class AtomSsdMediaFormat : IMediaFormat
{
    public string Id => "acorn-ssd";
    public string Name => "SSD / DSD";
    public string System => "Acorn Atom / BBC";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".ssd", ".dsd"];

    public int Probe(string fileName, ReadOnlySpan<byte> data)
    {
        if (data.Length < 256 || data.Length % 256 != 0) return 0;
        if (fileName.EndsWith(".ssd", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".dsd", StringComparison.OrdinalIgnoreCase))
            return 90;
        return 0;
    }

    public IMediaImage Open(string fileName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        bool isDsd = fileName.EndsWith(".dsd", StringComparison.OrdinalIgnoreCase);
        int sides = isDsd ? 2 : 1;
        int tracks = Math.Max(1, Math.Min(80, (data.Length + 2559) / (sides * 10 * 256)));

        return new RawDiskMediaImage(
            isDsd ? "DSD" : "SSD",
            System,
            Path.GetFileName(fileName),
            [
                new("Format", isDsd ? "DSD" : "SSD"),
                new("Size", string.Create(CultureInfo.InvariantCulture, $"{data.Length} B ({data.Length / 1024} KiB)")),
                new("Geometry", string.Create(CultureInfo.InvariantCulture, $"{tracks} tracks × {sides} sides × 10 sectors × 256 B"))
            ],
            new DiskGeometryInfo(tracks, sides, 256, static (_, _) => 10),
            (side, track, sector) =>
            {
                int offset = (((track * sides) + side) * 10 + sector) * 256;
                if (offset < 0 || offset + 256 > data.Length) return ReadOnlyMemory<byte>.Empty;
                return data.AsMemory(offset, 256);
            });
    }
}

/// <summary>TRS-80 DMK disk image viewer.</summary>
public sealed class Trs80DmkMediaFormat : IMediaFormat
{
    public string Id => "trs80-dmk";
    public string Name => "DMK";
    public string System => "TRS-80";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".dmk"];

    public int Probe(string fileName, ReadOnlySpan<byte> data) =>
        fileName.EndsWith(".dmk", StringComparison.OrdinalIgnoreCase) && data.Length >= 16 ? 90 : 0;

    public IMediaImage Open(string fileName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        int tracks = Math.Max(1, (int)data[1]);
        int trackLen = data[2] | (data[3] << 8);
        int sides = (data[4] & 0x10) != 0 ? 1 : 2;
        if (trackLen <= 0) trackLen = 6400;

        return new RawDiskMediaImage(
            "DMK",
            System,
            Path.GetFileName(fileName),
            [
                new("Format", "DMK"),
                new("Tracks", tracks.ToString(CultureInfo.InvariantCulture)),
                new("Sides", sides.ToString(CultureInfo.InvariantCulture)),
                new("Track length", string.Create(CultureInfo.InvariantCulture, $"{trackLen} B"))
            ],
            new DiskGeometryInfo(tracks, sides, Math.Min(trackLen, 4096), static (_, _) => 1),
            (side, track, sector) =>
            {
                if (sector != 0) return ReadOnlyMemory<byte>.Empty;
                int offset = 16 + ((track * sides) + side) * trackLen;
                if (offset < 0 || offset >= data.Length) return ReadOnlyMemory<byte>.Empty;
                return data.AsMemory(offset, Math.Min(trackLen, data.Length - offset));
            });
    }
}

/// <summary>ImageDisk (.imd) viewer (used by Memotech MTX and vintage CP/M machines).</summary>
public sealed class MtxImdMediaFormat : IMediaFormat
{
    public string Id => "generic-imd";
    public string Name => "IMD (ImageDisk)";
    public string System => "MTX / CP/M";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".imd"];

    public int Probe(string fileName, ReadOnlySpan<byte> data) =>
        data.Length >= 4 && data[..4].SequenceEqual("IMD "u8) ? 95 : 0;

    public IMediaImage Open(string fileName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new RawDiskMediaImage(
            "IMD",
            System,
            Path.GetFileName(fileName),
            [new("Format", "ImageDisk (.imd)"), new("Size", string.Create(CultureInfo.InvariantCulture, $"{data.Length} B"))],
            new DiskGeometryInfo(1, 1, Math.Min(data.Length, 4096), static (_, _) => 1),
            (_, track, sector) => track == 0 && sector == 0 ? data.AsMemory(0, Math.Min(data.Length, 4096)) : ReadOnlyMemory<byte>.Empty);
    }
}

/// <summary>Sharp X68000 (.dim, .xdf) disk image viewer.</summary>
public sealed class X68000DiskMediaFormat : IMediaFormat
{
    public string Id => "x68000-disk";
    public string Name => "DIM / XDF";
    public string System => "Sharp X68000";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".dim", ".xdf"];

    public int Probe(string fileName, ReadOnlySpan<byte> data)
    {
        if (data.Length < 1024) return 0;
        if (fileName.EndsWith(".dim", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".xdf", StringComparison.OrdinalIgnoreCase))
            return 90;
        return 0;
    }

    public IMediaImage Open(string fileName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        bool isDim = fileName.EndsWith(".dim", StringComparison.OrdinalIgnoreCase);
        int headerSize = isDim ? 256 : 0;
        const int sectorSize = 1024;
        const int spt = 8;
        const int sides = 2;
        int tracks = Math.Max(1, (data.Length - headerSize) / (sectorSize * spt * sides));

        return new RawDiskMediaImage(
            isDim ? "DIM" : "XDF",
            System,
            Path.GetFileName(fileName),
            [
                new("Format", isDim ? "DIM" : "XDF"),
                new("Size", string.Create(CultureInfo.InvariantCulture, $"{data.Length} B ({data.Length / 1024} KiB)")),
                new("Geometry", string.Create(CultureInfo.InvariantCulture, $"{tracks} tracks × {sides} sides × {spt} sectors × {sectorSize} B"))
            ],
            new DiskGeometryInfo(tracks, sides, sectorSize, static (_, _) => spt, FirstTrack: 0, FirstSector: 1),
            (side, track, sector) =>
            {
                int offset = headerSize + (((track * sides) + side) * spt + (sector - 1)) * sectorSize;
                if (offset < 0 || offset + sectorSize > data.Length) return ReadOnlyMemory<byte>.Empty;
                return data.AsMemory(offset, sectorSize);
            });
    }
}

/// <summary>Apple Macintosh / Lisa DiskCopy 4.2 (.dc42) viewer.</summary>
public sealed class MacLisaDiskMediaFormat : IMediaFormat
{
    public string Id => "mac-dc42";
    public string Name => "DiskCopy 4.2 (DC42)";
    public string System => "Macintosh / Apple Lisa";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".dc42"];

    public int Probe(string fileName, ReadOnlySpan<byte> data)
    {
        if (data.Length >= 84 && data[82] == 0x01 && data[83] == 0x00)
            return fileName.EndsWith(".dc42", StringComparison.OrdinalIgnoreCase) ? 95 : 50;
        return 0;
    }

    public IMediaImage Open(string fileName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        int nameLen = Math.Min((int)data[0], 63);
        string title = nameLen > 0 ? Encoding.ASCII.GetString(data, 1, nameLen) : Path.GetFileName(fileName);
        int totalSectors = Math.Max(1, (data.Length - 84) / 512);
        const int spt = 12;
        int tracks = Math.Max(1, Math.Min((totalSectors + spt - 1) / spt, 80));

        return new RawDiskMediaImage(
            "DC42",
            System,
            title,
            [
                new("Format", "DiskCopy 4.2"),
                new("Size", string.Create(CultureInfo.InvariantCulture, $"{data.Length} B ({data.Length / 1024} KiB)")),
                new("Data sectors", totalSectors.ToString(CultureInfo.InvariantCulture))
            ],
            new DiskGeometryInfo(tracks, 1, 512, static (_, _) => spt),
            (_, track, sector) =>
            {
                int offset = 84 + (track * spt + sector) * 512;
                if (offset < 0 || offset + 512 > data.Length) return ReadOnlyMemory<byte>.Empty;
                return data.AsMemory(offset, 512);
            });
    }
}

/// <summary>Atari ST ACSI/AHDI hard disk image viewer with partition table support.</summary>
public sealed class AtariStHddMediaFormat : IMediaPartitionFormat
{
    private const int SectorSize = 512;
    private const int PartitionTableOffset = 0x1C6;
    private const int MaxMapTracks = 256;
    private const int MapSectorsPerTrack = 32;

    public string Id => "atari-st-hdd";
    public string Name => "AHDI Hard Disk";
    public string System => "Atari ST";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".hd", ".ahdi", ".img"];

    public int Probe(string fileName, ReadOnlySpan<byte> data)
    {
        if (data.Length < SectorSize || data.Length % SectorSize != 0) return 0;
        IReadOnlyList<MediaPartitionInfo> parts = ReadPartitions(data);
        if (parts.Count == 0) return 0;
        if (HasValidAhdiChecksum(data)) return 92;
        return fileName.EndsWith(".hd", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith(".ahdi", StringComparison.OrdinalIgnoreCase) ? 88 : 0;
    }

    public IReadOnlyList<MediaPartitionInfo> ReadPartitions(ReadOnlySpan<byte> data)
    {
        if (data.Length < SectorSize) return [];
        List<MediaPartitionInfo> partitions = [];
        for (int i = 0; i < 4; i++)
        {
            int entryOffset = PartitionTableOffset + (i * 12);
            ReadOnlySpan<byte> entry = data.Slice(entryOffset, 12);
            byte flag = entry[0];
            if ((flag & 0x01) == 0) continue;

            string id = Encoding.ASCII.GetString(entry.Slice(1, 3));
            if (id is not ("GEM" or "BGM" or "XGM" or "RAW" or "LNX" or "SWP")) continue;

            uint startLba = BinaryPrimitives.ReadUInt32BigEndian(entry.Slice(4, 4));
            uint sectors = BinaryPrimitives.ReadUInt32BigEndian(entry.Slice(8, 4));
            if (sectors == 0 || (long)startLba + sectors > data.Length / SectorSize) continue;

            partitions.Add(new MediaPartitionInfo(partitions.Count + 1, id, startLba, sectors, $"AHDI-{i + 1}"));
        }
        return partitions;
    }

    public IMediaImage Open(string fileName, byte[] data) => OpenPartition(fileName, data, 0);

    public IMediaImage OpenPartition(string fileName, byte[] data, int partition)
    {
        ArgumentNullException.ThrowIfNull(data);
        IReadOnlyList<MediaPartitionInfo> partitions = ReadPartitions(data);
        if (partitions.Count == 0)
            throw new InvalidDataException("Brak prawidłowych partycji AHDI w sektorze 0 obrazu.");

        MediaPartitionInfo chosen = partition == 0
            ? partitions[0]
            : partitions.FirstOrDefault(p => p.Number == partition);
        if (chosen.Number == 0)
            throw new InvalidDataException($"Brak partycji {partition} w tablicy AHDI (dostępne: 1..{partitions.Count}).");

        int tracks = Math.Max(1, (int)Math.Min((chosen.Sectors + MapSectorsPerTrack - 1) / MapSectorsPerTrack, MaxMapTracks));
        List<KeyValuePair<string, string>> properties =
        [
            new("Format", "Atari AHDI HDD"),
            new("Partition", string.Create(CultureInfo.InvariantCulture, $"{chosen.Number} ({chosen.TypeName})")),
            new("Start LBA", chosen.StartLba.ToString(CultureInfo.InvariantCulture)),
            new("Sectors", chosen.Sectors.ToString(CultureInfo.InvariantCulture)),
            new("Size", string.Create(CultureInfo.InvariantCulture, $"{data.Length} B ({data.Length / 1024 / 1024} MiB)"))
        ];

        return new RawDiskMediaImage(
            "AHDI",
            System,
            chosen.Name ?? Path.GetFileName(fileName),
            properties,
            new DiskGeometryInfo(tracks, 1, SectorSize, static (_, _) => MapSectorsPerTrack),
            (_, track, sector) =>
            {
                long relLba = ((long)track * MapSectorsPerTrack) + sector;
                if (relLba < 0 || relLba >= chosen.Sectors) return ReadOnlyMemory<byte>.Empty;
                long offset = (chosen.StartLba + relLba) * SectorSize;
                if (offset < 0 || offset + SectorSize > data.Length) return ReadOnlyMemory<byte>.Empty;
                return data.AsMemory((int)offset, SectorSize);
            });
    }

    private static bool HasValidAhdiChecksum(ReadOnlySpan<byte> data)
    {
        if (data.Length < SectorSize) return false;
        ushort sum = 0;
        for (int i = 0; i < SectorSize; i += 2)
            sum += BinaryPrimitives.ReadUInt16BigEndian(data.Slice(i, 2));
        return sum == 0x1234;
    }
}

/// <summary>Fallback LBA viewer for raw hard disk images without MBR/RDB/AHDI partition tables.</summary>
public sealed class RawHddMediaFormat : IMediaFormat
{
    private const int SectorSize = 512;
    private const int MinSize = 1_048_576; // 1 MiB
    private const int MaxMapTracks = 256;
    private const int MapSectorsPerTrack = 32;

    public string Id => "raw-hdd";
    public string Name => "Raw Hard Disk (LBA)";
    public string System => "Generic HDD";
    public MediaKind Kind => MediaKind.Disk;
    public IReadOnlyList<string> Extensions { get; } = [".img", ".hdd", ".hd"];

    public int Probe(string fileName, ReadOnlySpan<byte> data)
    {
        if (data.Length < MinSize || data.Length % SectorSize != 0) return 0;
        bool knownExt = fileName.EndsWith(".img", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith(".hdd", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith(".hd", StringComparison.OrdinalIgnoreCase);
        return knownExt ? 30 : 0;
    }

    public IMediaImage Open(string fileName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        int totalSectors = data.Length / SectorSize;
        int tracks = Math.Max(1, Math.Min((totalSectors + MapSectorsPerTrack - 1) / MapSectorsPerTrack, MaxMapTracks));
        List<KeyValuePair<string, string>> properties =
        [
            new("Format", "Raw HDD (no partition table)"),
            new("Size", string.Create(CultureInfo.InvariantCulture, $"{data.Length} B ({data.Length / 1024 / 1024} MiB)")),
            new("Sectors", totalSectors.ToString(CultureInfo.InvariantCulture))
        ];

        return new RawDiskMediaImage(
            "RAW HDD",
            System,
            Path.GetFileName(fileName),
            properties,
            new DiskGeometryInfo(tracks, 1, SectorSize, static (_, _) => MapSectorsPerTrack),
            (_, track, sector) =>
            {
                long offset = (((long)track * MapSectorsPerTrack) + sector) * SectorSize;
                if (offset < 0 || offset + SectorSize > data.Length) return ReadOnlyMemory<byte>.Empty;
                return data.AsMemory((int)offset, SectorSize);
            });
    }
}
