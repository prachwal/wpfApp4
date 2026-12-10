using WpfApp4.Emu.Chips.C64.Cia;
using WpfApp4.Emu.Devices.Serial;

namespace WpfApp4.Emu.Machines.C64.Cycle;

internal sealed class C64CycleIecBinding
{
    private readonly Cia6526 _cia;
    private readonly CbmIecBus _bus;

    public C64CycleIecBinding(Cia6526 cia, CbmIecBus bus)
    {
        _cia = cia;
        _bus = bus;
        _cia.PortAPinsChanged += UpdateOutputs;
        UpdateOutputs(_cia.PortAPins);
        UpdateInputs();
    }

    public void Advance()
    {
        _bus.AdvanceBus(1);
        UpdateInputs();
    }

    public void Reset()
    {
        _bus.Reset();
        UpdateOutputs(_cia.PortAPins);
    }

    public void UpdateInputs()
    {
        _cia.PortAInput = (byte)(0x3F | (_bus.ClockReleased ? 0x40 : 0) | (_bus.DataReleased ? 0x80 : 0));
    }

    private void UpdateOutputs(byte pins)
    {
        _bus.SetHostAtn((pins & 0x08) == 0);
        _bus.SetHostClock((pins & 0x10) == 0);
        _bus.SetHostData((pins & 0x20) == 0);
        UpdateInputs();
    }
}
