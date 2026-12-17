using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Serial;

namespace WpfApp4.Emu.Devices.MosTechnology;

/// <summary>
/// MOS 6551 ACIA after its data sheet; used by the Plus/4, the SuperPET and the SwiftLink cartridge. Characters from the
/// far end arrive through <see cref="ISerialMachinePort"/>; the byte endpoint is the older path without line settings.
/// </summary>
public sealed class Mos6551 : IDevice, ISerialMachinePort
{
    public const int QueueCapacity = 1024;

    // 1.8432 MHz crystal. 109.92 and 134.58 are rounded.
    private static readonly int[] BaudRates = [0, 50, 75, 110, 135, 150, 300, 600, 1200, 1800, 2400, 3600, 4800, 7200, 9600, 19200];

    private readonly SerialHostEndpoint _endpoint;
    private readonly int _clockHz;
    private readonly int _crystalMultiplier;
    private readonly Queue<byte> _incoming = new();
    private byte _command = 0x02, _control, _receiveData, _holding, _shift, _arriving;
    private bool _receiveFull, _holdingFull, _irq, _overrun, _parityError, _framingError, _receiving, _fromEndpoint;
    private long _transmitCycles, _receiveCycles, _idleIrqCycles;

    // Format and cable settings latched when a frame starts; completion uses these, never the live registers.
    private SerialLineSettings _txOwn = SerialLineSettings.Default, _txFar = SerialLineSettings.Default;
    private SerialLineSettings _rxOwn = SerialLineSettings.Default, _rxFar = SerialLineSettings.Default;
    private bool _txWire, _rxWire;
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
    public int? EnhancedBaud
    {
        get => _enhancedBaud;
        set
        {
            _enhancedBaud = value;
            _chipSettingsValid = false;
        }
    }

    private int? _enhancedBaud;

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

