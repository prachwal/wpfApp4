using System.IO;
using WpfApp4.Emu.Machines.Mtx;

namespace WpfApp4.Modules.Mtx.Services;

public sealed partial class MtxEmulatorSession
{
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
