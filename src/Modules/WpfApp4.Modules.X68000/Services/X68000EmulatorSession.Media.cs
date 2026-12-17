using System.IO;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Services;

namespace WpfApp4.Modules.X68000.Services;

public sealed partial class X68000EmulatorSession
{
    private static readonly DiskGeometry[] DiskGeometries = [new(77, 2, 8, 1024), new(77, 2, 15, 512)];
    private readonly RawDiskImage?[] _disks = new RawDiskImage?[4];
    public string? LastMediaError { get; private set; }
    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives
    {
        get { lock (_sync) return [.. _disks.Select((disk, i) => new EmulatorDiskDriveStatus(i, disk?.FilePath, disk?.IsWritable == true, false))]; }
    }
    public string? MountedDiskPath { get { lock (_sync) return _disks[0]?.FilePath; } }
    public IReadOnlyList<MediaUse> MediaInUse
    {
        get { lock (_sync) return [.. _disks.Select((disk, i) => (disk, i)).Where(x => x.disk is not null)
            .Select(x => new MediaUse($"disk-{x.i}", x.disk!.FilePath, x.disk.IsWritable))]; }
    }
    public bool InsertDisk(string path, int driveIndex = 0)
    {
        if (string.IsNullOrWhiteSpace(path) || (uint)driveIndex >= _disks.Length) return false;
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            try
            {
                string full = Path.GetFullPath(path);
                FileInfo info = new(full);
                DiskGeometry geometry = DiskGeometries.FirstOrDefault(g => (long)g.Tracks * g.Sides * g.SectorsPerTrack * g.SectorSize == info.Length);
                if (geometry == default) throw new InvalidDataException("Expected a raw 2HD X68000 disk image.");
                bool writable = !info.IsReadOnly;
                MediaLocks.Claim(this, $"disk-{driveIndex}", full, writable);
                RawDiskImage disk = RawDiskImage.Open(full, geometry, writable);
                _disks[driveIndex] = disk; _machine.Bus.Storage.InsertDisk(driveIndex, disk); LastMediaError = null;
                return true;
            }
            catch (MediaInUseException) { LastMediaError = MediaInUseException.MessageKey; return false; }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { LastMediaError = exception.Message; return false; }
        }
    }
    public bool EjectDisk(int driveIndex = 0)
    {
        if ((uint)driveIndex >= _disks.Length) return false;
        lock (_sync)
        {
            _disks[driveIndex] = null; _machine.Bus.Storage.InsertDisk(driveIndex, null); LastMediaError = null; return true;
        }
    }
    // RawDiskImage writes each sector through to its file.
    public bool SaveDisk(int driveIndex = 0)
    {
        lock (_sync) return (uint)driveIndex < _disks.Length && _disks[driveIndex] is not null;
    }
}
