using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.Machines.Pet;

/// <summary>Port użytkownika PET: linie PB na VIA PA, PA2 na VIA CB2, FLAG2 na VIA CB1.</summary>
public sealed class PetUserPort : IUserPort, IDevice
{
    private readonly Via6522 _via;
    private bool _sp2 = true;
    private bool _cnt2 = true;

    public PetUserPort(Via6522 via)
    {
        _via = via ?? throw new ArgumentNullException(nameof(via));
        _via.PortAInput = 0xFF;
        _via.SetCb1(true);
        _via.SetCb2(true);
        _via.PortAOutputChanged += _ => PortBPinsChanged?.Invoke(PortBPins);
        _via.Cb2OutputChanged += level => Pa2PinChanged?.Invoke(level);
    }

    public string Name => "PET user port";
    public byte PortBPins => _via.Peek(1);
    public bool Pa2PinHigh => _via.Cb2;
    public bool Flag2PinHigh { get; private set; } = true;
    public bool Sp2PinHigh => _sp2;
    public bool Cnt2PinHigh => _cnt2;
    public event Action<byte>? PortBPinsChanged;
    public event Action<bool>? Pa2PinChanged;

    public void SetPortBInput(byte levels)
    {
        var previous = PortBPins;
        _via.PortAInput = levels;
        if (PortBPins != previous) PortBPinsChanged?.Invoke(PortBPins);
    }

    public void SetPa2Input(bool high) => _via.SetCb2(high);
    public void SetFlag2Input(bool high) { Flag2PinHigh = high; _via.SetCb1(high); }
    public void SetSp2Input(bool high) => _sp2 = high;
    public void SetCnt2Input(bool high) => _cnt2 = high;

    public void Reset()
    {
        _via.PortAInput = 0xFF;
        Flag2PinHigh = _sp2 = _cnt2 = true;
        _via.SetCb1(true);
        _via.SetCb2(true);
    }

    public void Advance(long cycles) => ArgumentOutOfRangeException.ThrowIfNegative(cycles);
}
