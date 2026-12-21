using WpfApp4.Services;

namespace WpfApp4.Modules.CreatiVision.Services;

public sealed partial class CreatiVisionEmulatorSession
{
    public bool IoAttached { get { lock (_sync) return _machine.Bus.IoCardAttached; } }

    public bool SetIoAttached(bool attached)
    {
        lock (_sync) _machine.Bus.SetIoCardAttached(attached);
        return true;
    }

    public EmulatorUserPortState? UserPort
    {
        get
        {
            lock (_sync)
            {
                if (!_machine.Bus.IoCardAttached) return null;
                var (output, mask) = _machine.Bus.IoOutput;
                return new(_machine.Bus.IoInput, output, mask, false);
            }
        }
    }

    public bool SetUserPortInput(byte value)
    {
        lock (_sync)
        {
            if (!_machine.Bus.IoCardAttached) return false;
            _machine.Bus.IoInput = value;
            return true;
        }
    }
}
