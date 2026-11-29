namespace WpfApp4.Emu.Abstractions.Serial;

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

    public SerialLineUart(long clockHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        _clockHz = clockHz;
    }

    public SerialLineSettings Settings { get; set; } = SerialLineSettings.Default;

    /// <summary>Level of the wire towards the computer; true is idle.</summary>
    public bool Rxd { get; private set; } = true;

    public bool IsSending => _frame is not null;

    public event Action<SerialByte>? Received;

    public bool TrySend(byte value)
    {
        if (_frame is not null) return false;
        _frame = SerialFrameCodec.Encode(value, Settings);
        _sendTime = 0;
        Rxd = _frame[0];
        return true;
    }

    public void Advance(long cycles, bool txd)
    {
        AdvanceSend(cycles);
        AdvanceReceive(cycles, txd);
    }

    public void Reset()
    {
        _frame = null;
        _receiving = false;
        _previousTxd = true;
        Rxd = true;
    }

    private void AdvanceSend(long cycles)
    {
        if (_frame is null) return;
        _sendTime += cycles * Settings.Baud;
        var index = _sendTime / _clockHz;
        if (index >= _frame.Length)
        {
            _frame = null;
            Rxd = true;
            return;
        }

        Rxd = _frame[index];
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
        }

        _receiveTime += cycles * 2L * Settings.Baud;
        var parityBits = Settings.Parity == SerialParity.None ? 0 : 1;
        var stopIndex = 1 + Settings.DataBits + parityBits;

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
                var data = _receiveShift & SerialFrameCodec.Mask(Settings);
                var parityError = parityBits == 1
                    && ((_receiveShift >> Settings.DataBits & 1) != 0) != SerialFrameCodec.ParityBit(data, Settings.Parity);
                Received?.Invoke(new SerialByte((byte)data, !txd, parityError));
                return;
            }

            _receiveBit++;
        }
    }
}
