using System.ComponentModel;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions.Media;
using WpfApp4.Emu.Media.Commodore;
using WpfApp4.Modules.Media;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Media.Tests;

public sealed class MediaViewModelTests
{
    private sealed class CustomDummyFormat : IMediaFormat
    {
        public string Id => "dummy";
        public string Name => "DUMMY";
        public string System => "Custom Retro";
        public MediaKind Kind => MediaKind.Disk;
        public IReadOnlyList<string> Extensions => [".dmy"];

        public int Probe(string fileName, ReadOnlySpan<byte> data) =>
            fileName.EndsWith(".dmy", StringComparison.OrdinalIgnoreCase) ? 90 : 0;

        public IMediaImage Open(string fileName, byte[] data) => new DummyImage(fileName, data);

        private sealed class DummyImage(string fileName, byte[] data) : IMediaImage
        {
            public string FormatName => "DUMMY";
            public string System => "Custom Retro";
            public MediaKind Kind => MediaKind.Disk;
            public string Title => fileName;
            public IReadOnlyList<KeyValuePair<string, string>> Properties { get; } = [new("Size", $"{data.Length} B")];
            public IReadOnlyList<MediaEntry> Entries { get; } = [new MediaEntry(0, "README.TXT", "TXT", data.Length, "Custom")];
            public DiskGeometryInfo? Geometry => null;
            public IReadOnlyList<TapeSegment> Segments => [];
            public SectorInfo GetSector(int side, int track, int sector) => new(SectorState.Unknown);
            public ReadOnlyMemory<byte> ReadSector(int side, int track, int sector) => ReadOnlyMemory<byte>.Empty;
            public ReadOnlyMemory<byte> ReadEntry(MediaEntry entry) => data;
            public MediaPreview Preview(MediaEntry entry) => new(entry.Name, Encoding.ASCII.GetString(data), "ASCII", data);
            public IReadOnlyList<(int Side, int Track, int Sector)> SectorsOf(MediaEntry entry) => [];
        }
    }

    private static MediaFormatRegistry CreateDefaultRegistry() => new(
    [
        new D64MediaFormat(),
        new D71MediaFormat(),
        new D81MediaFormat(),
        new G64MediaFormat(),
        new T64MediaFormat(),
        new CbmTapMediaFormat(),
        new P00MediaFormat()
    ]);

    [Fact]
    public void CreateBlankD64_ImportBasicPrg_AndDeleteEntry_WorksEndToEnd()
    {
        MediaViewModel vm = new(CreateDefaultRegistry(), new StubLocalizationService(), new NoProgramMounts());

        Assert.True(vm.CreateBlankD64("TEST DISK"));
        Assert.True(vm.HasImage);
        Assert.True(vm.CanEditImage);
        Assert.Empty(vm.Entries);

        // Minimal C64 BASIC V2 PRG: load addr $0801 + "10 PRINT \"HI\""
        byte[] basicPrg =
        [
            0x01, 0x08,             // Load address $0801
            0x0E, 0x08,             // Next line pointer $080E
            0x0A, 0x00,             // Line 10
            0x99,                   // PRINT token
            0x20, 0x22, 0x48, 0x49, 0x22, //  "HI"
            0x00,                   // End of line
            0x00, 0x00              // End of program
        ];

        Assert.True(vm.ImportPrgToCurrentD64("HELLO", basicPrg));
        MediaEntry entry = Assert.Single(vm.Entries);
        Assert.Equal("HELLO", entry.Name);
        Assert.Equal("PRG", entry.Type);
        Assert.NotNull(vm.SelectedEntry);
        Assert.Contains("10 PRINT \"HI\"", vm.PreviewText, StringComparison.Ordinal);
        Assert.Contains("01 08 0E 08", vm.HexDumpText, StringComparison.Ordinal);
        Assert.Contains("T", vm.SectorsSummaryText, StringComparison.Ordinal);

        vm.DeleteSelectedEntryCommand.Execute(null);
        Assert.Empty(vm.Entries);
    }

    [Fact]
    public void MediaFormatRegistry_SupportsPluggingInCustomFormatsWithoutChangingViewModel()
    {
        MediaFormatRegistry registry = new([new D64MediaFormat(), new CustomDummyFormat()]);
        MediaViewModel vm = new(registry, new StubLocalizationService(), new NoProgramMounts());

        Assert.Contains("DUMMY (.dmy)", vm.SupportedFormatsSummary, StringComparison.Ordinal);

        byte[] payload = "HELLO RETRO"u8.ToArray();
        Assert.True(vm.LoadImageBytes("sample.dmy", payload));
        Assert.True(vm.HasImage);
        Assert.False(vm.CanEditImage);
        Assert.Single(vm.Entries);
        Assert.Equal("HELLO RETRO", vm.PreviewText);
    }

