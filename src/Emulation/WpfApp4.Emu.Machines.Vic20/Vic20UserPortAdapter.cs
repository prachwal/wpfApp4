using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.Machines.Vic20;

/// <summary>Mapuje linie PB0–PB7, CB1 i CB2 portu użytkownika na VIA1.</summary>
internal sealed class Vic20UserPortAdapter : IUserPort, IDevice, IDisposable
{
    private readonly Via6522 _via;
    private byte _portBInput = 0xFF;
    private bool _cb1Input = true;
    private bool _sp2Input = true;
    private bool _cnt2Input = true;
    private byte _lastPortBPins;
    private bool _lastCb2PinHigh;

    public Vic20UserPortAdapter(Via6522 via)
    {
        ArgumentNullException.ThrowIfNull(via);
        _via = via;
        _via.PortBInput = _portBInput;
        _lastPortBPins = _via.Peek(0);
        _lastCb2PinHigh = _via.Cb2;
        _via.PortBOutputChanged += OnPortBOutputChanged;
        _via.Cb2OutputChanged += OnCb2OutputChanged;
    }

    public byte PortBPins => _via.Peek(0);
    internal byte PortBInput => _portBInput;
    public bool Pa2PinHigh => _via.Cb2;
    public bool Flag2PinHigh => _cb1Input;
    public bool Sp2PinHigh => _sp2Input;
    public bool Cnt2PinHigh => _cnt2Input;
    public event Action<byte>? PortBPinsChanged;
    public event Action<bool>? Pa2PinChanged;
    public string Name => "VIC-20 user port";

    public void SetPortBInput(byte levels)
    {
        var previous = PortBPins;
        _portBInput = levels;
        _via.PortBInput = levels;
        NotifyPortBChanged(previous);
    }

    public void SetPa2Input(bool high)
    {
        var previous = Pa2PinHigh;
        _via.SetCb2(high);
        NotifyCb2Changed(previous);
    }

    public void SetFlag2Input(bool high)
    {
        _cb1Input = high;
        _via.SetCb1(high);
    }

    public void SetSp2Input(bool high) => _sp2Input = high;

    public void SetCnt2Input(bool high) => _cnt2Input = high;

    public void Reset()
    {
        _portBInput = 0xFF;
        _cb1Input = _sp2Input = _cnt2Input = true;
        _via.PortBInput = _portBInput;
        _via.SetCb1(true);
        _via.SetCb2(true);
        _lastPortBPins = PortBPins;
        _lastCb2PinHigh = Pa2PinHigh;
    }

    public void Advance(long cycles) => ArgumentOutOfRangeException.ThrowIfNegative(cycles);

    public void Dispose()
    {
        _via.PortBOutputChanged -= OnPortBOutputChanged;
        _via.Cb2OutputChanged -= OnCb2OutputChanged;
    }

    private void OnPortBOutputChanged(byte _) => NotifyPortBChanged(_lastPortBPins);

    private void OnCb2OutputChanged(bool _) => NotifyCb2Changed(_lastCb2PinHigh);

    private void NotifyPortBChanged(byte previous)
    {
        var current = PortBPins;
        _lastPortBPins = current;
        if (current != previous) PortBPinsChanged?.Invoke(current);
    }

    private void NotifyCb2Changed(bool previous)
    {
        var current = Pa2PinHigh;
        _lastCb2PinHigh = current;
        if (current != previous) Pa2PinChanged?.Invoke(current);
    }
}
