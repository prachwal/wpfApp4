namespace WpfApp4.Emu.Abstractions.Serial;

public sealed record SerialLineUartState(SerialLineSettings Settings, SerialLineSettings ReceiveSettings,
    SerialLineSettings SendSettings, bool PreviousTxd, bool Receiving, long ReceiveTime, int ReceiveBit,
    int ReceiveShift, bool[]? Frame, long SendTime, bool Rxd);

/// <summary>
/// The UART at the far end of the cable, clocked by the machine. Its bit time comes only from its own settings.
/// Time is counted in units of 1/(2 * baud * clock) so no rounding accumulates. A level is taken as constant during one
/// Advance call, so callers advance at most a few cycles at a time.
/// </summary>
public sealed class SerialLineUart
{
    private readonly long _clockHz;
    private bool _previousTxd = true;
    private bool _receiving;
    private long _receiveTime;
    private int _receiveBit;
    private int _receiveShift;
    private bool[]? _frame;
    private long _sendTime;

    // Settings copied at the start edge: a format change applies from the next frame, never mid-frame.
    private SerialLineSettings _receiveSettings = SerialLineSettings.Default;
    private SerialLineSettings _sendSettings = SerialLineSettings.Default;

    public SerialLineUart(long clockHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        _clockHz = clockHz;
    }

    public SerialLineSettings Settings { get; set; } = SerialLineSettings.Default;

    /// <summary>Level of the wire towards the computer; true is idle.</summary>
    public bool Rxd { get; private set; } = true;

    public bool IsSending => _frame is not null;
    public bool IsReceiving => _receiving;

    public event Action<SerialByte>? Received;

    public SerialLineUartState CaptureState() => new(Settings, _receiveSettings, _sendSettings, _previousTxd,
        _receiving, _receiveTime, _receiveBit, _receiveShift, _frame?.ToArray(), _sendTime, Rxd);

    public void RestoreState(SerialLineUartState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        Settings = state.Settings;
        _receiveSettings = state.ReceiveSettings;
        _sendSettings = state.SendSettings;
        _previousTxd = state.PreviousTxd;
        _receiving = state.Receiving;
        _receiveTime = state.ReceiveTime;
        _receiveBit = state.ReceiveBit;
        _receiveShift = state.ReceiveShift;
        _frame = state.Frame?.ToArray();
        _sendTime = state.SendTime;
        Rxd = state.Rxd;
    }

    public bool TrySend(byte value)
    {
        if (_frame is not null) return false;
        _sendSettings = Settings;
        _frame = SerialFrameCodec.Encode(value, _sendSettings);
        Rxd = _frame[0];
        return true;
    }

    public void Advance(long cycles, bool txd)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        AdvanceSend(cycles);
        AdvanceReceive(cycles, txd);
    }

    public void Reset()
    {
        _frame = null;
        _receiving = false;
        _previousTxd = true;
        _sendTime = 0;
        Rxd = true;
    }

    private void AdvanceSend(long cycles)
    {
        if (_frame is null) return;
        _sendTime += cycles * _sendSettings.Baud;
        var length = (long)_frame.Length * _clockHz;
        if (_sendTime >= length)
        {
            // The overshoot is the start of the next frame, so back-to-back frames keep the exact bit clock. It stays
            // below one bit time because callers advance a few cycles at a time.
            _sendTime = Math.Min(_sendTime - length, _clockHz);
            _frame = null;
            Rxd = true;
            return;
        }

        Rxd = _frame[_sendTime / _clockHz];
    }

    private void AdvanceReceive(long cycles, bool txd)
    {
        var fellNow = _previousTxd && !txd;
        _previousTxd = txd;
        if (!_receiving)
        {
            if (!fellNow) return;
            _receiving = true;
            _receiveBit = 0;
            _receiveShift = 0;
            _receiveTime = 0;
            _receiveSettings = Settings;
        }

        _receiveTime += cycles * 2L * _receiveSettings.Baud;
        var parityBits = _receiveSettings.Parity == SerialParity.None ? 0 : 1;
        var stopIndex = 1 + _receiveSettings.DataBits + parityBits;

        // Bit n is sampled in its middle: (2n + 1) half bits after the start edge.
        while (_receiving && _receiveTime >= (2L * _receiveBit + 1) * _clockHz)
        {
            if (_receiveBit == 0 && txd)
            {
                _receiving = false; // false start bit
                return;
            }

            if (_receiveBit > 0 && _receiveBit < stopIndex && txd) _receiveShift |= 1 << (_receiveBit - 1);
            if (_receiveBit == stopIndex)
            {
                _receiving = false;
                var data = _receiveShift & SerialFrameCodec.Mask(_receiveSettings);
                var parityError = parityBits == 1
                    && ((_receiveShift >> _receiveSettings.DataBits & 1) != 0) != SerialFrameCodec.ParityBit(data, _receiveSettings.Parity);
                Received?.Invoke(new SerialByte((byte)data, !txd, parityError));
                return;
            }

            _receiveBit++;
        }
    }
}
