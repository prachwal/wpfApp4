using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Plus4;

/// <summary>Mapuje ośmiobitowy port 6529 Plus/4 na linie portu użytkownika.</summary>
internal sealed class Plus4UserPort6529 : IUserPort, IDevice
{
    private byte _output = 0xFF;
    private byte _input = 0xFF;

    public byte PortBPins => (byte)(_output & _input);
    public bool Pa2PinHigh => true;
    public bool Flag2PinHigh => true;
    public bool Sp2PinHigh => true;
    public bool Cnt2PinHigh => true;
    public event Action<byte>? PortBPinsChanged;
    public event Action<bool>? Pa2PinChanged { add { } remove { } }
    public string Name => "Plus/4 user port 6529";

    public void Write(byte value)
    {
        var previous = PortBPins;
        _output = value;
        NotifyChanged(previous);
    }

    public void SetPortBInput(byte levels)
    {
        var previous = PortBPins;
        _input = levels;
        NotifyChanged(previous);
    }

    public void SetPa2Input(bool high) { }
    public void SetFlag2Input(bool high) { }
    public void SetSp2Input(bool high) { }
    public void SetCnt2Input(bool high) { }
    public void Reset() => _output = _input = 0xFF;
    public void Advance(long cycles) => ArgumentOutOfRangeException.ThrowIfNegative(cycles);

    private void NotifyChanged(byte previous)
    {
        var current = PortBPins;
        if (current != previous) PortBPinsChanged?.Invoke(current);
    }
}
