using System.Buffers.Binary;
using WpfApp4.Emu.Machines.Oric;
using Xunit;

namespace WpfApp4.Emu.Machines.Oric.Tests;

public sealed class OricWritableMediaTests
{
    [Fact]
    public void HeaderedDiskWritesSectorAndPreservesExternalChanges()
    {
        string directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string path = Path.Combine(directory, "disk.dsk");
            byte[] image = new byte[256 + 2 * 256];
            "ORICDISK"u8.CopyTo(image);
            BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(8), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(12), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(16), 2);
            File.WriteAllBytes(path, image);
            var disk = Assert.IsType<OricDiskImage>(OricDiskImage.Open(path, writable: true));
            byte[] sector = Enumerable.Repeat((byte)0xA5, 256).ToArray();
            disk.WriteSector(0, 0, 2, sector);
            Assert.Equal(sector, OricDiskImage.Open(path).ReadSector(0, 0, 2).ToArray());
            Assert.True(File.Exists(path + ".bak"));

            File.WriteAllBytes(path, [1, 2, 3]);
            disk.WriteSector(0, 0, 1, sector);
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
            Assert.NotEqual(path, disk.FilePath);
            Assert.Equal(sector, OricDiskImage.Open(disk.FilePath!).ReadSector(0, 0, 1).ToArray());
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void TapeRecordsPb7OnlyWhileMotorRunsAndRestoresState()
    {
        OricBus bus = new();
        Assert.True(bus.TapeControl("record"));
        bus.Advance(100);
        Assert.False(bus.TapeRecorder.HasSignal);
        bus.Write(0x0302, 0xC0);
        bus.Write(0x0300, 0xC0);
        bus.Advance(100);
        var state = bus.CaptureState();
        bus.Write(0x0300, 0x40);
        bus.Advance(100);
        Assert.True(bus.TapeControl("stop"));
        Assert.True(bus.TapeRecorder.HasSignal);
        bus.RestoreState(state);
        Assert.True(bus.TapeRecorder.IsRecording);
        Assert.Single(bus.TapeRecorder.Capture().Edges);
    }
}
