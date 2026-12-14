using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.Pc;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class Wd1003SaveStateTests
{
    private const int ImageLength = 4 * 17 * RawHardDiskImage.SectorSize;

    [Fact]
    public void RestoreState_ShouldResumeReadFromCapturedWordAndMatchSameImage()
    {
        var path = CreateImage();
        var controller = new Wd1003Controller();
        var drive = new HardDrive(controller, "C");
        var image = RawHardDiskImage.Open(path, writable: false);
        drive.Attach(image, Path.GetFileName(path));
        try
        {
            controller.Advance(1);
            StartRead(controller, sectors: 2);
            controller.InWord(0x1F0).Should().Be(0x0100);
            controller.InWord(0x1F0).Should().Be(0x0302);
            var state = controller.CaptureState();

            controller.InWord(0x1F0).Should().Be(0x0504);
            controller.RestoreState(state);

            controller.InWord(0x1F0).Should().Be(0x0504);
            controller.In(0x1F7).Should().Be(0x58);
        }
        finally
        {
            drive.Dispose();
            File.Delete(path);
        }
    }

    [Fact]
    public void RestoreState_ShouldResumeBusyBetweenSectorTimer()
    {
        var path = CreateImage();
        var controller = new Wd1003Controller();
        var drive = new HardDrive(controller, "C");
        drive.Attach(RawHardDiskImage.Open(path, writable: false), Path.GetFileName(path));
        try
        {
            controller.Advance(1);
            StartRead(controller, sectors: 2);
            for (var i = 0; i < 256; i++) controller.InWord(0x1F0);
            controller.In(0x1F7).Should().Be(0x90);
            controller.Advance(100);
            var state = controller.CaptureState();

            controller.Advance(500);
            controller.RestoreState(state);
            controller.Advance(1_999);
            (controller.In(0x1F7) & 0x08).Should().Be(0);
            controller.Advance(1);
            controller.In(0x1F7).Should().Be(0x58);
        }
        finally
        {
            drive.Dispose();
            File.Delete(path);
        }
    }

    [Fact]
    public void RestoreState_ShouldResumeBufferedWriteWithoutRewindingDiskContents()
    {
        var path = CreateImage();
        var controller = new Wd1003Controller();
        var drive = new HardDrive(controller, "C");
        var image = RawHardDiskImage.Open(path, writable: true);
        drive.Attach(image, Path.GetFileName(path));
        try
        {
            controller.Advance(1);
            StartWrite(controller);
            for (var i = 0; i < 10; i++) controller.OutWord(0x1F0, 0x5A5A);
            var state = controller.CaptureState();
            for (var i = 0; i < 5; i++) controller.OutWord(0x1F0, 0x1111);
            controller.RestoreState(state);
            for (var i = 10; i < 256; i++) controller.OutWord(0x1F0, (ushort)i);

            Span<byte> sector = stackalloc byte[RawHardDiskImage.SectorSize];
            image.ReadSector(0, sector);
            for (var i = 0; i < 10; i++) BitConverter.ToUInt16(sector.Slice(i * 2, 2)).Should().Be(0x5A5A);
            BitConverter.ToUInt16(sector.Slice(20, 2)).Should().Be(10);
        }
        finally
        {
            drive.Dispose();
            File.Delete(path);
        }
    }

    [Fact]
    public void RestoreState_ShouldRejectDifferentMountedImage()
    {
        var sourcePath = CreateImage();
        var otherPath = CreateImage();
        var source = new Wd1003Controller();
        var sourceDrive = new HardDrive(source, "C");
        sourceDrive.Attach(RawHardDiskImage.Open(sourcePath, writable: false), Path.GetFileName(sourcePath));
        source.Advance(1);
        var state = source.CaptureState();

        var target = new Wd1003Controller();
        var targetDrive = new HardDrive(target, "C");
        targetDrive.Attach(RawHardDiskImage.Open(otherPath, writable: false), Path.GetFileName(otherPath));
        target.Advance(1);
        try
        {
            var act = () => target.RestoreState(state);

            act.Should().Throw<InvalidDataException>();
        }
        finally
        {
            sourceDrive.Dispose();
            targetDrive.Dispose();
            File.Delete(sourcePath);
            File.Delete(otherPath);
        }
    }

    private static void StartRead(Wd1003Controller controller, byte sectors)
    {
        controller.Out(0x1F2, sectors);
        controller.Out(0x1F3, 1);
        controller.Out(0x1F4, 0);
        controller.Out(0x1F5, 0);
        controller.Out(0x1F6, 0xA0);
        controller.Out(0x1F7, 0x20);
    }

    private static void StartWrite(Wd1003Controller controller)
    {
        controller.Out(0x1F2, 1);
        controller.Out(0x1F3, 1);
        controller.Out(0x1F4, 0);
        controller.Out(0x1F5, 0);
        controller.Out(0x1F6, 0xA0);
        controller.Out(0x1F7, 0x30);
    }

    private static string CreateImage()
    {
        var path = Path.Combine(Path.GetTempPath(), $"wd1003-state-{Guid.NewGuid():N}.img");
        var data = new byte[ImageLength];
        for (var i = 0; i < data.Length; i++) data[i] = (byte)i;
        File.WriteAllBytes(path, data);
        return path;
    }
}
