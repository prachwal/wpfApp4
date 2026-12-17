using System.IO;
using WpfApp4.Configuration;
using WpfApp4.Emu.Machines.Apple2;
using WpfApp4.Emu.Machines.Apple2e;
using WpfApp4.Modules.Apple2e.Services;
using Xunit;

namespace WpfApp4.Modules.Apple2e.Tests;

public sealed class Apple2eDisk2AndFirmwareTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Disk2Codec_RoundTripsDosAndProDosImages(bool prodosOrder)
    {
        byte[] original = new byte[Apple2Disk2Card.ImageSize];
        for (int i = 0; i < original.Length; i++)
            original[i] = (byte)((i * 37 + 13) & 0xFF);

        byte[][] tracks = Apple2eDisk2Codec.Encode(original, prodosOrder);
        Assert.Equal(Apple2Disk2Card.TrackCount, tracks.Length);
        Assert.All(tracks, t => Assert.Equal(Apple2eDisk2Codec.TrackByteCount, t.Length));

        byte[] decoded = Apple2eDisk2Codec.Decode(tracks, prodosOrder, new byte[Apple2Disk2Card.ImageSize]);
        Assert.Equal(original, decoded);
    }

    [Fact]
    public void Disk2Media_OpenAndSave_PersistsChangesToTempFile()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"apple2e_{Guid.NewGuid():N}.dsk");
        try
        {
            byte[] image = new byte[Apple2Disk2Card.ImageSize];
            image[0] = 0xAA;
            image[255] = 0x55;
            File.WriteAllBytes(tempPath, image);

            Apple2eDisk2Media media = Apple2eDisk2Media.Open(tempPath, writable: true);
            byte[][] tracks = media.EncodeTracks();
            media.Save(tracks);

            byte[] saved = File.ReadAllBytes(tempPath);
            Assert.Equal(0xAA, saved[0]);
            Assert.Equal(0x55, saved[255]);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Fact]
    public void FirmwareLoader_LoadsCustomMainAndVideoRomsAndReportsInvalidSizes()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"apple2e_fw_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            byte[] defaultMain = new byte[Apple2eBus.RomLength];
            byte[] defaultVideo = new byte[Apple2eFirmwareLoader.VideoRomLength];

            string mainPath = Path.Combine(dir, "main.rom");
            string videoPath = Path.Combine(dir, "video.rom");
            string badPath = Path.Combine(dir, "bad.rom");

            byte[] customMain = new byte[Apple2eBus.RomLength];
            customMain[0] = 0xEA;
            byte[] customVideo = new byte[Apple2eFirmwareLoader.VideoRomLength];
            customVideo[0] = 0x7F;

            File.WriteAllBytes(mainPath, customMain);
            File.WriteAllBytes(videoPath, customVideo);
            File.WriteAllBytes(badPath, [1, 2, 3]);

            var ok = Apple2eFirmwareLoader.Load(new MachineFirmwareSetting(MainRomPath: mainPath, ExtensionRomPath: videoPath), defaultMain, defaultVideo);
            Assert.Null(ok.Error);
            Assert.Equal(0xEA, ok.MainRom[0]);
            Assert.Equal(0x7F, ok.VideoRom![0]);

            var badMain = Apple2eFirmwareLoader.Load(new MachineFirmwareSetting(MainRomPath: badPath), defaultMain, defaultVideo);
            Assert.NotNull(badMain.Error);
            Assert.Same(defaultMain, badMain.MainRom);

            var badVideo = Apple2eFirmwareLoader.Load(new MachineFirmwareSetting(ExtensionRomPath: badPath), defaultMain, defaultVideo);
            Assert.NotNull(badVideo.Error);
            Assert.Same(defaultVideo, badVideo.VideoRom);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