    [Fact]
    public void FileDropBehavior_And_DropFilesCommand_OpenDroppedImage()
    {
        Exception? threadError = null;
        Thread sta = new(() =>
        {
            try
            {
                MediaFormatRegistry registry = new([new D64MediaFormat(), new CustomDummyFormat()]);
                MediaViewModel vm = new(registry, new StubLocalizationService(), new NoProgramMounts());
                System.Windows.Controls.Border target = new();
                Assert.False(target.AllowDrop);

                Behaviors.FileDropBehavior.SetDropCommand(target, vm.DropFilesCommand);
                Assert.True(target.AllowDrop);
                Assert.Same(vm.DropFilesCommand, Behaviors.FileDropBehavior.GetDropCommand(target));

                string tempDmy = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"wpfapp4-drop-{Guid.NewGuid():N}.dmy");
                try
                {
                    System.IO.File.WriteAllBytes(tempDmy, "HELLO RETRO"u8.ToArray());
                    vm.DropFilesCommand.Execute(new[] { tempDmy });

                    Assert.True(vm.HasImage);
                    Assert.Single(vm.Entries);
                    Assert.Equal("HELLO RETRO", vm.PreviewText);
                }
                finally
                {
                    if (System.IO.File.Exists(tempDmy))
                    {
                        System.IO.File.Delete(tempDmy);
                    }
                }

                Behaviors.FileDropBehavior.SetDropCommand(target, null);
                Assert.False(target.AllowDrop);
            }
            catch (Exception ex)
            {
                threadError = ex;
            }
        });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        sta.Join();

