using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Machines.Svi;

public sealed record Svi701ModemState(Uart8250State Uart, bool Ringing, bool Carrier);

/// <summary>
/// SV-701 telephone modem. STM-CC4-H, sheet 4 shows an 8250 clocked from the
/// MC14412 oscillator, with INTR wired directly to the expansion connector.
/// The byte endpoint represents the demodulated telephone signal.
/// </summary>
public sealed class Svi701Modem : ISerialMachinePort
{
    public const ushort BasePort = 0x20;
    private readonly Uart8250 _uart;
    private bool _ringing, _carrier;

    public Svi701Modem(Action raiseIrq)
    {
        _uart = new Uart8250(raiseIrq, SviBus.ClockHz, BasePort, 1_000_000, gateInterruptWithOut2: false);
    }

    public ISerialMachinePort SerialPort => this;
    public bool InterruptActive => _uart.InterruptActive;
    public bool OffHook => _uart.ComputerLines.Dtr;
    public SerialLineSettings FarSettings { get => _uart.FarSettings; set => _uart.FarSettings = value; }
    public bool HonorRts { get => _uart.HonorRts; set => _uart.HonorRts = value; }
    public bool WirePlug { get => _uart.WirePlug; set => _uart.WirePlug = value; }
    public SerialControlLines ComputerLines => _uart.ComputerLines;
    public event Action<SerialByte>? FarReceived
    {
        add => _uart.FarReceived += value;
        remove => _uart.FarReceived -= value;
    }

    public bool TrySendToComputer(byte value) => _uart.TrySendToComputer(value);
    public void DiscardPending() => _uart.DiscardPending();
    public void SetDeviceLines(SerialDeviceLines? lines) => SetTelephoneSignals(lines?.Ri == true, lines?.Dcd == true || lines?.Dsr == true);

    public void SetTelephoneSignals(bool ringing, bool carrier)
    {
        _ringing = ringing;
        _carrier = carrier;
        // The ring detector drives RI and the demodulator's carrier detector drives DSR.
        _uart.SetDeviceLines(new SerialDeviceLines(false, carrier, false, ringing));
    }

    public byte In(ushort port) => _uart.In(port);
    public void Out(ushort port, byte value) => _uart.Out(port, value);
    public void Advance(long cycles) => _uart.Advance(cycles);

    public void Reset()
    {
        _uart.Reset();
        SetTelephoneSignals(false, false);
    }

    public Svi701ModemState CaptureState() => new(_uart.CaptureState(), _ringing, _carrier);

    public void RestoreState(Svi701ModemState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _uart.RestoreState(state.Uart);
        SetTelephoneSignals(state.Ringing, state.Carrier);
    }
}
