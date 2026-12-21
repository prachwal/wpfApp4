using WpfApp4.Emu.Devices.Pia;

namespace WpfApp4.Emu.Machines.CreatiVision;

public sealed partial class CreatiVisionBus
{
    private Pia6820? _ioCard;

    public bool IoCardAttached => _ioCard is not null;

    public void SetIoCardAttached(bool attached)
    {
        if (attached) _ioCard ??= new Pia6820 { PortBInput = 0xff };
        else _ioCard = null;
    }

    public byte IoInput
    {
        get => _ioCard?.PortBInput ?? 0xff;
        set { if (_ioCard is { } card) card.PortBInput = value; }
    }

    public (byte Output, byte Mask) IoOutput
    {
        get
        {
            if (_ioCard is not { } card) return (0, 0);
            var state = card.CaptureState();
            return ((byte)(state.Orb & state.Ddrb), state.Ddrb);
        }
    }
}
