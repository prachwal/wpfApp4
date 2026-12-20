using System.IO;
using WpfApp4.Emu.Machines.CoCo;
using WpfApp4.Modules.CoCo.Services;

namespace WpfApp4.Modules.CoCo.Tests;

public sealed class CoCoDiskImageTests
{
    [Theory]
    [InlineData(false, CoCoBus.CoCoProfile, 0xFF40, 0xFF48, 0x29, 0xA0)]
    [InlineData(true, CoCoBus.CoCoProfile, 0xFF40, 0xFF48, 0x69, 0xA0)]
    [InlineData(true, CoCoBus.Dragon32Profile, 0xFF48, 0xFF40, 0x04, 0xA2)]
    public void SectorWriteSurvivesSnapshotAndSavesWithoutOverwritingHostEdits(
        bool vdk, string profile, ushort latch, ushort command, byte latchValue, byte writeCommand)
    {
        string path = Path.Combine(Path.GetTempPath(), $"coco-disk-{Guid.NewGuid():N}.{(vdk ? "vdk" : "dsk")}");
        byte[] image = CreateImage(vdk);
        File.WriteAllBytes(path, image);
        string? saved = null;
        try
        {
            CoCoDiskImage disk = new(path);
            Assert.True(disk.IsWritable);
            int side = vdk ? 1 : 0;
            byte[] sector = new byte[256];
            Array.Fill(sector, (byte)0xA5);
            CoCoBus bus = new(profile);
            bus.AttachDiskController(new byte[8192]);
            bus.InsertDisk(0, disk);
            bus.Write(latch, latchValue);
            bus.Write((ushort)(command + 2), 1);
            bus.Write(command, writeCommand);
            foreach (byte value in sector)
            {
                for (int cycle = 0; cycle < 1000 && (bus.Read(command) & 2) == 0; cycle++) bus.Advance(1);
                Assert.NotEqual(0, bus.Read(command) & 2);
                bus.Write((ushort)(command + 3), value);
            }
            Assert.True(disk.Dirty);
            Assert.Equal(image, File.ReadAllBytes(path));

            var restored = new CoCoDiskImage(path, disk.Capture());
            Assert.True(restored.Dirty);
            Assert.Equal(sector, restored.ReadSector(0, side, 1).ToArray());
            image[^1] = 0x37;
            File.WriteAllBytes(path, image);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-1));
            Assert.NotEqual(path, disk.SaveDestination());
            saved = restored.SaveDestination();
            Assert.NotEqual(path, saved);
            restored.Save(saved);
            Assert.False(restored.Dirty);
            Assert.Equal(saved, restored.FilePath);
            Assert.Equal(image, File.ReadAllBytes(path));
            byte[] result = File.ReadAllBytes(saved);
            Assert.Equal(0, result[^1]);
            int offset = vdk ? 12 + 18 * 256 : 0;
            Assert.Equal(sector, result.AsSpan(offset, 256).ToArray());
            if (vdk) Assert.True(image.AsSpan(0, 12).SequenceEqual(result.AsSpan(0, 12)));
        }
        finally
        {
            File.Delete(path);
            if (saved is not null) File.Delete(saved);
        }
    }

    [Fact]
    public void VdkWriteProtectFlagRejectsSectorWrites()
    {
        string path = Path.Combine(Path.GetTempPath(), $"coco-disk-{Guid.NewGuid():N}.vdk");
        byte[] image = CreateImage(vdk: true);
        image[10] = 1;
        File.WriteAllBytes(path, image);
        try
        {
            CoCoDiskImage disk = new(path);
            Assert.False(disk.IsWritable);
            Assert.Throws<InvalidOperationException>(() => disk.WriteSector(0, 0, 1, new byte[256]));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] CreateImage(bool vdk)
    {
        if (!vdk) return new byte[35 * 18 * 256];
        byte[] image = new byte[12 + 40 * 2 * 18 * 256];
        image[0] = (byte)'d';
        image[1] = (byte)'k';
        image[2] = 12;
        image[8] = 40;
        image[9] = 2;
        return image;
    }
}
