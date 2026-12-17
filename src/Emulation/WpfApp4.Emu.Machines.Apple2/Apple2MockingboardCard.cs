using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.Machines.Apple2;

/// <summary>Sweet Micro Systems Mockingboard C stereo sound card (2x 6522 VIA + 2x AY-3-8910) for slot 4.</summary>
public sealed class Apple2MockingboardCard : IApple2SlotSpaceCard, IApple2InterruptCard
{
    public const int Slot = 4;

    private readonly Via6522 _via1 = new();
    private readonly Via6522 _via2 = new();
    private readonly Ay38910 _ay1;
    private readonly Ay38910 _ay2;

    public Apple2MockingboardCard(long clockHz = Apple2Machine.ClockHz)
    {
        _ay1 = new Ay38910(clockHz, AyVariant.Ay38910);
        _ay2 = new Ay38910(clockHz, AyVariant.Ay38910);
        WireChannel(_via1, _ay1);
        WireChannel(_via2, _ay2);
    }

    public string Name => "Mockingboard C (slot 4)";
    public bool HasSlotRom => false;
    public bool HasExpansionRom => false;
    public bool HasSlotSpaceIo => true;
    public bool InterruptPending => _via1.Irq || _via2.Irq;
    public Via6522 Via1 => _via1;
    public Via6522 Via2 => _via2;
    public Ay38910 Ay1 => _ay1;
    public Ay38910 Ay2 => _ay2;

    /// <summary>Combined mono sample from both AY-3-8910 PSGs scaled for Apple II speaker mixing.</summary>
    public int MixedSample => (_ay1.Output + _ay2.Output) / 2;

    public byte ReadIo(uint offset) => 0xFF;
    public void WriteIo(uint offset, byte value) { }
    public byte ReadRom(uint offset) => ReadSlotSpace(offset);
    public byte ReadExpansionRom(uint offset) => 0xFF;
    public void WriteExpansion(uint offset, byte value) { }

    public byte ReadSlotSpace(uint offset) => (offset & 0x80) == 0
        ? _via1.Read(offset & 0x0F)
        : _via2.Read(offset & 0x0F);

    public void WriteSlotSpace(uint offset, byte value)
    {
        if ((offset & 0x80) == 0) _via1.Write(offset & 0x0F, value);
        else _via2.Write(offset & 0x0F, value);
    }

    public void Reset()
    {
        _via1.Reset();
        _via2.Reset();
        _ay1.Reset();
        _ay2.Reset();
    }

    public void Advance(long cycles)
    {
        if (cycles <= 0) return;
        _via1.Advance(cycles);
        _via2.Advance(cycles);
        _ay1.Advance(cycles);
        _ay2.Advance(cycles);
    }

    private static void WireChannel(Via6522 via, Ay38910 ay)
    {
        via.PortBOutputChanged += portB =>
        {
            if ((portB & 0x04) == 0)
            {
                ay.Reset();
                return;
            }

            switch (portB & 0x03)
            {
                case 0x03: // BDIR=1, BC1=1 -> Latch register address
                    ay.Out(0, via.PortAOutput);
                    break;
                case 0x02: // BDIR=1, BC1=0 -> Write selected register
                    ay.Out(1, via.PortAOutput);
                    break;
                case 0x01: // BDIR=0, BC1=1 -> Read selected register
                    via.PortAInput = ay.ReadRegister(ay.SelectedRegister);
                    break;
            }
        };
    }
}
