using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Devices.Floppy.Tests;

public sealed class FloppyWriteProtectionTests
{
    private sealed class Controller : IFloppyController
    {
        public IDiskImage? Image { get; private set; }
        public void QueueMedia(int drive, IDiskImage? image) => Image = image;
        public DriveActivity GetActivity(int drive) => default;
    }

    [Fact]
    public void WriteProtectionKeepsMountedBytesAndProtectsExternalChanges()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"raw-protect-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            string path = Path.Combine(directory, "disk.img");
            byte[] bytes = new byte[FloppyFormats.KayproIISsdd.ImageSize];
            bytes[0] = 0x11;
            File.WriteAllBytes(path, bytes);
            var controller = new Controller();
            var drive = new FloppyDrive(controller, 0, "A", [FloppyFormats.KayproIISsdd]);
            drive.Insert(path, writable: false);
            IDiskImage mounted = Assert.IsAssignableFrom<IDiskImage>(controller.Image);
            bytes[0] = 0x22;
            File.WriteAllBytes(path, bytes);
            Assert.True(drive.SetWritable(true));
            Assert.Same(mounted, controller.Image);
            Assert.Equal(0x11, mounted.ReadSector(0, 0, 0).Span[0]);
            mounted.WriteSector(0, 0, 0, new byte[512]);
            Assert.Equal(0x22, File.ReadAllBytes(path)[0]);
            Assert.True(drive.SetWritable(false));
            Assert.False(mounted.IsWritable);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
