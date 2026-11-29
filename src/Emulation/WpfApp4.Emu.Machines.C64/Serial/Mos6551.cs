using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Serial;

namespace WpfApp4.Emu.Machines.Serial;

/// <summary>
/// MOS 6551 ACIA after its data sheet; used by the Plus/4, the SuperPET and the SwiftLink cartridge. Characters from the
/// far end arrive through <see cref="ISerialMachinePort"/>; the byte endpoint is the older path without line settings.
/// </summary>
public sealed class Mos6551 : IDevice, ISerialMachinePort
{
    public const int QueueCapacity = 256;

    // 1.8432 MHz crystal. 109.92 and 134.58 are rounded.
    private static readonly int[] BaudRates = [0, 50, 75, 110, 135, 150, 300, 600, 1200, 1800, 2400, 3600, 4800, 7200, 9600, 19200];

    private readonly SerialHostEndpoint _endpoint;
    private readonly int _clockHz;
    private readonly int _crystalMultiplier;
    private readonly Queue<byte> _incoming = new();
    private byte _command = 0x02, _control, _receiveData, _holding, _shift, _arriving;
    private bool _receiveFull, _holdingFull, _irq, _overrun, _parityError, _framingError, _receiving, _fromEndpoint;
    private long _transmitCycles, _receiveCycles;
    private SerialDeviceLines _lines;
    private bool _connected;

    public Mos6551(SerialHostEndpoint endpoint, int clockHz, int crystalMultiplier = 1)
    {
        _endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(crystalMultiplier);
        _clockHz = clockHz;
        _crystalMultiplier = crystalMultiplier;
        _lines = UnconnectedLines;
    }

    public string Name => "MOS 6551 ACIA";

    public bool Irq => _irq;

    public byte Control => _control;

    /// <summary>A rate that bypasses the baud generator (Turbo232 enhanced speeds).</summary>
    public int? EnhancedBaud { get; set; }

    /// <summary>The SwiftLink wires the modem's DCD to the DSR pin and the other way round.</summary>
    public bool SwapDcdDsr { get; set; }

    /// <summary>
    /// What the open inputs read. CTS is active so the transmitter works with nothing attached; DCD and DSR are inactive.
    /// </summary>
    public SerialDeviceLines UnconnectedLines
    {
        get => _unconnected;
        set
        {
            _unconnected = value;
            if (!_connected) _lines = value;
        }
    }

    private SerialDeviceLines _unconnected = new(true, false, false, false);

    public SerialLineSettings FarSettings { get; set; } = SerialLineSettings.Default;

    public bool HonorRts { get; set; }

    public bool WirePlug { get; set; }

    public event Action<SerialByte>? FarReceived;

    private bool Dtr => (_command & 0x01) != 0;

    private bool Rts => (_command & 0x0C) != 0;

    private bool ReceiveIrqEnabled => Dtr && (_command & 0x02) == 0;

    private bool TransmitIrqEnabled => Dtr && (_command & 0x0C) == 0x04;

    public SerialControlLines ComputerLines => new(Dtr, Rts);

    /// <summary>The rate and format the program chose; null while no internal clock is selected.</summary>
    public SerialLineSettings? ChipSettings
    {
        get
        {
            var baud = EnhancedBaud ?? BaudRates[_control & 0x0F] * _crystalMultiplier;
            if (baud <= 0) return null;
            var parity = (_command & 0x20) == 0 ? SerialParity.None : (_command >> 6) switch
            {
                0 => SerialParity.Odd,
                1 => SerialParity.Even,
                2 => SerialParity.Mark,
                _ => SerialParity.Space,
            };
            return new SerialLineSettings(baud, 8 - ((_control >> 5) & 3), parity, (_control & 0x80) != 0 ? 2 : 1);
        }
    }

    public bool TrySendToComputer(byte value)
    {
        if (_incoming.Count >= QueueCapacity) return false;
        _incoming.Enqueue(value);
        return true;
    }

    public void DiscardPending() => _incoming.Clear();

    public void SetDeviceLines(SerialDeviceLines? lines)
    {
        _connected = lines is not null;
        var next = lines ?? UnconnectedLines;
        if ((next.Dcd != _lines.Dcd || next.Dsr != _lines.Dsr) && Dtr) _irq = true;
        _lines = next;
    }

    public byte Peek(uint register) => (register & 3) switch
    {
        0 => _receiveData,
        1 => Status,
        2 => _command,
        _ => _control,
    };

    public byte Read(uint register)
    {
        var value = Peek(register);
        switch (register & 3)
        {
            case 0:
                _receiveFull = _overrun = _parityError = _framingError = false;
                break;
            case 1:
                _irq = false;
                break;
        }

        return value;
    }

    public void Write(uint register, byte value)
    {
        switch (register & 3)
        {
            case 0:
                _holding = value;
                _holdingFull = true;
                break;
            case 1: // programmed reset: the control register stays
                _command = (byte)((_command & 0xE0) | 0x02);
                _overrun = false;
                _irq = false;
                break;
            case 2:
                _command = value;
                if (TransmitIrqEnabled && !_holdingFull) _irq = true;
                break;
            default:
                _control = value;
                break;
        }
    }

