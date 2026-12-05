using System.IO;
using Microsoft.Extensions.Logging;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Machines.Pc;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Emu.Media.Pc;
using WpfApp4.Services;

namespace WpfApp4.Modules.Pc.Services;

/// <summary>
/// Floppy drives A: and B: and the XT-IDE hard disk C:. Each drive writes back to its file; a file changed outside is
/// never overwritten (see <see cref="MediaFileVersion"/>). Media stay with the session across rebuilds.
/// </summary>
public sealed partial class PcEmulatorSession
{
    public const string HardDiskSlot = "hd0";
    public const string CdRomSlot = "cd0";

    private string? _cdPath;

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

    /// <summary>
    /// The machine has the ATAPI CD-ROM drive (the Generic PC 386 with a <c>cdrom-image</c> on <c>cd0</c>). A running machine keeps the drives it was
    /// built with: a drive added to the configuration appears at the next reset (<c>machine_configure apply</c>).
    /// </summary>
    public bool HasCdRom
    {
        get
        {
            lock (_sync)
            {
                return _build is not null ? _build.Cd is not null : Is386 && PcHardwareMapper.HasCdRom(_configuration);
            }
        }
    }

    /// <summary>The disc image in the CD-ROM drive, or null for an empty tray (the guest can eject it too).</summary>
    public string? CdPath
    {
        get
        {
            lock (_sync)
            {
                return CurrentCdPathUnsafe();
            }
        }
    }

    /// <summary>The CD-ROM drive as the MCP and the screen see it; null while the configuration has no drive.</summary>
    public EmulatorCdRom? DescribeCdRom()
    {
        lock (_sync)
        {
            if (!HasCdRom)
            {
                return null;
            }

            string? path = CurrentCdPathUnsafe();
            AtapiCdController? drive = _build?.Cd;
            return new EmulatorCdRom(path is null ? null : Path.GetFileName(path), path is not null, drive?.RemovalPrevented ?? false, CdDescription);
        }
    }

    private string? CdDescription { get; set; }

    [LoggerMessage(Level = LogLevel.Information, Message = "CD-ROM: disc {Name} inserted ({Sectors} blocks of 2048 B)")]
    private partial void LogCdRomInserted(string name, long sectors);

    [LoggerMessage(Level = LogLevel.Information, Message = "CD-ROM: disc ejected")]
    private partial void LogCdRomEjected();

    /// <summary>The guest may eject the disc (START STOP UNIT); the path is then stale and is dropped here.</summary>
    private string? CurrentCdPathUnsafe()
    {
        if (_cdPath is not null && _build?.Cd is { HasMedia: false })
        {
            _cdPath = null;
            CdDescription = null;
        }

        return _cdPath;
    }

