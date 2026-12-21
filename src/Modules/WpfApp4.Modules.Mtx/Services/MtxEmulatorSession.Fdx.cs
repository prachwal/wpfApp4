using System.IO;
using WpfApp4.Emu.Machines.Mtx;
using WpfApp4.Services;

namespace WpfApp4.Modules.Mtx.Services;

public sealed partial class MtxEmulatorSession
{
    private readonly EmulatorDiskDriveConfiguration[] _fdxDrives =
        [new(0, false, true, true, 0), new(1, false, true, true, 0), new(2, false, true, true, 0), new(3, false, true, true, 0)];

    public IReadOnlyList<EmulatorDiskDriveConfiguration> DiskDriveConfigurations
    {
        get { lock (_sync) return _fdxAttached ? (EmulatorDiskDriveConfiguration[])_fdxDrives.Clone() : []; }
    }

    public bool ConfigureDiskDrive(EmulatorDiskDriveConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        lock (_sync)
        {
            if (!_fdxAttached || (uint)configuration.DriveIndex >= 4 || configuration.StepRate > 3) return false;
            _fdxDrives[configuration.DriveIndex] = configuration;
            _machine.Bus.Fdx!.ConfigureDrive(configuration.DriveIndex,
                new(configuration.EightInch, configuration.DoubleSided, configuration.DoubleTrack, configuration.StepRate));
        }
        StateChanged?.Invoke();
        return true;
    }

    private void ConfigureFdxDrives(MtxMachine machine)
    {
        if (machine.Bus.Fdx is not { } fdx) return;
        foreach (var drive in _fdxDrives)
            fdx.ConfigureDrive(drive.DriveIndex, new(drive.EightInch, drive.DoubleSided, drive.DoubleTrack, drive.StepRate));
    }

    private void RestoreFdxDriveConfigurations()
    {
        if (_machine.Bus.Fdx is not { } fdx) return;
        var drives = fdx.Capture().Drives;
        for (int i = 0; i < drives.Length; i++)
            _fdxDrives[i] = new(i, drives[i].EightInch, drives[i].DoubleSided, drives[i].DoubleTrack, drives[i].StepRate);
    }

    public bool FdxAttached { get { lock (_sync) return _fdxAttached; } }
    public bool CommunicationsAttached { get { lock (_sync) return _communicationsAttached; } }

    public bool SetCommunicationsAttached(bool attached)
    {
        lock (_sync)
        {
            if (!attached && _fdxAttached) return false;
            _machine.Bus.SetCommunicationsAttached(attached);
            _communicationsAttached = attached;
            if (!attached)
            {
                _serial.Serve(null);
                _serialB.Serve(null);
            }
        }
        StateChanged?.Invoke();
        return true;
    }
    public bool FdxAvailable
    {
        get
        {
            lock (_sync)
            {
                string path = Path.Combine(AppContext.BaseDirectory, "roms", "mtx", "fdx.rom");
                return _fdxAttached || (_communicationsAttached && _currentProfile == MtxMachine.ProfileMtx512 && File.Exists(path) && new FileInfo(path).Length == MtxBus.RomSize);
            }
        }
    }

    public bool SetFdxAttached(bool attached)
    {
        lock (_sync)
        {
            if (_fdxAttached == attached) return true;
            if (attached && !FdxAvailable) return false;
            if (!attached && _hdxImage is not null)
            {
                LastError = _localization.GetString("Mtx_HdxEjectFirst");
                return false;
            }
            if (!attached && (_disks[2] is not null || _disks[3] is not null))
            {
                LastError = "Eject drives 2 and 3 before disconnecting FDX.";
                return false;
            }
            byte[]? boot = attached ? TryLoadLocalRom("fdx.rom") : null;
            if (attached && boot?.Length != MtxBus.RomSize) return false;
            _fdxAttached = attached;
            _fdxBootRom = boot;
            _machine = CreateMachine(_currentProfile, _cartridgeImage);
            AttachPeripherals(_machine);
            ApplyInputsUnsafe();
            _frameVersion++;
            BreakpointHit = false;
            LastError = null;
        }
        StateChanged?.Invoke();
        return true;
    }

    public int DiskDriveCount { get { lock (_sync) return _fdxAttached ? 4 : 2; } }
}
