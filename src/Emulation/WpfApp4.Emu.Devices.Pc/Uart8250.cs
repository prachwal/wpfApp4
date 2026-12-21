using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Serial;

namespace WpfApp4.Emu.Devices.Pc;

/// <summary>
/// UART 8250/16450 of the IBM PC serial card (COM1 = 3F8h, IRQ 4). Registers after the National 8250 data sheet, as the
/// IBM Technical Reference lists them. The frame time comes from the divisor latch (115200 / divisor) and the line format
/// from LCR, so a program and the far end must agree, as on a real cable: a mismatch shows as framing or parity errors.
/// The interrupt line is gated by MCR bit 3 (OUT2) as on the card. Loopback (MCR bit 4) feeds TX back to RX and maps
/// the modem lines to MCR as the data sheet says.
/// </summary>
/// <remarks>
/// ponytail: no FIFO (8250 has none), a character is judged on its own frame (see <see cref="SerialFrameCodec"/>), and 1.5
/// stop bits for 5-bit words are modelled as 2. Upgrade path: a 16550 FIFO register set if a program needs it.
/// </remarks>
public sealed class Uart8250 : IPortMapped, ISerialMachinePort
{
    public const int ReceiveQueueCapacity = 256;
    public const byte DefaultDivisorLow = 0x0C; // 9600 baud, as the reference card model powers up

    private const byte LsrDataReady = 0x01, LsrOverrun = 0x02, LsrParity = 0x04, LsrFraming = 0x08, LsrThre = 0x20, LsrTemt = 0x40;
    private const byte MsrDeltaMask = 0x0F, MsrLinesMask = 0xF0;

    private readonly Action _raiseIrq;
    private readonly long _clockHz;
    private readonly int _baudBase;
    private readonly bool _gateInterruptWithOut2;
    private readonly Queue<byte> _incoming = new();

    private byte _ier, _lcr, _mcr, _scratch, _rbr, _thr, _shift;
    private byte _dll = DefaultDivisorLow, _dlm;
    private byte _lsr; // error bits only; THRE, TEMT and data-ready are read from the registers
    private byte _modemLines, _modemDelta;
    private bool _dataReady, _thrFull, _transmitting, _receiving, _threPending, _lastInterrupt, _settingsDirty = true;
    private bool _suppressShiftOutput, _suppressThrOutput;
    private long _transmitCycles, _receiveCycles;
    private byte _arriving;
    private SerialLineSettings? _chipSettings;
    private SerialLineSettings _transmitOwn = SerialLineSettings.Default, _receiveOwn = SerialLineSettings.Default;
    private SerialDeviceLines? _deviceLines;

    /// <param name="raiseIrq">Raises the interrupt line (PIC IRQ 4 for COM1).</param>
    /// <param name="clockHz">The machine's clock; a frame lasts its bit count in cycles of this clock.</param>
    /// <param name="basePort">3F8h for COM1; eight registers from the base.</param>
    public Uart8250(Action raiseIrq, long clockHz, ushort basePort = 0x3F8, int inputClockHz = 1_843_200,
        bool gateInterruptWithOut2 = true)
    {
        _raiseIrq = raiseIrq ?? throw new ArgumentNullException(nameof(raiseIrq));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        ArgumentOutOfRangeException.ThrowIfLessThan(inputClockHz, 16);
        _clockHz = clockHz;
        _baudBase = inputClockHz / 16;
        _gateInterruptWithOut2 = gateInterruptWithOut2;
        BasePort = basePort;
    }

    public string Name => "UART 8250 (COM1)";

    public ushort BasePort { get; }
    public bool InterruptActive => InterruptCondition() && (!_gateInterruptWithOut2 || (_mcr & 0x08) != 0);

    public IReadOnlyList<PortRange> Ports => [new(BasePort, (ushort)(BasePort + 7))];

    public SerialLineSettings FarSettings { get; set; } = SerialLineSettings.Default;

    public bool HonorRts { get; set; }

    public bool WirePlug { get; set; }

    /// <summary>DTR (MCR bit 0) and RTS (MCR bit 1), the lines the computer drives.</summary>
    public SerialControlLines ComputerLines => new((_mcr & 0x01) != 0, (_mcr & 0x02) != 0);

