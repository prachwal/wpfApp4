using System.IO;
using Microsoft.Extensions.Logging;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Services;

namespace WpfApp4.Modules.Pc.Services;

/// <summary>
/// A host folder shared as a hard disk (<c>hdd-folder</c>, T17.13). The folder comes from the configuration, so it is untrusted:
/// the path is checked by <see cref="HostFolderPolicy"/> against <see cref="ImageRoot"/>, the guest sees it only after the user ticks
/// the consent box (<see cref="HostFolderConsent"/>, never set from MCP, never kept between sessions), and the folder is registered with
/// <see cref="MediaLocks"/> as a writable medium (one machine at a time, nested folders conflict).
/// </summary>
public sealed partial class PcEmulatorSession
{
    public const string HostFolderNone = "none";
    public const string HostFolderNoConsent = "no-consent";
    public const string HostFolderReady = "ready";
    public const string HostFolderMounted = "mounted";
    public const string HostFolderMissing = "missing";
    public const string HostFolderRefused = "refused";
    public const string HostFolderBusy = "busy";

    private readonly Dictionary<string, string> _hostFolders = new(StringComparer.Ordinal);
    private bool _hostFolderConsent;
    private string _hostFolderStatus = HostFolderNone;
    private byte _secondDiskType;
    private readonly Dictionary<string, FolderDiskImage> _folderImages = new(StringComparer.Ordinal);
    private readonly object _hostFolderInfoLock = new();
    private readonly List<string> _hostFolderConflicts = [];
    private string? _hostFolderError;
    private Timer? _folderTimer;

    /// <summary>How often changes the guest wrote are copied to the host folder (a flush waits until the guest stops writing).</summary>
    public const int HostFolderFlushSeconds = 2;

    /// <summary>The last write-back problem (empty folder, full path, a file the host holds open...); null after a flush that worked.</summary>
    public string? HostFolderError
    {
        get
        {
            lock (_hostFolderInfoLock)
            {
                return _hostFolderError;
            }
        }
    }

    /// <summary>Copies written beside files that the host changed meanwhile (<c>.conflict-*</c>), newest last.</summary>
    public IReadOnlyList<string> HostFolderConflicts
    {
        get
        {
            lock (_hostFolderInfoLock)
            {
                return [.. _hostFolderConflicts];
            }
        }
    }

    /// <summary>The image directory below which folders may be shared; null = nothing may be shared.</summary>
    public string? ImageRoot { get; set; }

    /// <summary>Consent of the user to share the configured folder with the guest. Off for every new session.</summary>
    public bool HostFolderConsent
    {
        get
        {
            lock (_sync)
            {
                return _hostFolderConsent;
            }
        }
        set
        {
            lock (_sync)
            {
                if (_hostFolderConsent == value)
                {
                    return;
                }

                _hostFolderConsent = value;
            }

            RefreshHostFolders();
        }
    }

    /// <summary>One of the <c>HostFolder*</c> values; <see cref="HostFolderNone"/> when the configuration has no hdd-folder.</summary>
    public string HostFolderStatus
    {
        get
        {
            lock (_sync)
            {
                return _hostFolderStatus;
            }
        }
    }

    /// <summary>Full path of the shared folders by drive (hd0, hd1); only what passed the checks and the media lock.</summary>
    public IReadOnlyDictionary<string, string> HostFolders
    {
        get
        {
            lock (_sync)
            {
                return new Dictionary<string, string>(_hostFolders);
            }
        }
    }

    /// <summary>
    /// Works out again which folders the configuration shares and puts them in the drives of a built machine. Called after the
    /// configuration or the consent changed. Takes the media lock first, as every insert does.
    /// </summary>
    public void RefreshHostFolders()
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            _hostFolders.Clear();
            IReadOnlyList<PcHardwareMapper.HostFolderRequest> requests = PcHardwareMapper.HardDiskFolders(_configuration);
            if (requests.Count == 0)
            {
                _hostFolderStatus = HostFolderNone;
            }
            else if (!_hostFolderConsent)
            {
                _hostFolderStatus = HostFolderNoConsent;
            }
            else
            {
                _hostFolderStatus = HostFolderReady;
                foreach (PcHardwareMapper.HostFolderRequest request in requests)
                {
                    ClaimHostFolderUnsafe(request);
                }
            }