        Assert.Null(threadError);
    }

    private sealed class CustomPartitionFormat : IMediaPartitionFormat
    {
        public string Id => "custom-part";
        public string Name => "PART";
        public string System => "Custom OS";
        public MediaKind Kind => MediaKind.Disk;
        public IReadOnlyList<string> Extensions => [".cpart"];

        public int Probe(string fileName, ReadOnlySpan<byte> data) =>
            fileName.EndsWith(".cpart", StringComparison.OrdinalIgnoreCase) ? 90 : 0;

        public IReadOnlyList<MediaPartitionInfo> ReadPartitions(ReadOnlySpan<byte> data) =>
            [new MediaPartitionInfo(1, "CustomFS", 2048, 4096)];

        public IMediaImage Open(string fileName, byte[] data) => OpenPartition(fileName, data, 0);

        public IMediaImage OpenPartition(string fileName, byte[] data, int partition) =>
            new CustomDummyFormat().Open(fileName, data);
    }

    [Fact]
    public void MediaFormatRegistryDeduplicatesByIdCaseInsensitively()
    {
        MediaFormatRegistry registry = new([new D64MediaFormat(), new D64MediaFormat(), new CustomDummyFormat()]);
        Assert.Equal(2, registry.Formats.Count);
    }

    [Fact]
    public void MediaViewModelPopulatesPartitionsFromGenericInterface()
    {
        MediaFormatRegistry registry = new([new CustomPartitionFormat()]);
        MediaViewModel vm = new(registry, new StubLocalizationService(), new NoProgramMounts());

        Assert.True(vm.LoadImageBytes("disk.cpart", "DATA"u8.ToArray()));
        Assert.True(vm.HasPartitions);
        Assert.Equal(2, vm.Partitions.Count); // entry 0 (first FAT/volume) + partition 1
        Assert.Equal(1, vm.Partitions[1].Number);
    }

    [Fact]
    public void MediaModuleAutoDiscoversMediaFormatsFromMediaAssemblies()
    {
        ServiceCollection services = new();
        IConfiguration configuration = new ConfigurationBuilder().Build();
        new MediaModule().RegisterServices(services, configuration);

        using ServiceProvider provider = services.BuildServiceProvider();
        MediaFormatRegistry registry = provider.GetRequiredService<MediaFormatRegistry>();

        Assert.Contains(registry.Formats, static f => f.Id == "d64");
        Assert.Contains(registry.Formats, static f => f.Id == "fat12");
        Assert.Contains(registry.Formats, static f => f.Id == "pc-hdd");
        Assert.Contains(registry.Formats, static f => f.Id == "amiga-adf");
        Assert.Contains(registry.Formats, static f => f.Id == "amiga-dms");
        Assert.Contains(registry.Formats, static f => f.Id == "amiga-scp");
        Assert.Contains(registry.Formats, static f => f.Id == "amiga-hdf");
        Assert.Contains(registry.Formats, static f => f.Id == "atari-atr");
        Assert.Contains(registry.Formats, static f => f.Id == "atari-st");
        Assert.Contains(registry.Formats, static f => f.Id == "zx-trd");
        Assert.Contains(registry.Formats, static f => f.Id == "acorn-ssd");
        Assert.Contains(registry.Formats, static f => f.Id == "trs80-dmk");
        Assert.Contains(registry.Formats, static f => f.Id == "generic-imd");
        Assert.Contains(registry.Formats, static f => f.Id == "x68000-disk");
        Assert.Contains(registry.Formats, static f => f.Id == "mac-dc42");
        Assert.Contains(registry.Formats, static f => f.Id == "atari-st-hdd");
        Assert.Contains(registry.Formats, static f => f.Id == "raw-hdd");
    }

    [Fact]
    public void AutoDiscoveredAmigaAndGenericFormatsOpenViaUnifiedContract()
    {
        ServiceCollection services = new();
        new MediaModule().RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();
        MediaFormatRegistry registry = provider.GetRequiredService<MediaFormatRegistry>();
        MediaViewModel vm = new(registry, new StubLocalizationService(), new NoProgramMounts());

        // Synthetic 880 KiB AmigaDOS OFS ADF with volume label "TESTVOL" in root block 880.
        byte[] adf = new byte[80 * 2 * 11 * 512];
        "DOS\0"u8.CopyTo(adf);
        int rootOffset = 880 * 512;
        adf[rootOffset + 0x1B0] = 7;
        "TESTVOL"u8.CopyTo(adf.AsSpan(rootOffset + 0x1B1));
        Assert.True(vm.LoadImageBytes("workbench.adf", adf));
        Assert.Equal("TESTVOL", vm.ImageTitle);
        Assert.Equal(160, vm.Entries.Count); // 80 tracks * 2 sides

        // Synthetic Atari 8-bit ATR (single density, 720 sectors * 128 B).
        byte[] atr = new byte[16 + 720 * 128];
        atr[0] = 0x96;
        atr[1] = 0x02;
        atr[4] = 128;
        Assert.True(vm.LoadImageBytes("game.atr", atr));
        Assert.Equal(40, vm.Entries.Count);

        // Synthetic ZX Spectrum TR-DOS (.trd) 80 tracks, 2 sides.
        byte[] trd = new byte[9 * 256];
        trd[(8 * 256) + 0xE3] = 0x16;
        Assert.True(vm.LoadImageBytes("demo.trd", trd));
        Assert.Equal(160, vm.Entries.Count);

        // Synthetic extended ADF (UAE--ADF EXT1).
        byte[] extAdf = new byte[8 + (160 * 4) + 128];
        "UAE--ADF"u8.CopyTo(extAdf);
        extAdf[8 + 3] = 128; // track 0 length = 128
        Assert.True(vm.LoadImageBytes("protected.adf", extAdf));
        Assert.Equal(160, vm.Entries.Count);
        Assert.NotNull(vm.Image);
        Assert.Equal(128, vm.Image.ReadSector(0, 0, 0).Length);

        // Synthetic Amiga DMS (mode 0 = NOCOMP, track 0 = 11264 bytes).
        byte[] dms = BuildMinimalDms(track0FirstByte: 0xAB);
        Assert.True(vm.LoadImageBytes("archive.dms", dms));
        Assert.Equal(160, vm.Entries.Count);
        Assert.Equal(0xAB, vm.Image.ReadSector(0, 0, 0).Span[0]);

        // Synthetic Amiga SCP with a single track containing valid MFM transitions.
        byte[] scp = BuildMinimalScp();
        Assert.True(vm.LoadImageBytes("flux.scp", scp));
        Assert.Equal(160, vm.Entries.Count);

        // Synthetic Amiga HDF raw (no RDB).
        byte[] hdf = new byte[32 * 512];
        Assert.True(vm.LoadImageBytes("dh0.hdf", hdf));
        Assert.Contains(vm.ImageProperties, static p => p.Key == "Partitioning" && p.Value == "Single volume / Raw");
        Assert.False(vm.HasPartitions);

        // Synthetic Atari ST (.st 720 KiB and .msa).
        byte[] st = new byte[737_280];
        Assert.True(vm.LoadImageBytes("disk.st", st));
        Assert.Equal(160, vm.Entries.Count);
        byte[] msa = new byte[128];
        msa[0] = 0x0E;
        msa[1] = 0x0F;
        Assert.True(vm.LoadImageBytes("disk.msa", msa));
        Assert.Single(vm.Entries);

        // Synthetic Acorn SSD and DSD.
        Assert.True(vm.LoadImageBytes("disc.ssd", new byte[40 * 10 * 256]));
        Assert.Equal(40, vm.Entries.Count);
        Assert.True(vm.LoadImageBytes("disc.dsd", new byte[40 * 2 * 10 * 256]));
        Assert.Equal(80, vm.Entries.Count);

        // Synthetic TRS-80 DMK.
        byte[] dmk = new byte[16 + (40 * 2 * 6400)];
        dmk[1] = 40;
        dmk[2] = 6400 & 0xFF;
        dmk[3] = 6400 >> 8;
        Assert.True(vm.LoadImageBytes("trs.dmk", dmk));
        Assert.Equal(80, vm.Entries.Count);

        // Synthetic ImageDisk (.imd).
        byte[] imd = "IMD 1.18: Test"u8.ToArray();
        Assert.True(vm.LoadImageBytes("cpm.imd", imd));
        Assert.Single(vm.Entries);

        // Synthetic Sharp X68000 (.dim and .xdf).
        Assert.True(vm.LoadImageBytes("game.xdf", new byte[77 * 2 * 8 * 1024]));
        Assert.Equal(154, vm.Entries.Count);
        Assert.True(vm.LoadImageBytes("game.dim", new byte[256 + (77 * 2 * 8 * 1024)]));
        Assert.Equal(154, vm.Entries.Count);

        // Synthetic Macintosh / Lisa DiskCopy 4.2 (.dc42).
        byte[] dc42 = new byte[84 + (12 * 512)];
        dc42[0] = 6;
        "MACDSK"u8.CopyTo(dc42.AsSpan(1));
        dc42[82] = 0x01;
        dc42[83] = 0x00;
        Assert.True(vm.LoadImageBytes("sys.dc42", dc42));
        Assert.Equal("MACDSK", vm.ImageTitle);
        Assert.Single(vm.Entries);
    }

    [Fact]
    public void HddFormatsSupportAmigaRdbAtariAhdiAndRawFallback()
    {
        ServiceCollection services = new();
        new MediaModule().RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();
        MediaFormatRegistry registry = provider.GetRequiredService<MediaFormatRegistry>();
        MediaViewModel vm = new(registry, new StubLocalizationService(), new NoProgramMounts());

        // 1. Amiga RDB (.hdf) with two partitions: DH0 (cyl 1..2, DOS\1) and DH1 (cyl 3..4, DOS\3).
        byte[] rdb = BuildMinimalAmigaRdbHdf();
        IMediaFormat? rdbFormat = registry.Detect("workbench.hdf", rdb);
        Assert.NotNull(rdbFormat);
        Assert.Equal("amiga-hdf", rdbFormat.Id);
        Assert.Equal(98, rdbFormat.Probe("workbench.hdf", rdb));

        IMediaPartitionFormat rdbPartFormat = Assert.IsAssignableFrom<IMediaPartitionFormat>(rdbFormat);
        IReadOnlyList<MediaPartitionInfo> rdbParts = rdbPartFormat.ReadPartitions(rdb);
        Assert.Equal(2, rdbParts.Count);
        Assert.Equal("DH0", rdbParts[0].Name);
        Assert.Equal("FFS (DOS\\1)", rdbParts[0].TypeName);
        Assert.Equal("DH1", rdbParts[1].Name);
        Assert.Equal("FFS INTL (DOS\\3)", rdbParts[1].TypeName);

        Assert.True(vm.LoadImageBytes("workbench.hdf", rdb, partition: 1));
        Assert.True(vm.HasPartitions);
        Assert.Equal(3, vm.Partitions.Count); // entry 0 + DH0 + DH1
        Assert.StartsWith("DH0:", vm.Partitions[1].Label, StringComparison.Ordinal);
        Assert.Equal(0xD0, vm.Image!.ReadSector(0, 0, 0).Span[0]);

        Assert.True(vm.LoadImageBytes("workbench.hdf", rdb, partition: 2));
        Assert.Equal(0xD1, vm.Image!.ReadSector(0, 0, 0).Span[0]);

        // 2. Atari ST AHDI (.hd) with two partitions: GEM (LBA 1..16) and BGM (LBA 17..32), checksum 0x1234.
        byte[] ahdi = BuildMinimalAtariAhdiHd();
        IMediaFormat? ahdiFormat = registry.Detect("atari.hd", ahdi);
        Assert.NotNull(ahdiFormat);
        Assert.Equal("atari-st-hdd", ahdiFormat.Id);
        Assert.Equal(92, ahdiFormat.Probe("atari.hd", ahdi));

        Assert.True(vm.LoadImageBytes("atari.hd", ahdi, partition: 1));
        Assert.True(vm.HasPartitions);
        Assert.Equal(0xA1, vm.Image!.ReadSector(0, 0, 0).Span[0]);

        Assert.True(vm.LoadImageBytes("atari.hd", ahdi, partition: 2));
        Assert.Equal(0xA2, vm.Image!.ReadSector(0, 0, 0).Span[0]);

        // 3. Raw HDD fallback (.hdd, 1 MiB, no MBR/RDB/AHDI).
        byte[] rawHdd = new byte[1_048_576];
        rawHdd[0] = 0x5E;
        IMediaFormat? rawFormat = registry.Detect("blank.hdd", rawHdd);
        Assert.NotNull(rawFormat);
        Assert.Equal("raw-hdd", rawFormat.Id);
        Assert.Equal(30, rawFormat.Probe("blank.hdd", rawHdd));
        Assert.True(vm.LoadImageBytes("blank.hdd", rawHdd));
        Assert.Equal(0x5E, vm.Image!.ReadSector(0, 0, 0).Span[0]);
    }

    private static byte[] BuildMinimalAmigaRdbHdf()
    {
        const int sectorSize = 512;
        const int surfaces = 1;
        const int blocksPerTrack = 16;
        // 5 cylinders (0 = RDB/PART, 1..2 = DH0, 3..4 = DH1).
        byte[] hdf = new byte[5 * surfaces * blocksPerTrack * sectorSize];

        // RDSK at sector 0; partition list starts at sector 1.
        "RDSK"u8.CopyTo(hdf);
        WriteUInt32Be(hdf, 28, 1);

        // PART 0 at sector 1 (DH0, cyl 1..2, DOS\1), next = sector 2.
        WriteRdbPart(hdf, sector: 1, nextSector: 2, name: "DH0", surfaces, blocksPerTrack, lowCyl: 1, highCyl: 2, dosFlag: 1);
        // PART 1 at sector 2 (DH1, cyl 3..4, DOS\3), next = 0xFFFFFFFF.
        WriteRdbPart(hdf, sector: 2, nextSector: 0xFFFFFFFFu, name: "DH1", surfaces, blocksPerTrack, lowCyl: 3, highCyl: 4, dosFlag: 3);

        // Marker bytes at start of each partition.
        hdf[1 * surfaces * blocksPerTrack * sectorSize] = 0xD0;
        hdf[3 * surfaces * blocksPerTrack * sectorSize] = 0xD1;
        return hdf;
    }

    private static void WriteRdbPart(
        byte[] hdf,
        int sector,
        uint nextSector,
        string name,
        uint surfaces,
        uint blocksPerTrack,
        uint lowCyl,
        uint highCyl,
        byte dosFlag)
    {
        int offset = sector * 512;
        "PART"u8.CopyTo(hdf.AsSpan(offset, 4));
        WriteUInt32Be(hdf, offset + 16, nextSector);
        hdf[offset + 36] = (byte)name.Length;
        Encoding.ASCII.GetBytes(name).CopyTo(hdf.AsSpan(offset + 37));
        WriteUInt32Be(hdf, offset + 128 + 12, surfaces);
        WriteUInt32Be(hdf, offset + 128 + 20, blocksPerTrack);
        WriteUInt32Be(hdf, offset + 128 + 36, lowCyl);
        WriteUInt32Be(hdf, offset + 128 + 40, highCyl);
        "DOS"u8.CopyTo(hdf.AsSpan(offset + 128 + 64, 3));
        hdf[offset + 128 + 64 + 3] = dosFlag;
    }

    private static byte[] BuildMinimalAtariAhdiHd()
    {
        const int sectorSize = 512;
        byte[] hd = new byte[64 * sectorSize];

        // Partition 1: GEM at LBA 1..16.
        hd[0x1C6] = 0x01;
        "GEM"u8.CopyTo(hd.AsSpan(0x1C7, 3));
        WriteUInt32Be(hd, 0x1CA, 1);
        WriteUInt32Be(hd, 0x1CE, 16);

        // Partition 2: BGM at LBA 17..32.
        hd[0x1D2] = 0x01;
        "BGM"u8.CopyTo(hd.AsSpan(0x1D3, 3));
        WriteUInt32Be(hd, 0x1D6, 17);
        WriteUInt32Be(hd, 0x1DA, 16);

        // Adjust last word of sector 0 so big-endian 16-bit checksum equals 0x1234.
        ushort sum = 0;
        for (int i = 0; i < sectorSize - 2; i += 2)
            sum += System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(hd.AsSpan(i, 2));
        WriteUInt16Be(hd, sectorSize - 2, (ushort)(0x1234 - sum));

        hd[1 * sectorSize] = 0xA1;
        hd[17 * sectorSize] = 0xA2;
        return hd;
    }

    private static void WriteUInt32Be(byte[] buffer, int offset, uint value) =>
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(offset, 4), value);

    private static byte[] BuildMinimalDms(byte track0FirstByte)
    {
        const int trackBytes = 2 * 11 * 512; // full cylinder (11,264 bytes)
        byte[] file = new byte[56 + 20 + trackBytes];
        "DMS!"u8.CopyTo(file);
        // Header CRC at offset 54..55 (big-endian) over bytes 4..53.
        WriteUInt16Be(file, 54, Crc16(file.AsSpan(4, 50)));

        // Track 0 header (20 bytes at offset 56).
        int t = 56;
        file[t] = (byte)'T';
        file[t + 1] = (byte)'R';
        WriteUInt16Be(file, t + 2, 0); // track number 0
        WriteUInt16Be(file, t + 6, trackBytes); // packed length
        WriteUInt16Be(file, t + 8, trackBytes); // temp length
        WriteUInt16Be(file, t + 10, trackBytes); // unpacked length
        file[t + 13] = 0; // mode 0 (NOCOMP)

        file[t + 20] = track0FirstByte;
        ushort dataSum = Sum16(file.AsSpan(t + 20, trackBytes));
        WriteUInt16Be(file, t + 14, dataSum); // usum
        WriteUInt16Be(file, t + 16, Crc16(file.AsSpan(t + 20, trackBytes))); // dcrc
        WriteUInt16Be(file, t + 18, Crc16(file.AsSpan(t, 18))); // hcrc
        return file;
    }

    private static byte[] BuildMinimalScp()
    {
        const int tableEnd = 16 + (168 * 4);
        byte[] scp = new byte[tableEnd + 16 + 8];
        "SCP"u8.CopyTo(scp);
        scp[3] = 0x16;
        scp[4] = 0x04;
        scp[5] = 1; // 1 revolution
        scp[6] = 0; // start track
        scp[7] = 0; // end track
        scp[8] = 0x01; // index-cued
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(scp.AsSpan(16, 4), tableEnd);
        "TRK"u8.CopyTo(scp.AsSpan(tableEnd, 3));
        scp[tableEnd + 3] = 0;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(scp.AsSpan(tableEnd + 4, 4), 640);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(scp.AsSpan(tableEnd + 8, 4), 4);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(scp.AsSpan(tableEnd + 12, 4), 16);
        for (int i = 0; i < 4; i++)
            WriteUInt16Be(scp, tableEnd + 16 + (i * 2), 160);
        return scp;
    }

    private static void WriteUInt16Be(byte[] buffer, int offset, ushort value)
    {
        buffer[offset] = (byte)(value >> 8);
        buffer[offset + 1] = (byte)value;
    }

    private static ushort Sum16(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        foreach (byte b in data) sum += b;
        return (ushort)sum;
    }

    private static ushort Crc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0;
        for (int i = 0; i < data.Length; i++)
        {
            crc ^= data[i];
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 1) != 0 ? (ushort)((crc >> 1) ^ 0xA001) : (ushort)(crc >> 1);
        }
        return crc;
    }
}