    /// <summary>The line format and rate the program programmed; null while the divisor latch is zero.</summary>
    public SerialLineSettings? ChipSettings
    {
        get
        {
            if (_settingsDirty)
            {
                _chipSettings = ComputeChipSettings();
                _settingsDirty = false;
            }

            return _chipSettings;
        }
    }

    /// <summary>A character from the program, as the far end reads it.</summary>
    public event Action<SerialByte>? FarReceived;

    public Uart8250State CaptureState()
    {
        return new(BasePort, _clockHz, FarSettings, HonorRts, WirePlug, _ier, _lcr, _mcr, _scratch, _rbr, _thr, _shift,
            _dll, _dlm, _lsr, _modemLines, _modemDelta, _dataReady, _thrFull, _transmitting, _receiving,
            _threPending, _lastInterrupt, _transmitCycles, _receiveCycles, _arriving, _transmitOwn, _receiveOwn, _incoming.ToArray());
    }

    public void ValidateState(Uart8250State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.BasePort != BasePort || state.ClockHz != _clockHz || state.Incoming is null
            || state.Incoming.Length > ReceiveQueueCapacity || !ValidSettings(state.FarSettings)
            || !ValidSettings(state.TransmitOwn) || !ValidSettings(state.ReceiveOwn)
            || state.TransmitCycles < 0 || state.ReceiveCycles < 0
            || (state.Transmitting != (state.TransmitCycles > 0)) || (state.Receiving != (state.ReceiveCycles > 0))
            || (state.Ier & 0xF0) != 0 || (state.Mcr & 0xE0) != 0 || (state.Lsr & ~0x0E) != 0
            || (state.ModemLines & 0x0F) != 0 || (state.ModemDelta & 0xF0) != 0)
            throw new InvalidDataException("Invalid or incompatible UART state.");
    }

    private static bool ValidSettings(SerialLineSettings? settings) => settings is not null && settings.Baud > 0
        && settings.DataBits is >= 5 and <= 8 && Enum.IsDefined(settings.Parity) && settings.StopBits is >= 1 and <= 2;

    public void RestoreState(Uart8250State state)
    {
        ValidateState(state);
        _ier = state.Ier; _lcr = state.Lcr; _mcr = state.Mcr; _scratch = state.Scratch;
        _rbr = state.Rbr; _thr = state.Thr; _shift = state.Shift; _dll = state.Dll; _dlm = state.Dlm; _lsr = state.Lsr;
        _modemLines = state.ModemLines; _modemDelta = state.ModemDelta; _dataReady = state.DataReady;
        _thrFull = state.ThrFull; _transmitting = state.Transmitting; _receiving = state.Receiving;
        _threPending = state.ThrePending; _lastInterrupt = state.LastInterrupt;
        _transmitCycles = state.TransmitCycles; _receiveCycles = state.ReceiveCycles; _arriving = state.Arriving;
        _transmitOwn = state.TransmitOwn; _receiveOwn = state.ReceiveOwn;
        FarSettings = state.FarSettings; HonorRts = state.HonorRts; WirePlug = state.WirePlug;
        // A byte in either transmit register may already have reached the host since the save.
        // Preserve the shift timing and loopback while preventing a second external delivery.
        _suppressShiftOutput = state.Transmitting;
        _suppressThrOutput = state.ThrFull;
        _incoming.Clear();
        foreach (byte value in state.Incoming) _incoming.Enqueue(value);
        _settingsDirty = true;
    }

    private bool Loopback => (_mcr & 0x10) != 0;

    private bool Dlab => (_lcr & 0x80) != 0;

    public bool TrySendToComputer(byte value)
    {
        if (_incoming.Count >= ReceiveQueueCapacity) return false;
        _incoming.Enqueue(value);
        return true;
    }

    public void DiscardPending() => _incoming.Clear();

    public void SetDeviceLines(SerialDeviceLines? lines)
    {
        _deviceLines = lines;
        if (!Loopback) RefreshModemLines(lines is { } l ? ToMsrLines(l) : (byte)0);
    }

    public byte In(ushort port)
    {
        switch (port & 7)
        {
            case 0:
                if (Dlab) return _dll;
                _dataReady = false;
                UpdateInterrupt();
                return _rbr;
            case 1: return Dlab ? _dlm : _ier;
            case 2: return ReadIir();
            case 3: return _lcr;
            case 4: return _mcr;
            case 5:
            {
                // THRE and TEMT follow the registers; the error bits clear when read (data-ready stays until RBR is read).
                var lsr = (byte)((_dataReady ? LsrDataReady : 0) | (_lsr & (LsrOverrun | LsrParity | LsrFraming))
                    | (!_thrFull ? LsrThre : 0) | (!_thrFull && !_transmitting ? LsrTemt : 0));
                _lsr &= unchecked((byte)~(LsrOverrun | LsrParity | LsrFraming));
                UpdateInterrupt();
                return lsr;
            }
            case 6:
            {
                var msr = (byte)(_modemLines | _modemDelta);
                _modemDelta = 0;
                UpdateInterrupt();
                return msr;
            }
            default: return _scratch;
        }
    }

    public void Out(ushort port, byte value)
    {
        switch (port & 7)
        {
            case 0:
                if (Dlab) { _dll = value; _settingsDirty = true; return; }
                _thr = value;
                _thrFull = true;
                _suppressThrOutput = false;
                _threPending = false;
                UpdateInterrupt();
                break;
            case 1:
                if (Dlab) { _dlm = value; _settingsDirty = true; return; }
                _ier = (byte)(value & 0x0F);
                // Enabling the THRE interrupt while the holding register is empty raises it at once.
                if ((_ier & 0x02) != 0 && !_thrFull) _threPending = true;
                UpdateInterrupt();
                break;
            case 3:
                _lcr = value;
                _settingsDirty = true;
                break;
            case 4:
                _mcr = (byte)(value & 0x1F);
                RefreshModemLines(Loopback ? LoopbackModemLines() : _deviceLines is { } l ? ToMsrLines(l) : (byte)0);
                UpdateInterrupt();
                break;
            case 7:
                _scratch = value;
                break;
        }
    }

    // perf-reviewed 2026-12-03: no allocation per call; ChipSettings is cached and rebuilt only after a divisor or LCR write. Idle path is four field checks.
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        // Idle path: nothing to shift in or out, so the common case costs four checks.
        if (!_transmitting && !_thrFull && !_receiving && _incoming.Count == 0) return;

        if (_transmitting)
        {
            _transmitCycles -= cycles;
            if (_transmitCycles <= 0) CompleteTransmit();
        }

        if (!_transmitting && _thrFull && ChipSettings is { } own && (!HonorRts || (_mcr & 0x02) != 0))
            StartTransmit(own);

        if (_receiving)
        {
            _receiveCycles -= cycles;
            if (_receiveCycles <= 0) CompleteReceive();
        }

        if (!_receiving && _incoming.Count > 0 && ChipSettings is { } receive)
            StartReceive(receive);
    }

    public void Reset()
    {
        _incoming.Clear();
        _ier = _lcr = _mcr = _scratch = _rbr = _thr = _shift = _dlm = 0;
        _dll = DefaultDivisorLow;
        _lsr = 0;
        _modemLines = _modemDelta = 0;
        _dataReady = _thrFull = _transmitting = _receiving = _threPending = _lastInterrupt = false;
        _suppressShiftOutput = _suppressThrOutput = false;
        _transmitCycles = _receiveCycles = 0;
        _settingsDirty = true;
        _deviceLines = null;
    }

    private void StartTransmit(SerialLineSettings own)
    {
        _shift = _thr;
        _suppressShiftOutput = _suppressThrOutput;
        _suppressThrOutput = false;
        _thrFull = false;
        _threPending = true; // the holding register is empty again as soon as the character moves to the shift register
        _transmitOwn = own;
        _transmitting = true;
        _transmitCycles = FrameCycles(own);
        UpdateInterrupt();
    }

    private void CompleteTransmit()
    {
        _transmitting = false;
        _transmitCycles = 0;
        if (Loopback)
        {
            Deliver(new SerialByte(_shift, false, false));
            return;
        }

        if (WirePlug)
        {
            // TXD wired to RXD: the bits come back exactly as sent, and the far end sees nothing.
            Deliver(SerialFrameCodec.Transfer(_shift, _transmitOwn, _transmitOwn));
            return;
        }

        if (!_suppressShiftOutput) FarReceived?.Invoke(SerialFrameCodec.Transfer(_shift, _transmitOwn, FarSettings));
        _suppressShiftOutput = false;
        UpdateInterrupt();
    }

    private void StartReceive(SerialLineSettings own)
    {
        _arriving = _incoming.Dequeue();
        _receiveOwn = own;
        _receiving = true;
        // The far end's frame time is what the wire carries, so that is what the receiver waits for.
        _receiveCycles = FrameCycles(FarSettings);
    }

    private void CompleteReceive()
    {
        _receiving = false;
        _receiveCycles = 0;
        Deliver(SerialFrameCodec.Transfer(_arriving, FarSettings, _receiveOwn));
    }

    private void Deliver(SerialByte value)
    {
        if (_dataReady)
        {
            _lsr |= LsrOverrun; // the old character stays in RBR; the new one is lost
        }
        else
        {
            _rbr = value.Value;
            _dataReady = true;
        }

        if (value.ParityError) _lsr |= LsrParity;
        if (value.FramingError) _lsr |= LsrFraming;
        UpdateInterrupt();
    }

    private long FrameCycles(SerialLineSettings settings)
    {
        var bits = 1 + settings.DataBits + (settings.Parity == SerialParity.None ? 0 : 1) + settings.StopBits;
        return Math.Max(1, (_clockHz * bits + settings.Baud - 1) / settings.Baud);
    }

    private SerialLineSettings? ComputeChipSettings()
    {
        var divisor = _dlm << 8 | _dll;
        if (divisor == 0) return null;
        var baud = Math.Max(1, _baudBase / divisor);
        var parity = (_lcr & 0x08) == 0 ? SerialParity.None
            : (_lcr & 0x20) != 0 ? ((_lcr & 0x10) != 0 ? SerialParity.Space : SerialParity.Mark)
            : ((_lcr & 0x10) != 0 ? SerialParity.Even : SerialParity.Odd);
        return new SerialLineSettings(baud, (_lcr & 0x03) + 5, parity, (_lcr & 0x04) != 0 ? 2 : 1);
    }

    private byte ReadIir()
    {
        byte iir;
        if ((_ier & 0x04) != 0 && (_lsr & (LsrOverrun | LsrParity | LsrFraming)) != 0) iir = 0x06;
        else if ((_ier & 0x01) != 0 && _dataReady) iir = 0x04;
        else if (_threPending && (_ier & 0x02) != 0)
        {
            iir = 0x02;
            _threPending = false; // reading IIR clears a THRE source
            UpdateInterrupt();
        }
        else if ((_ier & 0x08) != 0 && (_modemDelta & MsrDeltaMask) != 0) iir = 0x00;
        else iir = 0x01;
        return iir;
    }

    private bool InterruptCondition() =>
        ((_ier & 0x04) != 0 && (_lsr & (LsrOverrun | LsrParity | LsrFraming)) != 0)
        || ((_ier & 0x01) != 0 && _dataReady)
        || (_threPending && (_ier & 0x02) != 0)
        || ((_ier & 0x08) != 0 && (_modemDelta & MsrDeltaMask) != 0);

    private void UpdateInterrupt()
    {
        // OUT2 (MCR bit 3) gates the line; the 8259 takes the rising edge.
        var active = InterruptActive;
        if (active && !_lastInterrupt) _raiseIrq();
        _lastInterrupt = active;
    }

    private byte LoopbackModemLines() =>
        // Loopback: RTS to CTS, DTR to DSR, OUT1 to RI, OUT2 to DCD.
        (byte)(((_mcr & 0x02) != 0 ? 0x10 : 0) | ((_mcr & 0x01) != 0 ? 0x20 : 0) | ((_mcr & 0x04) != 0 ? 0x40 : 0) | ((_mcr & 0x08) != 0 ? 0x80 : 0));

    private static byte ToMsrLines(SerialDeviceLines lines) =>
        (byte)((lines.Cts ? 0x10 : 0) | (lines.Dsr ? 0x20 : 0) | (lines.Ri ? 0x40 : 0) | (lines.Dcd ? 0x80 : 0));

    // The delta bits (DCTS, DDSR, TERI, DDCD) latch each change until MSR is read.
    private void RefreshModemLines(byte lines)
    {
        var changed = (byte)((lines ^ _modemLines) & MsrLinesMask);
        _modemDelta |= (byte)((changed >> 4) & MsrDeltaMask);
        _modemLines = lines;
        UpdateInterrupt();
    }
}
