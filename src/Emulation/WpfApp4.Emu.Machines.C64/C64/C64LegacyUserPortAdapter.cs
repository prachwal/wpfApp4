using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Cia6526;

namespace WpfApp4.Emu.Machines.C64;

/// <summary>Mapuje port użytkownika C64 na uproszczony CIA 6526.</summary>
internal sealed class C64LegacyUserPortAdapter : IC64UserPort, IDevice, IDisposable
{
    private readonly Cia6526 _cia;
    private bool _pa2Input = true;
    private bool _flag2Input = true;
    private bool _sp2Input = true;
    private bool _cnt2Input = true;
    private byte _lastPortBPins;
    private bool _lastPa2PinHigh;

    public C64LegacyUserPortAdapter(Cia6526 cia)
    {
        ArgumentNullException.ThrowIfNull(cia);
        _cia = cia;
        _cia.PortAInput = (byte)((_cia.PortAInput & ~0x04) | 0x04);
        _cia.PortBInput = 0xFF;
        _lastPortBPins = PortBPins;
        _lastPa2PinHigh = Pa2PinHigh;
        _cia.PortAOutput += OnPortAOutput;
        _cia.PortBOutput += OnPortBOutput;
        _cia.PcPulsed += OnPcPulsed;
    }

    public byte PortBPins => _cia.Peek(1);
    public bool Pa2PinHigh => (_cia.Read(0) & 0x04) != 0;
    public bool Flag2PinHigh => _flag2Input;
    public bool Sp2PinHigh => _cia.SerialPortOutput ? _cia.SerialOutputLevel : _sp2Input;
    public bool Cnt2PinHigh => _cia.SerialPortOutput ? _cia.CntOutputLevel : _cnt2Input;
    public event Action? PcPulsed;
    public event Action<byte>? PortBPinsChanged;
    public event Action<bool>? Pa2PinChanged;
    public string Name => "C64 legacy user port";

    public void SetPortBInput(byte levels)
    {
        var previous = PortBPins;
        _cia.PortBInput = levels;
        NotifyPortBChanged(previous);
    }

    public void SetPa2Input(bool high)
    {
        var previous = Pa2PinHigh;
        _pa2Input = high;
        UpdatePa2Input();
        NotifyPa2Changed(previous);
    }

    public void SetFlag2Input(bool high)
    {
        _flag2Input = high;
        _cia.SetFlag(high);
    }

    public void SetSp2Input(bool high)
    {
        _sp2Input = high;
        _cia.SetSerialPin(high);
    }

    public void SetCnt2Input(bool high)
    {
        _cnt2Input = high;
        _cia.SetCnt(high);
    }

    public void Reset()
    {
        _pa2Input = _flag2Input = _sp2Input = _cnt2Input = true;
        _cia.PortBInput = 0xFF;
        UpdatePa2Input();
        _cia.SetFlag(true);
        _cia.SetSerialPin(true);
        _cia.SetCnt(true);
        _lastPortBPins = PortBPins;
        _lastPa2PinHigh = Pa2PinHigh;
    }

    public void Advance(long cycles) => ArgumentOutOfRangeException.ThrowIfNegative(cycles);

    public void Dispose()
    {
        _cia.PortAOutput -= OnPortAOutput;
        _cia.PortBOutput -= OnPortBOutput;
        _cia.PcPulsed -= OnPcPulsed;
    }

    private void OnPcPulsed() => PcPulsed?.Invoke();

    private void OnPortAOutput(byte _)
    {
        var previous = _lastPa2PinHigh;
        NotifyPa2Changed(previous);
    }

    private void OnPortBOutput(byte _)
    {
        var previous = _lastPortBPins;
        NotifyPortBChanged(previous);
    }

    private void NotifyPa2Changed(bool previous)
    {
        var current = Pa2PinHigh;
        _lastPa2PinHigh = current;
        if (current != previous) Pa2PinChanged?.Invoke(current);
    }

    private void NotifyPortBChanged(byte previous)
    {
        var current = PortBPins;
        _lastPortBPins = current;
        if (current != previous) PortBPinsChanged?.Invoke(current);
    }

    private void UpdatePa2Input()
    {
        _cia.PortAInput = _pa2Input ? (byte)(_cia.PortAInput | 0x04) : (byte)(_cia.PortAInput & ~0x04);
    }
}
