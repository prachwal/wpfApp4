using WpfApp4.Emu.Devices.Serial;

namespace WpfApp4.Emu.Machines.Plus4;

internal sealed class Plus4IecBinding
{
    private readonly Plus4Bus _machineBus;
    private readonly CbmIecBus _bus;

    public Plus4IecBinding(Plus4Bus machineBus, CbmIecBus bus)
    {
        _machineBus = machineBus;
        _bus = bus;
        SyncHostOutputs();
    }

    public void Advance(long cycles)
    {
        SyncHostOutputs();
        _bus.AdvanceBus(cycles);
    }

    public void Reset()
    {
        _bus.Reset();
        SyncHostOutputs();
    }

    private void SyncHostOutputs()
    {
        var ddr = _machineBus.CpuPortDdr;
        var port = _machineBus.CpuPortLatch;
        _bus.SetHostData((ddr & 0x01) == 0 || (port & 0x01) == 0);
        _bus.SetHostClock((ddr & 0x02) == 0 || (port & 0x02) == 0);
        _bus.SetHostAtn((ddr & 0x04) == 0 || (port & 0x04) == 0);
    }
}
