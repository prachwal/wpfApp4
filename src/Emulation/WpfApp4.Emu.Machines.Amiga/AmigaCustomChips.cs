namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaCustomSnapshot(ushort Dmacon, ushort Intena, ushort Intreq, ushort Adkcon);

/// <summary>Partial OCS custom register block: interrupt/DMA control and Denise registers.</summary>
public sealed class AmigaCustomChips(AmigaDenise denise)
{
    public const ushort DmaconOffset = 0x096;
    public const ushort IntenaOffset = 0x09A;
    public const ushort IntreqOffset = 0x09C;
    public const ushort AdkconOffset = 0x09E;
    private ushort _dmacon, _intena, _intreq, _adkcon;
    public AmigaDenise Denise { get; } = denise ?? throw new ArgumentNullException(nameof(denise));
    public int InterruptLevel { get; private set; }
    public ushort Dmacon => _dmacon;
    public ushort Intena => _intena;
    public ushort Intreq => _intreq;

    public ushort ReadRegister(ushort offset) => offset switch
    {
        0x002 => _dmacon,
        0x01C => _intena,
        0x01E => _intreq,
        0x010 => _adkcon,
        _ => 0xFFFF
    };
    public void WriteRegister(ushort offset, ushort value)
    {
        switch (offset)
        {
            case DmaconOffset: _dmacon = SetClear(_dmacon, value); break;
            case IntenaOffset: _intena = SetClear(_intena, value); UpdateInterrupt(); break;
            case IntreqOffset: _intreq = SetClear(_intreq, value); UpdateInterrupt(); break;
            case AdkconOffset: _adkcon = SetClear(_adkcon, value); break;
            default: Denise.WriteRegister(offset, value); break;
        }
    }
    public void SetInterruptSource(int bit, bool active)
    {
        ushort mask = (ushort)(1 << bit);
        _intreq = active ? (ushort)(_intreq | mask) : (ushort)(_intreq & ~mask);
        UpdateInterrupt();
    }
    public AmigaCustomSnapshot Capture() => new(_dmacon, _intena, _intreq, _adkcon);
    public void Restore(AmigaCustomSnapshot s) { _dmacon=s.Dmacon; _intena=s.Intena; _intreq=s.Intreq; _adkcon=s.Adkcon; UpdateInterrupt(); }
    public void Reset() { _dmacon=_intena=_intreq=_adkcon=0; InterruptLevel=0; }
    private static ushort SetClear(ushort current, ushort value) => (value & 0x8000) != 0
        ? (ushort)(current | (value & 0x7FFF)) : (ushort)(current & ~(value & 0x7FFF));
    private void UpdateInterrupt()
    {
        InterruptLevel = 0;
        if ((_intena & 0x4000) == 0) return;
        ushort active = (ushort)(_intena & _intreq & 0x3FFF);
        if ((active & 0x2000) != 0) InterruptLevel = 6; // EXTER
        else if ((active & 0x1800) != 0) InterruptLevel = 5; // RBF / DSKSYN
        else if ((active & 0x0780) != 0) InterruptLevel = 4; // AUD0-AUD3
        else if ((active & 0x0070) != 0) InterruptLevel = 3; // COPER / VERTB / BLIT
        else if ((active & 0x0008) != 0) InterruptLevel = 2; // PORTS
        else if ((active & 0x0007) != 0) InterruptLevel = 1;
    }
}