    /// <summary>Puts a CD image (.iso, or a raw .bin of one data track) in the drive. The disc is read only, so any number of machines may hold the same file.</summary>
    public bool InsertCdRom(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            LastError = null;
            if (!HasCdRom)
            {
                LastError = ErrorNoCdRom;
                return false;
            }

            if (!File.Exists(filePath))
            {
                LastError = ErrorCdFileMissing;
                return false;
            }

            if (!EnsureBuiltUnsafe())
            {
                return false;
            }

            if (_build?.Cd is not { } drive)
            {
                LastError = ErrorNoCdRom; // the running machine was built before the drive was added: it needs a reset
                return false;
            }

            try
            {
                MediaLocks.Claim(this, CdRomSlot, filePath, writable: false);
                IsoImage image = IsoImage.Open(filePath);
                drive.SetMedia(image);
                _cdPath = Path.GetFullPath(filePath);
                string discName = Path.GetFileName(filePath);
                LogCdRomInserted(discName, image.TotalSectors);
                CdDescription = $"{image.TotalSectors * IsoImage.SectorSize / 1_048_576.0:0.#} MB, {image.TotalSectors} x 2048 B{(image.IsRaw ? ", raw 2352" : string.Empty)}";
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

    public bool EjectCdRom()
    {
        lock (_sync)
        {
            LastError = null;
            _cdPath = null;
            CdDescription = null;
            _build?.Cd?.SetMedia(null);
            LogCdRomEjected();
            return true;
        }
    }

    /// <summary>First use of a new 386 copy: mounts the first <c>.iso</c> of <paramref name="directory"/> when the drive is empty (read only, so no other machine can be in the way).</summary>
    public bool MountDefaultCdRom(string directory)
    {
        if (!HasCdRom || _cdPath is not null || !Directory.Exists(directory))
        {
            return false;
        }

        string? file = Directory.EnumerateFiles(directory, "*.iso").Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        return file is not null && InsertCdRom(file);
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

            if (_build?.HardDisk is not { } hardDisk)
            {
                LastError = ErrorNoHardDisk; // the running machine was built before the controller was added: it needs a reset
                return false;
            }

            try
            {
                MediaLocks.Claim(this, HardDiskSlot, filePath, writable);
                hardDisk.Insert(filePath, writable);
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
    /// First use of a new copy: mounts the best <c>.img</c> of <paramref name="directory"/> as drive C: when none is mounted and the machine has a
    /// controller (the AT's WD1003 or a fitted XT-IDE). Preference: a name starting with the folder name (<c>generic-pc-386-hdd-60mb.img</c>),
    /// then <c>freedos-hdd-*</c>, then the first; "games" and "floppy" images are never chosen.
    /// Writable when no other machine holds it, read-only otherwise. Returns false (with <see cref="LastError"/> when it failed) if nothing was mounted.
    /// </summary>
    public bool MountDefaultHardDisk(string directory)
    {
        if (!HasHardDisk || _hardDiskPath is not null || _hostFolders.ContainsKey("hd0") || !Directory.Exists(directory))
        {
            return false;
        }

        string folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(directory));
        string? file = Directory.EnumerateFiles(directory, "*.img")
            .Where(path => !IsGamesOrFloppyImage(path))
            .OrderBy(path => ImageRank(Path.GetFileName(path), folderName))
            .ThenBy(path => path, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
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

    /// <summary>
    /// First use of a new copy without a hard disk (no controller, or no suitable image): puts the first <c>*floppy*.img</c> of
    /// <paramref name="directory"/> in the empty drive A: (read only, so other machines may hold it too). An image that does not fit the drive is skipped.
    /// </summary>
    public bool MountDefaultFloppy(string directory)
    {
        if (_hardDiskPath is not null || FloppyPath(0) is not null || !Directory.Exists(directory))
        {
            return false;
        }

        string? file = Directory.EnumerateFiles(directory, "*.img")
            .Where(path => Path.GetFileName(path).Contains("floppy", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        return file is not null && InsertDisk(file, 0);
    }

    private static bool IsGamesOrFloppyImage(string path)
    {
        string name = Path.GetFileName(path);
        return name.Contains("games", StringComparison.OrdinalIgnoreCase) || name.Contains("floppy", StringComparison.OrdinalIgnoreCase);
    }

    private static int ImageRank(string name, string folderName) =>
        name.StartsWith(folderName, StringComparison.OrdinalIgnoreCase) ? 0 : name.StartsWith("freedos-hdd", StringComparison.OrdinalIgnoreCase) ? 1 : 2;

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

                if (CurrentCdPathUnsafe() is { } disc)
                {
                    media.Add(new MediaUse(CdRomSlot, disc, false));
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

    private readonly List<string> _configuredMediaProblems = [];

    /// <summary>Images the configuration names that could not be mounted (missing file, refused path, in use elsewhere), one line each; empty when all went in.</summary>
    public IReadOnlyList<string> ConfiguredMediaProblems
    {
        get
        {
            lock (_sync)
            {
                return [.. _configuredMediaProblems];
            }
        }
    }

    /// <summary>
    /// The images the stored configuration names go into the drives (they win over the first-use defaults). Nothing is built here: the paths are
    /// kept like those of a manual insert, so the next build (power-on or reset, <c>machine_configure apply</c>) puts them in the drives
    /// (<see cref="ReattachMediaUnsafe"/>). The paths come from a file, so each goes through <see cref="HostFolderPolicy"/> (relative, no <c>..</c>,
    /// below <see cref="ImageRoot"/>). A missing file or a refusal is logged and listed in <see cref="ConfiguredMediaProblems"/>; it never throws.
    /// Needs <see cref="MediaLocks.Sync"/> and <c>_sync</c>.
    /// </summary>
    private void StageConfiguredMediaUnsafe()
    {
        _configuredMediaProblems.Clear();
        foreach (PcHardwareMapper.ConfiguredImage image in PcHardwareMapper.ConfiguredImages(_configuration))
        {
            string? problem = null;
            try
            {
                string path = ImageRoot is null ? throw new HostFolderException("The image directory is unknown.") : HostFolderPolicy.Resolve(ImageRoot, image.Path);
                problem = !File.Exists(path) ? "image not found" : StageImageUnsafe(image, path);
            }
            catch (HostFolderException ex)
            {
                problem = ex.Message;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                problem = ex.Message;
            }

            if (problem is not null)
            {
                _configuredMediaProblems.Add($"{image.Point}: {image.Path}: {problem}");
                LogConfiguredMediaProblem(image.Point, image.Path, problem);
            }
        }
    }

    /// <summary>Claims the file for the drive and keeps its path; returns the reason when the drive cannot have it.</summary>
    private string? StageImageUnsafe(PcHardwareMapper.ConfiguredImage image, string path)
    {
        string slot = image.Point switch { "hd0" => HardDiskSlot, "driveA" => FloppySlot(0), "driveB" => FloppySlot(1), _ => CdRomSlot };
        if (image.Point == "hd0" && !HasHardDisk) return "the machine has no hard disk controller";
        if (image.Point == "cd0" && !(Is386 && PcHardwareMapper.HasCdRom(_configuration))) return "the machine has no CD-ROM drive";
        bool writable = image.Writable && (!new FileInfo(path).IsReadOnly);
        try
        {
            MediaLocks.Claim(this, slot, path, writable);
        }
        catch (MediaInUseException) when (writable)
        {
            writable = false; // another machine writes it: read only, as the first-use mount does
            try
            {
                MediaLocks.Claim(this, slot, path, writable: false);
            }
            catch (MediaInUseException)
            {
                return "the file is in use by another drive";
            }
        }
        catch (MediaInUseException)
        {
            return "the file is in use by another drive";
        }

        string full = Path.GetFullPath(path);
        switch (image.Point)
        {
            case "hd0":
                _hardDiskPath = full;
                _hardDiskWritable = writable;
                _ = _hostFolders.Remove("hd0");
                break;
            case "driveA":
            case "driveB":
                int drive = image.Point == "driveA" ? 0 : 1;
                _floppyPaths[drive] = full;
                _floppyWritable[drive] = writable;
                break;
            default:
                _cdPath = full;
                break;
        }

        return null;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Configured image for {Point} not mounted ({Path}): {Reason}")]
    private partial void LogConfiguredMediaProblem(string point, string path, string reason);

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

        if (_cdPath is { } disc && _build.Cd is { } cd)
        {
            try
            {
                cd.SetMedia(IsoImage.Open(disc));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                _cdPath = null;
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
