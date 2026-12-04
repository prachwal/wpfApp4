using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.Pc;
using WpfApp4.Services;

namespace WpfApp4.Modules.Pc.Services;

/// <summary>
/// Floppy drives A: and B: and the XT-IDE hard disk C:. Each drive writes back to its file; a file changed outside is
/// never overwritten (see <see cref="MediaFileVersion"/>). Media stay with the session across rebuilds.
/// </summary>
public sealed partial class PcEmulatorSession
{
    public const string HardDiskSlot = "hd0";

    public static string FloppySlot(int index) => index == 0 ? "drive-a" : "drive-b";

    /// <summary>The image file of a floppy drive, or null for an empty drive.</summary>
    public string? FloppyPath(int index)
    {
        lock (_sync)
        {
            return index is 0 or 1 ? _floppyPaths[index] : null;
        }
    }

    public bool IsFloppyWritable(int index)
    {
        lock (_sync)
        {
            return index is 0 or 1 && _floppyWritable[index];
        }
    }

    public string? HardDiskPath
    {
        get
        {
            lock (_sync)
            {
                return _hardDiskPath;
            }
        }
    }

    public bool IsHardDiskWritable
    {
        get
        {
            lock (_sync)
            {
                return _hardDiskWritable;
            }
        }
    }

    /// <summary>The hard disk as the MCP and the screen see it; null while the XT-IDE card is not fitted (the AT always has its WD1003).</summary>
    public EmulatorHardDisk? DescribeHardDisk()
    {
        lock (_sync)
        {
            if (!HasHardDisk)
            {
                return null;
            }

            HardDrive? drive = _build?.HardDisk;
            return new EmulatorHardDisk(
                Path.GetFileName(_hardDiskPath),
                _hardDiskWritable,
                drive?.HasDisk ?? false,
                drive is { HasDisk: true } ? drive.Description : null);
        }
    }

    /// <summary>Inserts an image into drive A (0) or B (1); the drive keeps the write setting it has.</summary>
    public bool InsertDisk(string filePath, int driveIndex)
    {
        if (driveIndex is not (0 or 1) || string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            LastError = null;
            bool writable = _floppyWritable[driveIndex];
            if (!CanWrite(writable, filePath) || !EnsureBuiltUnsafe())
            {
                return false;
            }

            try
            {
                MediaLocks.Claim(this, FloppySlot(driveIndex), filePath, writable);
                ((FloppyDrive)_build!.Floppy.Drives[driveIndex]).Insert(filePath, writable);
                _floppyPaths[driveIndex] = Path.GetFullPath(filePath);
                return true;
            }
            catch (MediaInUseException)
            {
                LastError = MediaInUseException.MessageKey;
                return false;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                LastError = ex.Message;
                return false;
            }
        }
    }

    public bool EjectDisk(int driveIndex)
    {
        if (driveIndex is not (0 or 1))
        {
            return false;
        }

        lock (_sync)
        {
            LastError = null;
            _floppyPaths[driveIndex] = null;
            if (_build is not null)
            {
                ((FloppyDrive)_build.Floppy.Drives[driveIndex]).Eject();
            }

            return true;
        }
    }

    /// <summary>Allows or forbids writes to the drive's image; a file in use by another drive cannot be written here.</summary>
    public bool SetFloppyWritable(int driveIndex, bool writable)
    {
        if (driveIndex is not (0 or 1))
        {
            return false;
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            LastError = null;
            string? path = _floppyPaths[driveIndex];
            if (path is null)
            {
                _floppyWritable[driveIndex] = writable;
                return true;
            }

            if (_floppyWritable[driveIndex] == writable)
            {
                return true;
            }

            if (!CanWrite(writable, path))
            {
                return false;
            }

            try
            {
                if (writable)
                {
                    MediaLocks.Claim(this, FloppySlot(driveIndex), path, writable: true);
                }

                _floppyWritable[driveIndex] = writable;
                if (_build is not null)
                {
                    ((FloppyDrive)_build.Floppy.Drives[driveIndex]).Insert(path, writable);
                }

                return true;
            }
            catch (MediaInUseException)
            {
                LastError = MediaInUseException.MessageKey;
                return false;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                LastError = ex.Message;
                return false;
            }
        }
    }

    /// <summary>Inserts a hard disk image into drive C: (the XT-IDE card, or the AT's WD1003). The XT card must be fitted.</summary>
    public bool InsertHardDisk(string filePath, bool writable)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            LastError = null;
            if (!HasHardDisk)
            {
                LastError = ErrorNoHardDisk;
                return false;
            }

            if (!CanWrite(writable, filePath) || !EnsureBuiltUnsafe())
            {
                return false;
            }

