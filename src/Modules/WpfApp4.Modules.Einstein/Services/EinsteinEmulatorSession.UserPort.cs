using WpfApp4.Services;

namespace WpfApp4.Modules.Einstein.Services;

public sealed partial class EinsteinEmulatorSession
{
    public EmulatorUserPortState? UserPort
    {
        get
        {
            lock (_sync)
            {
                var bus = _machine.Bus;
                return bus.HasUserPort ? new(bus.UserPortInput, bus.UserPortOutputValue,
                    bus.UserPortOutputMask, bus.UserPortReady) : null;
            }
        }
    }

    public bool SetUserPortInput(byte value)
    {
        lock (_sync)
        {
            if (!_machine.Bus.HasUserPort) return false;
            _machine.Bus.SetUserPortInput(value);
            return true;
        }
    }

    public bool StrobeUserPort()
    {
        lock (_sync)
        {
            if (!_machine.Bus.HasUserPort) return false;
            _machine.Bus.StrobeUserPort();
            return true;
        }
    }
}
