using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.SordM5;
using WpfApp4.Services;

namespace WpfApp4.Modules.SordM5.Services;

public sealed record SordFd5MediaState(string Path, byte[] Data, bool Writable, bool Dirty);

public sealed partial class SordM5EmulatorSession
{
    private sealed record MountedDisk(string Path, SordFd5DiskImage Image, MediaFileVersion Version);
    private MountedDisk? _disk;

    public bool Fd5Attached { get { lock (_sync) return _machine.Bus.Fd5 is not null; } }
    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives
    {
        get { lock (_sync) return [new(0, _disk?.Path, _disk?.Image.IsWritable == true, _disk?.Image.Dirty == true)]; }
    }

    private void ConnectDisk()
    {
        if (_disk is not null) _machine.Bus.Fd5?.Fdc.Insert(0, _disk.Image);
    }

    private SordFd5MediaState? CaptureDisk() => _disk is { } d
        ? new(d.Path, d.Image.ToArray(), d.Image.IsWritable, d.Image.Dirty) : null;

    private void RestoreDisk(SordFd5MediaState? state)
    {
        _disk = null;
        if (state is null) return;
        if (_machine.Bus.Fd5 is null) throw new InvalidOperationException("FD-5 ROM is required to restore the disk.");
        MediaLocks.Claim(this, "drive0", state.Path, state.Writable);
        _disk = new(state.Path, new(state.Data, state.Writable, state.Dirty), MediaFileVersion.Unseen());
        ConnectDisk();
    }

    public bool InsertDisk(string path, int driveIndex = 0)
    {
        if (driveIndex != 0) return false;
        try
        {
            string full = Path.GetFullPath(path);
            byte[] data = File.ReadAllBytes(full);
            bool writable = (File.GetAttributes(full) & FileAttributes.ReadOnly) == 0;
            SordFd5DiskImage image = new(data, writable);
            MediaFileVersion version = MediaFileVersion.Of(full);
            lock (MediaLocks.Sync)
            lock (_sync)
            {
                if (_machine.Bus.Fd5 is null || _disk?.Image.Dirty == true) return false;
                MediaLocks.Claim(this, "drive0", full, writable);
                _disk = new(full, image, version);
                ConnectDisk();
                LastError = null;
            }
            StateChanged?.Invoke();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            LastError = ex is MediaInUseException ? MediaInUseException.MessageKey : ex.Message;
            return false;
        }
    }

    public bool EjectDisk(int driveIndex = 0)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (driveIndex != 0 || _disk is null || _disk.Image.Dirty) return false;
            _machine.Bus.Fd5?.Fdc.Insert(0, null);
            _disk = null;
            LastError = null;
        }
        StateChanged?.Invoke();
        return true;
    }

    public bool SaveDisk(int driveIndex = 0)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (driveIndex != 0 || _disk is not { Image.IsWritable: true } disk) return false;
            try
            {
                string destination = disk.Version.PathToWrite(disk.Path);
                MediaLocks.Claim(this, "drive0", destination, true);
                File.WriteAllBytes(destination, disk.Image.ToArray());
                disk.Version.Wrote(disk.Path, destination);
                _disk = disk with { Path = destination };
                disk.Image.MarkSaved();
                LastError = null;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LastError = ex.Message;
                return false;
            }
        }
    }
}