    public SerialLineSettings FarSettings
    {
        get => _farSettings;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            // The record constructor does not check the baud rate; a zero would divide by zero in FrameCycles.
            ArgumentOutOfRangeException.ThrowIfLessThan(value.Baud, 1);
            _farSettings = value;
        }
    }

    private SerialLineSettings _farSettings = SerialLineSettings.Default;

    public bool HonorRts { get; set; }

    public bool WirePlug { get; set; }

    public event Action<SerialByte>? FarReceived;

    private bool Dtr => (_command & 0x01) != 0;

    private bool Echo => (_command & 0x10) != 0;

    // With echo on, RTS reads active (WDC data sheet, as cited for finding 6).
    private bool Rts => Echo || (_command & 0x0C) != 0;

    private bool ReceiveIrqEnabled => Dtr && (_command & 0x02) == 0;

    private bool TransmitIrqEnabled => Dtr && (_command & 0x0C) == 0x04;

    public SerialControlLines ComputerLines => new(Dtr, Rts);

    // Cached because the idle path reads it every cycle; any change to control, command, EnhancedBaud or the state invalidates it.
    private SerialLineSettings? _chipSettings;
    private bool _chipSettingsValid;

    /// <summary>The rate and format the program chose; null while no internal clock is selected.</summary>
    public SerialLineSettings? ChipSettings
    {
        get
        {
            if (!_chipSettingsValid)
            {
                _chipSettings = ComputeChipSettings();
                _chipSettingsValid = true;
            }

            return _chipSettings;
        }
    }

    private SerialLineSettings? ComputeChipSettings()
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
        // DCD or DSR changes interrupt only with the receiver interrupt enabled (command bit 1 clear, DTR on): W65C51N data sheet.
        if ((next.Dcd != _lines.Dcd || next.Dsr != _lines.Dsr) && ReceiveIrqEnabled) _irq = true;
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
        _chipSettingsValid = false;
        switch (register & 3)
        {
            case 0:
                _holding = value;
                _holdingFull = true;
                break;
            case 1: // programmed reset (MOS 6551 data sheet): clears the overrun bit and command bits 4-0; control and the IRQ latch stay
                _command = (byte)((_command & 0xE0) | 0x02);
                _overrun = false;
                break;
            case 2:
                _command = value;
                // A transmitter interrupt needs a clock: with no baud rate selected nothing is shifted out to interrupt for.
                if (TransmitIrqEnabled && !_holdingFull && _lines.Cts && ChipSettings is not null) _irq = true;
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
        _chipSettingsValid = false;
        _receiveFull = _holdingFull = _irq = _overrun = _parityError = _framingError = _receiving = false;
        _transmitCycles = _receiveCycles = _idleIrqCycles = 0;
        EnhancedBaud = null;
        _incoming.Clear();
        _endpoint.Reset();
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        AdvanceTransmit(cycles);
        AdvanceIdleTransmitIrq(cycles);
        AdvanceReceive(cycles);
    }

    // With nothing to send, an enabled transmitter interrupts once per character time while CTS is active.
    private void AdvanceIdleTransmitIrq(long cycles)
    {
        if (_transmitCycles != 0 || _holdingFull || !TransmitIrqEnabled || !_lines.Cts || ChipSettings is not { } settings)
        {
            _idleIrqCycles = 0;
            return;
        }

        _idleIrqCycles += cycles;
        if (_idleIrqCycles < FrameCycles(settings)) return;
        _idleIrqCycles = 0;
        _irq = true;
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
        (_txOwn, _txFar, _txWire) = (settings, FarSettings, WirePlug);
        _transmitCycles = FrameCycles(settings);
        if (TransmitIrqEnabled) _irq = true;
    }

    private void CompleteTransmit(byte value)
    {
        _endpoint.SendOutput(value);
        if (_txWire) _ = TrySendToComputer(value);
        FarReceived?.Invoke(SerialFrameCodec.Transfer(value, _txOwn, _txWire ? _txOwn : _txFar));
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
            BeginReceive(own, fromEndpoint: false);
        }
        else if (Dtr && !_receiveFull && ChipSettings is { } settings && _endpoint.TryReadInput(out _arriving))
        {
            BeginReceive(settings, fromEndpoint: true);
        }
    }

    private void BeginReceive(SerialLineSettings own, bool fromEndpoint)
    {
        (_rxOwn, _rxFar, _rxWire, _fromEndpoint) = (own, FarSettings, WirePlug, fromEndpoint);
        _receiveCycles = FrameCycles(fromEndpoint || _rxWire ? own : _rxFar);
        _receiving = true;
    }

    private void CompleteReceive()
    {
        // A disabled receiver loses the character, as the hardware does.
        if (!Dtr) return;
        var from = _fromEndpoint || _rxWire ? _rxOwn : _rxFar;
        var result = SerialFrameCodec.Transfer(_arriving, from, _rxOwn);
        if (Echo)
        {
            // The echo leaves on TXD like any transmitted byte, so the byte endpoint sees it too.
            FarReceived?.Invoke(SerialFrameCodec.Transfer(result.Value, _rxOwn, _rxWire ? _rxOwn : _rxFar));
            _endpoint.SendOutput(result.Value);
        }
        if (_receiveFull)
        {
            _overrun = true;
        }
        else
        {
            _receiveData = result.Value;
            _receiveFull = true;
            _framingError = result.FramingError;
            // Mark and space parity are transmitted but never checked (data sheet, command register).
            _parityError = (_rxOwn.Parity is SerialParity.Even or SerialParity.Odd) && result.ParityError;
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
                | (!_holdingFull && _lines.Cts ? 0x10 : 0) | (_receiveFull ? 0x08 : 0) | (_overrun ? 0x04 : 0)
                | (_framingError ? 0x02 : 0) | (_parityError ? 0x01 : 0));
        }
    }

    // The names match the older SuperPET state so that existing save states still load.
    public Mos6551State CaptureState() => new(0, _command, _control, _receiveData, _holding, _receiveFull,
        !_holdingFull, _irq, _overrun, _parityError, _framingError, !_lines.Dcd, !_lines.Dsr, _receiving, _transmitCycles, _receiveCycles,
        _arriving, _shift, _fromEndpoint, _idleIrqCycles, _txOwn, _txFar, _txWire, _rxOwn, _rxFar, _rxWire, _enhancedBaud);

    public void RestoreState(Mos6551State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        (_command, _control, _receiveData) = (state.Command, state.Control, state.ReceiveData);
        // A state without EnhancedBaud predates it: the cartridge's current rate stays. A saved "none" cannot clear it, as
        // the cartridge keeps its own selection outside the chip.
        EnhancedBaud = state.EnhancedBaud ?? EnhancedBaud;
        _chipSettingsValid = false;
        // A state without TransmitOwn predates ShiftData and the holding register. The old chip kept its one byte in
        // TransmitData: while it shifted (TransmitCycles > 0) it was not waiting in a holding register, and it was held
        // with TransmitEmpty false when no clock was set. Its received byte is in Data.
        var older = state.TransmitOwn is null;
        var shifting = older && state.TransmitCycles > 0;
        _holding = state.TransmitData;
        _shift = older ? state.TransmitData : state.ShiftData;
        (_receiveFull, _holdingFull, _irq, _overrun) = (state.ReceiveFull, !state.TransmitEmpty && !shifting, state.Irq, state.Overrun);
        (_parityError, _framingError, _receiving) = (state.ParityError, state.FramingError, state.Receiving);
        (_transmitCycles, _receiveCycles, _idleIrqCycles) = (Math.Max(0, state.TransmitCycles), state.ReceiveCycles, state.IdleIrqCycles);
        _arriving = older ? state.Data : state.Arriving;
        _fromEndpoint = state.FromEndpoint;

        // Older states carry no latches; the current registers are the best available guess for them.
        // A hand-made state can carry settings no chip can run (a zero baud rate divides by zero); those fall back as if absent.
        _txOwn = Runnable(state.TransmitOwn) ?? ChipSettings ?? SerialLineSettings.Default;
        _txFar = Runnable(state.TransmitFar) ?? _txOwn;
        _txWire = state.TransmitWire;
        _rxOwn = Runnable(state.ReceiveOwn) ?? ChipSettings ?? SerialLineSettings.Default;
        _rxFar = Runnable(state.ReceiveFar) ?? _rxOwn;
        _rxWire = state.ReceiveWire;
        _lines = _lines with { Dcd = !state.DcdHigh, Dsr = !state.DsrHigh };
    }

    /// <summary>The settings unchanged when the chip can run them (the same rules as the panel), otherwise null.</summary>
    private static SerialLineSettings? Runnable(SerialLineSettings? settings)
    {
        if (settings is null) return null;
        var parity = settings.Parity switch
        {
            SerialParity.None => 'N',
            SerialParity.Even => 'E',
            SerialParity.Odd => 'O',
            SerialParity.Mark => 'M',
            SerialParity.Space => 'S',
            _ => '?',
        };
        return SerialLineSettings.TryParse(settings.Baud, $"{settings.DataBits}{parity}{settings.StopBits}", out var valid) ? valid : null;
    }
}

// The trailing fields are optional so that states saved before they existed still load.
public sealed record Mos6551State(
    byte Data, byte Command, byte Control, byte ReceiveData, byte TransmitData, bool ReceiveFull, bool TransmitEmpty, bool Irq,
    bool Overrun, bool ParityError, bool FramingError, bool DcdHigh, bool DsrHigh, bool Receiving, long TransmitCycles, long ReceiveCycles,
    byte Arriving = 0, byte ShiftData = 0, bool FromEndpoint = false, long IdleIrqCycles = 0,
    SerialLineSettings? TransmitOwn = null, SerialLineSettings? TransmitFar = null, bool TransmitWire = false,
    SerialLineSettings? ReceiveOwn = null, SerialLineSettings? ReceiveFar = null, bool ReceiveWire = false, int? EnhancedBaud = null);
