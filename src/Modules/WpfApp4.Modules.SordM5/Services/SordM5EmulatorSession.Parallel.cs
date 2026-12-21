namespace WpfApp4.Modules.SordM5.Services;

public sealed partial class SordM5EmulatorSession
{
    public bool Pi5Attached { get { lock (_sync) return _machine.Bus.Pi5 is not null; } }

    public bool SetPi5Attached(bool attached)
    {
        lock (_sync)
        {
            if (attached) _machine.Bus.AttachPi5();
            else
            {
                if (_machine.Bus.Fd5 is not null) return false;
                _machine.Bus.DetachPi5();
            }
            return true;
        }
    }

    public bool SetFd5Attached(bool attached)
    {
        lock (_sync)
        {
            if (attached == (_machine.Bus.Fd5 is not null)) return true;
            if (attached)
            {
                if (TryLoadLocalRom("fd5.rom") is not { Length: 0x4000 } rom) return false;
                _machine.Bus.AttachFd5(rom);
            }
            else
            {
                if (_disk is not null) return false;
                _machine.Bus.AttachPi5();
                _machine.Bus.DetachFd5();
            }
            return true;
        }
    }

    public bool Fd5Available => Fd5Attached || TryLoadLocalRom("fd5.rom") is { Length: 0x4000 };
}
