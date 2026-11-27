using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Chips.C64.Cia;

namespace WpfApp4.Emu.Machines.C64.Cycle;

/// <summary>Mapuje linie portu użytkownika C64 na CIA2 w modelu cyklowym.</summary>
public sealed class C64CycleUserPortAdapter : IUserPort, ICiaPortInputSource, IDevice, IDisposable
{
    private readonly C64Cia _cia;
    private byte _portAInput = 0xFF;
    private byte _portBInput = 0xFF;
    private byte _lastPortBPins;
    private bool _lastPa2PinHigh;
    private bool _disposed;

    public C64CycleUserPortAdapter(C64Cia cia)
    {
        _cia = cia ?? throw new ArgumentNullException(nameof(cia));
        _lastPortBPins = PortBPins;
        _lastPa2PinHigh = Pa2PinHigh;
        _cia.AddInputSource(this);
        _cia.PortAPinsChanged += OnPortAPinsChanged;
        _cia.PortBPinsChanged += OnPortBPinsChanged;
    }

    public byte PortBPins => (byte)(_cia.PortBPins & _portBInput);
    public bool Pa2PinHigh => ((_cia.PortAPins & _portAInput & 0x04) != 0);
    public bool Flag2PinHigh => _cia.FlagPinHigh;
    public bool Sp2PinHigh => _cia.SerialPortOutput ? _cia.SerialOutputLevel : _cia.SpPinHigh;
    public bool Cnt2PinHigh => _cia.CntPinHigh;

    public event Action<byte>? PortBPinsChanged;
    public event Action<bool>? Pa2PinChanged;

    public string Name => "C64 CIA2 user port";

    public void SetPortBInput(byte levels)
    {
        if (_portBInput == levels) return;
        var previous = PortBPins;
        _portBInput = levels;
        NotifyPortBChanged(previous);
    }

    public void SetPa2Input(bool high)
    {
        var previous = Pa2PinHigh;
        _portAInput = high ? (byte)(_portAInput | 0x04) : (byte)(_portAInput & ~0x04);
        NotifyPa2Changed(previous);
    }

    public void SetFlag2Input(bool high) => _cia.SetFlagPin(high);
    public void SetSp2Input(bool high) => _cia.SetSerialPin(high);
    public void SetCnt2Input(bool high) => _cia.SetCntPin(high);

    public void Reset()
    {
        _portAInput = _portBInput = 0xFF;
        _cia.SetFlagPin(true);
        _cia.SetSerialPin(true);
        _cia.SetCntPin(true);
    }

    public void Advance(long cycles) => ArgumentOutOfRangeException.ThrowIfNegative(cycles);

    public void Sample(byte portAPins, byte portBPins, out byte portAInput, out byte portBInput)
    {
        portAInput = _portAInput;
        portBInput = _portBInput;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _cia.RemoveInputSource(this);
        _cia.PortAPinsChanged -= OnPortAPinsChanged;
        _cia.PortBPinsChanged -= OnPortBPinsChanged;
        _disposed = true;
    }

    private void OnPortAPinsChanged(byte _)
    {
        var pa2 = Pa2PinHigh;
        if (pa2 == _lastPa2PinHigh) return;
        _lastPa2PinHigh = pa2;
        Pa2PinChanged?.Invoke(pa2);
    }

    private void OnPortBPinsChanged(byte _)
        => NotifyPortBChanged(_lastPortBPins);

    private void NotifyPa2Changed(bool previous)
    {
        var current = Pa2PinHigh;
        if (current == previous) return;
        _lastPa2PinHigh = current;
        Pa2PinChanged?.Invoke(current);
    }

    private void NotifyPortBChanged(byte previous)
    {
        var current = PortBPins;
        _lastPortBPins = current;
        if (current != previous) PortBPinsChanged?.Invoke(current);
    }
}