    public void Reset()
    {
        _command = 0x02;
        _control = _receiveData = 0;
        _receiveFull = _holdingFull = _irq = _overrun = _parityError = _framingError = _receiving = false;
        _transmitCycles = _receiveCycles = 0;
        EnhancedBaud = null;
        _incoming.Clear();
        _endpoint.Reset();
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        AdvanceTransmit(cycles);
        AdvanceReceive(cycles);
    }

    private long FrameCycles(SerialLineSettings settings)
    {
        var bits = 1 + settings.DataBits + (settings.Parity == SerialParity.None ? 0 : 1) + settings.StopBits;
        return Math.Max(1, ((long)_clockHz * bits + settings.Baud - 1) / settings.Baud);
    }

    private void AdvanceTransmit(long cycles)
    {
        if (_transmitCycles > 0)
        {
            _transmitCycles -= cycles;
            if (_transmitCycles <= 0)
            {
                _transmitCycles = 0;
                CompleteTransmit(_shift);
            }
        }

        if (_transmitCycles != 0 || !_holdingFull || !Dtr || !_lines.Cts || ChipSettings is not { } settings) return;
        _shift = _holding;
        _holdingFull = false;
        _transmitCycles = FrameCycles(settings);
        if (TransmitIrqEnabled) _irq = true;
    }

    private void CompleteTransmit(byte value)
    {
        if (ChipSettings is not { } settings) return;
        _endpoint.SendOutput(value);
        if (WirePlug)
        {
            _ = TrySendToComputer(value);
            FarReceived?.Invoke(SerialFrameCodec.Transfer(value, settings, settings));
            return;
        }

        FarReceived?.Invoke(SerialFrameCodec.Transfer(value, settings, FarSettings));
    }

    private void AdvanceReceive(long cycles)
    {
        if (_receiving)
        {
            _receiveCycles -= cycles;
            if (_receiveCycles > 0) return;
            _receiving = false;
            CompleteReceive();
            return;
        }

        if (_incoming.Count > 0)
        {
            if (HonorRts && !Rts) return;
            // Without its own clock the chip sees nothing; the character waits.
            if (ChipSettings is not { } own) return;
            _arriving = _incoming.Dequeue();
            _fromEndpoint = false;
            _receiveCycles = FrameCycles(WirePlug ? own : FarSettings);
            _receiving = true;
        }
        else if (Dtr && !_receiveFull && ChipSettings is { } settings && _endpoint.TryReadInput(out _arriving))
        {
            _fromEndpoint = true;
            _receiveCycles = FrameCycles(settings);
            _receiving = true;
        }
    }

    private void CompleteReceive()
    {
        // A disabled receiver loses the character, as the hardware does.
        if (!Dtr || ChipSettings is not { } settings) return;
        var from = _fromEndpoint || WirePlug ? settings : FarSettings;
        var result = SerialFrameCodec.Transfer(_arriving, from, settings);
        if ((_command & 0x10) != 0) FarReceived?.Invoke(SerialFrameCodec.Transfer(result.Value, settings, WirePlug ? settings : FarSettings));
        if (_receiveFull)
        {
            _overrun = true;
        }
        else
        {
            _receiveData = result.Value;
            _receiveFull = true;
            _framingError = result.FramingError;
            _parityError = result.ParityError;
        }

        if (ReceiveIrqEnabled) _irq = true;
    }

    private byte Status
    {
        get
        {
            var bit5 = SwapDcdDsr ? _lines.Dsr : _lines.Dcd;
            var bit6 = SwapDcdDsr ? _lines.Dcd : _lines.Dsr;
            return (byte)((_irq ? 0x80 : 0) | (bit6 ? 0 : 0x40) | (bit5 ? 0 : 0x20)
                | (!_holdingFull ? 0x10 : 0) | (_receiveFull ? 0x08 : 0) | (_overrun ? 0x04 : 0)
                | (_framingError ? 0x02 : 0) | (_parityError ? 0x01 : 0));
        }
    }

    // The names match the older SuperPET state so that existing save states still load.
    public Mos6551State CaptureState() => new(0, _command, _control, _receiveData, _holdingFull ? _holding : _shift, _receiveFull,
        !_holdingFull, _irq, _overrun, _parityError, _framingError, !_lines.Dcd, !_lines.Dsr, _receiving, _transmitCycles, _receiveCycles, _arriving);

    public void RestoreState(Mos6551State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        (_command, _control, _receiveData) = (state.Command, state.Control, state.ReceiveData);
        _holding = _shift = state.TransmitData;
        (_receiveFull, _holdingFull, _irq, _overrun) = (state.ReceiveFull, !state.TransmitEmpty, state.Irq, state.Overrun);
        (_parityError, _framingError, _receiving) = (state.ParityError, state.FramingError, state.Receiving);
        (_transmitCycles, _receiveCycles) = (Math.Max(0, state.TransmitCycles), state.ReceiveCycles);
        _arriving = state.Arriving;
        _fromEndpoint = false;
        _lines = _lines with { Dcd = !state.DcdHigh, Dsr = !state.DsrHigh };
    }
}

public sealed record Mos6551State(
    byte Data, byte Command, byte Control, byte ReceiveData, byte TransmitData, bool ReceiveFull, bool TransmitEmpty, bool Irq,
    bool Overrun, bool ParityError, bool FramingError, bool DcdHigh, bool DsrHigh, bool Receiving, long TransmitCycles, long ReceiveCycles,
    byte Arriving = 0);