            AttachHostFoldersUnsafe();
        }
    }

    private void ClaimHostFolderUnsafe(PcHardwareMapper.HostFolderRequest request)
    {
        try
        {
            if (ImageRoot is null || (request.Point != "hd0" && !(IsAt && request.Point == "hd1")))
            {
                throw new HostFolderException("The folder cannot be placed.");
            }

            string path = HostFolderPolicy.Resolve(ImageRoot, request.Path);
            if (!Directory.Exists(path))
            {
                // The consent is given and the path passed the policy (below ImageRoot), so a default folder is created on demand.
                try
                {
                    _ = Directory.CreateDirectory(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _hostFolderStatus = HostFolderMissing;
                    return;
                }
            }

            if (request.Point == "hd0" && _hardDiskPath is not null)
            {
                throw new HostFolderException("Drive C: holds an image.");
            }

            MediaLocks.Claim(this, MediaLocks.HostFolderSlotPrefix + request.Point, path, writable: true);
            _hostFolders[request.Point] = path;
        }
        catch (MediaInUseException)
        {
            _hostFolderStatus = HostFolderBusy;
            LastError = MediaInUseException.MessageKey;
        }
        catch (HostFolderException ex)
        {
            _hostFolderStatus = HostFolderRefused;
            LastError = ex.Message;
        }
    }

    /// <summary>A single folder name for "New folder": no separators, no dots-only name, no characters Windows forbids.</summary>
    public static bool IsValidFolderName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name is not ("." or "..")
        && name.Trim() == name && name[^1] != '.' && !name.Contains("..", StringComparison.Ordinal);

    /// <summary>
    /// Stores <paramref name="fullPath"/> (a folder the user chose) as the <c>path</c> of the hd1 hdd-folder attachment, relative to
    /// <see cref="ImageRoot"/>. The policy is not widened: a folder outside the root is refused. Never touches the consent.
    /// </summary>
    /// <returns>Null when stored, else the reason (English, for the status line).</returns>
    public string? ChooseHostFolder(string fullPath)
    {
        if (ImageRoot is null)
        {
            return "The image directory is unknown.";
        }

        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ImageRoot));
        string chosen = Path.TrimEndingDirectorySeparator(Path.GetFullPath(fullPath));
        if (!HostFolderPolicy.IsInside(root, chosen) || string.Equals(root, chosen, StringComparison.OrdinalIgnoreCase))
        {
            return "The folder is outside the image directory.";
        }

        return StoreHostFolder(Path.GetRelativePath(root, chosen).Replace(Path.DirectorySeparatorChar, '/'), create: false);
    }

    /// <summary>Creates <paramref name="name"/> directly under <see cref="ImageRoot"/> and stores it as the hd1 folder.</summary>
    /// <returns>Null when done, else the reason.</returns>
    public string? CreateHostFolder(string? name) =>
        IsValidFolderName(name) ? StoreHostFolder(name!, create: true) : "The folder name is not valid.";

    private string? StoreHostFolder(string relative, bool create)
    {
        if (ImageRoot is null || !IsAt)
        {
            return "The folder cannot be placed.";
        }

        try
        {
            string full = HostFolderPolicy.Resolve(ImageRoot, relative);
            if (create)
            {
                _ = Directory.CreateDirectory(full);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }

        MachineConfiguration current = _configuration;
        PlacedComponent[] components = [.. current.Components];
        int index = Array.FindIndex(components, c => c.ComponentId == CardIds.FdcHdcAt);
        if (index < 0)
        {
            return "The folder cannot be placed.";
        }

        Dictionary<string, PlacedAttachment> attachments = new(components[index].Attachments ?? new Dictionary<string, PlacedAttachment>());
        attachments["hd1"] = new PlacedAttachment(AttachmentIds.HardDiskFolder, new Dictionary<string, string> { ["path"] = relative });
        components[index] = components[index] with { Attachments = attachments };
        return SetConfiguration(current with { Components = components }) ? null : "The configuration was refused.";
    }

    /// <summary>
    /// Puts the claimed folders in the drives of the built machine and takes out the ones that are no longer claimed (their pending
    /// writes go to the host first). A folder that is in its drive already stays, so what the guest wrote is not dropped.
    /// </summary>
    private void AttachHostFoldersUnsafe()
    {
        if (_build is null)
        {
            return;
        }

        foreach (string point in (string[])["hd0", "hd1"])
        {
            HardDrive? drive = point == "hd0" ? _build.HardDisk : _build.At?.HardDriveD;
            if (drive is null)
            {
                continue;
            }

            _ = _folderImages.TryGetValue(point, out FolderDiskImage? current);
            if (_hostFolders.TryGetValue(point, out string? path))
            {
                if (current is not null && drive.HasDisk && string.Equals(current.Folder, path, StringComparison.OrdinalIgnoreCase))
                {
                    _hostFolderStatus = HostFolderMounted;
                    continue; // already in the drive
                }

                try
                {
                    FolderDiskImage image = FolderDiskImage.Build(path, writable: true);
                    image.Flushed += OnHostFolderFlushed;
                    drive.Attach(image, Path.GetFileName(path));
                    _folderImages[point] = image;
                    StartFolderTimerUnsafe();
                    _hostFolderStatus = HostFolderMounted;
                    if (point == "hd1")
                    {
                        _secondDiskType = image.FixedDiskType;
                    }
                }
                catch (HostFolderException ex)
                {
                    _ = _hostFolders.Remove(point);
                    _hostFolderStatus = HostFolderRefused;
                    LastError = ex.Message;
                }
            }
            else
            {
                if (current is not null)
                {
                    _ = current.Flush(force: true);
                    _ = _folderImages.Remove(point);
                    if (drive.HasDisk && _hardDiskPath is null || point == "hd1")
                    {
                        drive.Eject(); // closes the image, which writes what is left
                    }
                }

                if (point == "hd1")
                {
                    _secondDiskType = 0;
                }
            }
        }

        SyncFixedDiskTypeUnsafe();
    }

    private void StartFolderTimerUnsafe() =>
        _folderTimer ??= new Timer(_ => FlushHostFolders(force: false), null, TimeSpan.FromSeconds(HostFolderFlushSeconds), TimeSpan.FromSeconds(HostFolderFlushSeconds));

    /// <summary>Writes the guest's changes to the shared folders now (<paramref name="force"/>) or when the guest has stopped writing.</summary>
    public void FlushHostFolders(bool force)
    {
        FolderDiskImage[] images;
        lock (_sync)
        {
            images = [.. _folderImages.Values];
        }

        foreach (FolderDiskImage image in images)
        {
            _ = image.Flush(force);
        }
    }

    private void OnHostFolderFlushed(FolderFlushResult result)
    {
        lock (_hostFolderInfoLock)
        {
            _hostFolderError = result.Errors.Count > 0 ? string.Join(" ", result.Errors) : null;
            foreach ((string original, string written) in result.Conflicts)
            {
                _hostFolderConflicts.Add(written);
                LogHostFolderConflict(original, written);
            }
        }

        if (result.Errors.Count > 0)
        {
            LogHostFolderFlushFailed(result.Errors.Count, result.Errors[0]);
        }
        else
        {
            LogHostFolderFlushed(result.Changes, result.Deleted.Count);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Writing the shared folder failed ({Count} problems), the first: {First}")]
    private partial void LogHostFolderFlushFailed(int count, string first);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The host changed {Original} meanwhile: the guest's version went to {Written}")]
    private partial void LogHostFolderConflict(string original, string written);

    [LoggerMessage(Level = LogLevel.Information, Message = "The shared folder was written: {Changes} changes, {Deleted} moved to .deleted")]
    private partial void LogHostFolderFlushed(int changes, int deleted);
}
