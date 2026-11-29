using WpfApp4.Emu.Devices.Serial;

namespace WpfApp4.Emu.Machines.Vic20;

internal sealed class Vic20IecBinding
{
    private readonly Vic20Bus _machineBus;
    private readonly CbmIecBus _bus;

    public Vic20IecBinding(Vic20Bus machineBus, CbmIecBus bus)
    {
        _machineBus = machineBus;
        _bus = bus;
        SyncHostOutputs();
        SyncInputs();
    }

    public void Tick()
    {
        SyncHostOutputs();
        _bus.AdvanceBus(1);
        SyncInputs();
    }

    public void Reset()
    {
        _bus.Reset();
        SyncHostOutputs();
        SyncInputs();
    }

    private void SyncHostOutputs()
    {
        var via1 = _machineBus.Via1;
        var ddrA = via1.Peek(3);
        var portA = via1.Peek(1);
        _bus.SetHostAtn((ddrA & 0x80) == 0 || (portA & 0x80) == 0);

        var via2 = _machineBus.Via2;
        var pcr = via2.Peek(12);
        _bus.SetHostClock((pcr & 0x0E) < 0x08 || !via2.Ca2);
        _bus.SetHostData((pcr & 0xE0) < 0x80 || !via2.Cb2);
    }

    private void SyncInputs() => _machineBus.SyncIecInputs(_bus.ClockReleased, _bus.DataReleased);
}
