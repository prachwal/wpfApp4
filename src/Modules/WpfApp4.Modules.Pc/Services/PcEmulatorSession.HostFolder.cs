using System.IO;
using WpfApp4.Emu.Machines.Pc;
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
                _hostFolderStatus = HostFolderMissing;
                return;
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

    /// <summary>Puts the claimed folders in the drives of the built machine and takes out the ones that are no longer claimed.</summary>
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

            if (_hostFolders.TryGetValue(point, out string? path))
            {
                try
                {
                    FolderDiskImage image = FolderDiskImage.Build(path);
                    drive.Attach(image, Path.GetFileName(path));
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
            else if (point == "hd1")
            {
                if (drive.ImageName is not null && _secondDiskType != 0)
                {
                    drive.Eject();
                }

                _secondDiskType = 0;
            }
            else if (_hardDiskPath is null && drive.HasDisk)
            {
                drive.Eject(); // C: held a folder that is no longer shared
            }
        }

        SyncFixedDiskTypeUnsafe();
    }
}
