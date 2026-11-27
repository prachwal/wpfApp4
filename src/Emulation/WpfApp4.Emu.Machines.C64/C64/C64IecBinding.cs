using WpfApp4.Emu.Devices.Cia6526;
using WpfApp4.Emu.Devices.Serial;

namespace WpfApp4.Emu.Machines.C64;

internal sealed class C64IecBinding
{
    private readonly Cia6526 _cia;
    private readonly CbmIecBus _bus;

    public C64IecBinding(Cia6526 cia, CbmIecBus bus)
    {
        _cia = cia;
        _bus = bus;
        _cia.PortAOutput += UpdateOutputs;
        UpdateOutputs(0);
        UpdateInputs();
    }

    public void UpdateInputs()
    {
        var input = (byte)0x3F;
        if (_bus.ClockReleased) input |= 0x40;
        if (_bus.DataReleased) input |= 0x80;
        _cia.PortAInput = input;
    }

    public void Advance(long cycles)
    {
        _bus.AdvanceBus(cycles);
        UpdateInputs();
    }

    public void Reset()
    {
        _bus.Reset();
        UpdateOutputs(0);
    }

    private void UpdateOutputs(byte _)
    {
        var pins = _cia.Read(0);
        _bus.SetHostAtn((pins & 0x08) == 0);
        _bus.SetHostClock((pins & 0x10) == 0);
        _bus.SetHostData((pins & 0x20) == 0);
        UpdateInputs();
    }
}