            try
            {
                MediaLocks.Claim(this, HardDiskSlot, filePath, writable);
                _build!.HardDisk!.Insert(filePath, writable);
                _hardDiskPath = Path.GetFullPath(filePath);
                _hardDiskWritable = writable;
                _ = _hostFolders.Remove("hd0"); // the image replaced a shared folder on C:
                SyncFixedDiskTypeUnsafe();
                return true;
            }
            catch (MediaInUseException)
            {
                LastError = MediaInUseException.MessageKey;
                return false;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                LastError = ex.Message;
                return false;
            }
        }
    }

    public bool EjectHardDisk()
    {
        lock (_sync)
        {
            LastError = null;
            EjectHardDiskUnsafe();
            return true;
        }
    }

    /// <summary>
    /// First use of a new AT copy: mounts the first <c>.img</c> of <paramref name="directory"/> as drive C: when none is mounted.
    /// Writable when no other machine holds it, read-only otherwise. Returns false (with <see cref="LastError"/> when it failed) if nothing was mounted.
    /// </summary>
    public bool MountDefaultHardDisk(string directory)
    {
        if (!IsAt || _hardDiskPath is not null || !Directory.Exists(directory))
        {
            return false;
        }

        string? file = Directory.EnumerateFiles(directory, "*.img").Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        if (file is null)
        {
            return false;
        }

        if (InsertHardDisk(file, writable: true))
        {
            return true;
        }

        return LastError == MediaInUseException.MessageKey && InsertHardDisk(file, writable: false);
    }

    public bool SetHardDiskWritable(bool writable)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            LastError = null;
            if (_hardDiskPath is null)
            {
                _hardDiskWritable = writable;
                return true;
            }

            if (_hardDiskWritable == writable)
            {
                return true;
            }

            if (!CanWrite(writable, _hardDiskPath))
            {
                return false;
            }

            try
            {
                if (writable)
                {
                    MediaLocks.Claim(this, HardDiskSlot, _hardDiskPath, writable: true);
                }

                _hardDiskWritable = writable;
                _build?.HardDisk?.Insert(_hardDiskPath, writable);
                return true;
            }
            catch (MediaInUseException)
            {
                LastError = MediaInUseException.MessageKey;
                return false;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                LastError = ex.Message;
                return false;
            }
        }
    }

    /// <summary>Media the drives hold: a drive that writes is listed with its write setting.</summary>
    IReadOnlyList<MediaUse> IMediaHolder.MediaInUse
    {
        get
        {
            lock (_sync)
            {
                List<MediaUse> media = [];
                for (int i = 0; i < 2; i++)
                {
                    if (_floppyPaths[i] is { } path)
                    {
                        media.Add(new MediaUse(FloppySlot(i), path, _floppyWritable[i]));
                    }
                }

                if (_hardDiskPath is { } hardDisk)
                {
                    media.Add(new MediaUse(HardDiskSlot, hardDisk, _hardDiskWritable));
                }

                foreach ((string point, string folder) in _hostFolders)
                {
                    media.Add(new MediaUse(MediaLocks.HostFolderSlotPrefix + point, folder, true));
                }

                if (_tapePath is { } tape)
                {
                    media.Add(new MediaUse(TapeSlot, tape, _build?.Bus?.Cassette?.IsWritable ?? false));
                }

                return media;
            }
        }
    }

    // A writable image must not be read-only on disk: the drive would fail on its first write.
    private bool CanWrite(bool writable, string path)
    {
        if (!writable || !File.Exists(path) || !new FileInfo(path).IsReadOnly)
        {
            return true;
        }

        LastError = ErrorReadOnlyFile;
        return false;
    }

    /// <summary>After a build the drives hold the same media again, as a power cycle does not eject a disk.</summary>
    private void ReattachMediaUnsafe()
    {
        if (_build is null)
        {
            return;
        }

        for (int i = 0; i < 2; i++)
        {
            if (_floppyPaths[i] is not { } path)
            {
                continue;
            }

            try
            {
                ((FloppyDrive)_build.Floppy.Drives[i]).Insert(path, _floppyWritable[i]);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                _floppyPaths[i] = null;
                LastError = ex.Message;
            }
        }

        if (_hardDiskPath is { } hardDisk && _build.HardDisk is { } drive)
        {
            try
            {
                drive.Insert(hardDisk, _hardDiskWritable);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                _hardDiskPath = null;
                LastError = ex.Message;
            }
        }
    }

    private void EjectHardDiskUnsafe()
    {
        _hardDiskPath = null;
        _hardDiskWritable = false;
        _build?.HardDisk?.Eject();
        SyncFixedDiskTypeUnsafe();
    }

    /// <summary>
    /// CMOS 12h (AT): bez obrazu 0 (BIOS czekałby na dysk w POST, kod 3Eh); z obrazem typ z tabeli BIOS-u zgodny z jego geometrią
    /// (BIOS sprawdza ostatni cylinder, więc zły typ daje 1790). Geometria spoza tabeli = typ 47 z tabelą użytkownika w CMOS.
    /// </summary>
    private void SyncFixedDiskTypeUnsafe()
    {
        if (_build?.At is not { } at)
        {
            return;
        }

        if (_build.HardDisk?.Geometry is { } geometry)
        {
            AtFixedDiskTypes.WriteCmos(at.Cmos, geometry.Cylinders, geometry.Heads, geometry.SectorsPerTrack);
        }
        else if (_hardDiskPath is null)
        {
            at.Cmos.SetFixedDiskType(0);
        }
        else
        {
            at.Cmos.SetFixedDiskType((byte)(AtFixedDiskTypes.FallbackType << 4));
        }

        at.Cmos.SetSecondFixedDiskType(_build.At!.HardDriveD.HasDisk ? _secondDiskType : (byte)0); // the two calls above reset drive D:
    }
}
