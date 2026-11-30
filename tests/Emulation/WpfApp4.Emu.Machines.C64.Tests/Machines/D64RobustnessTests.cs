using System.Text;
using WpfApp4.Emu.Machines.Commodore;

namespace WpfApp4.Emu.Machines.C64.Tests.Machines;

public sealed class D64RobustnessTests
{
    // Byte offsets in the image: 357 sectors come before track 18; sector 0 is the BAM, sector 1 the first directory sector.
    private const int Bam = 357 * D64Image.SectorSize;
    private const int Directory18 = 358 * D64Image.SectorSize;
    private const int Track36 = 683 * D64Image.SectorSize;

    /// <summary>
    /// The 1541 DOS BAM covers tracks 1-35 only (4 bytes per track from $04 to $8F). Entries computed for tracks 36-40 would land
    /// on the disk name ($90) and the ID ($A2), so a 40-track image must never allocate there.
    /// </summary>
    [Fact]
    public void FortyTrackImageKeepsItsHeaderAndAllocatesOnlyDosTracks()
    {
        var image = D64Image.CreateBlank(40, "FORTY");
        var header = image.ReadSector(18, 0)[0x90..0xC0];
        Assert.Equal("FORTY"u8.ToArray(), header[..5]);
        Assert.Equal(664, image.FreeBlocks());
        Assert.Equal(664 * 254, image.MaxFileBytes);

        image.WriteFile("FILL", new byte[664 * 254], D64Image.FileType.Seq);
        Assert.Throws<IOException>(() => image.WriteFile("MORE", [1], D64Image.FileType.Seq));
        image.DeleteFile("FILL");
        image.Validate();

        Assert.Equal(header, image.ReadSector(18, 0)[0x90..0xC0]);
        Assert.Equal(664, image.FreeBlocks());
    }

    /// <summary>A file another DOS put on track 36 stays readable; Validate and SCRATCH leave the header alone and still follow its chain.</summary>
    [Fact]
    public void FileOnAnExtendedTrackCanBeReadValidatedAndDeleted()
    {
        var blank = D64Image.CreateBlank(40, "FORTY");
        blank.WriteFile("EXT", [1], D64Image.FileType.Seq); // one block on 1/0
        var bytes = blank.ToBytes();
        bytes[Directory18 + 3] = 36; // the entry now starts on 36/0 ...
        bytes[Directory18 + 4] = 0;
        bytes[Track36] = 1; // ... whose chain goes back to 1/0
        bytes[Track36 + 1] = 0;
        bytes[Track36 + 2] = 0x55;
        var image = new D64Image(bytes);
        var header = image.ReadSector(18, 0)[0x90..0xC0];
        var entry = Assert.Single(image.DirectoryEntries());
        Assert.Equal(255, image.ReadFile(entry).Length);

        image.Validate();
        Assert.Equal(663, image.FreeBlocks()); // 1/0 is still allocated
        image.DeleteFile("EXT");

        Assert.Equal(664, image.FreeBlocks());
        Assert.Equal(header, image.ReadSector(18, 0)[0x90..0xC0]);
    }

    /// <summary>A bad track/sector link must give DOS error 66 on the command channel, not an exception on the emulation thread.</summary>
    [Theory]
    [InlineData("file chain", "GAME,S,R")]
    [InlineData("directory link", "GAME,S,R")]
    [InlineData("directory link", "NEW,S,W")]
    [InlineData("directory link", "S0:GAME")]
    [InlineData("directory link", "R0:NEW=GAME")]
    [InlineData("directory link", "C0:NEW=GAME")]
    public void CorruptImageReportsIllegalTrackOrSector(string damage, string request)
    {
        var image = D64Image.CreateBlank();
        image.WriteFile("GAME", [1, 2, 3], D64Image.FileType.Seq);
        var bytes = image.ToBytes();
        if (damage == "file chain") bytes[Directory18 + 3] = 99;
        else (bytes[Directory18], bytes[Directory18 + 1]) = (99, 0);
        var path = Path.Combine(Path.GetTempPath(), $"cbm-corrupt-{Guid.NewGuid():N}.d64");
        try
        {
            File.WriteAllBytes(path, bytes);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);
            var command = request.Length > 1 && request[1] == '0';

            drive.OpenForHostWrite(command ? (byte)15 : (byte)2, openCommand: true);
            foreach (var value in Encoding.ASCII.GetBytes(request + "\r")) drive.Write(value);
            drive.CloseChannel();

            drive.OpenForHostRead(15, openCommand: false);
            var status = new List<byte>();
            while (drive.TryRead(out var value)) status.Add(value);
            Assert.Equal("66, ILLEGAL TRACK OR SECTOR,00,00\r", Encoding.ASCII.GetString([.. status]));
            Assert.Equal(bytes, File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
