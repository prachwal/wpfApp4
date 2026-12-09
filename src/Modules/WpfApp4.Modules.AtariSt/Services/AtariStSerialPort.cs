using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Services;

namespace WpfApp4.Modules.AtariSt.Services;

internal sealed class AtariStSerialPort : ISerialMachinePort, IDisposable
{
    private const int ReceiveQueueCapacity = 256;
    private const byte LineMask = 0x46; // GPIP1 DCD, GPIP2 CTS, GPIP6 RI; active low on the ST connector.
    private readonly Queue<PendingByte> _receiveQueue = new();
    private Mfp68901? _mfp;
    private Func<byte>? _readPsgPortA;
    private int _receiveClocksRemaining;
    private bool _clockSubscribed;

    public SerialLineSettings FarSettings { get; set; } = SerialLineSettings.Default;
    public bool HonorRts { get; set; }
    public bool WirePlug { get; set; }
    public SerialControlLines ComputerLines
    {
        get
        {
            byte port = _readPsgPortA?.Invoke() ?? 0xFF;
            return new SerialControlLines((port & 0x10) == 0, (port & 0x08) == 0);
        }
    }

    public event Action<SerialByte>? FarReceived;

    public void Bind(Mfp68901 mfp, Func<byte> readPsgPortA)
    {
        ArgumentNullException.ThrowIfNull(mfp);
        ArgumentNullException.ThrowIfNull(readPsgPortA);
        if (ReferenceEquals(_mfp, mfp)) { _readPsgPortA = readPsgPortA; return; }
        Unbind();
        _mfp = mfp;
        _readPsgPortA = readPsgPortA;
        _mfp.Transmitted += OnTransmitted;
    }

    public bool TrySendToComputer(byte value)
    {
        if (_mfp is null || _receiveQueue.Count >= ReceiveQueueCapacity
            || (HonorRts && !ComputerLines.Rts)) return false;
        Enqueue(value, FarSettings);
        return true;
    }

    public void DiscardPending()
    {
        _receiveQueue.Clear();
        _receiveClocksRemaining = 0;
    }

    public void SetDeviceLines(SerialDeviceLines? lines)
    {
        if (_mfp is null) return;
        SerialDeviceLines value = lines ?? default;
        byte gpip = _mfp.GpipInput;
        byte inactiveHigh = (byte)(((value.Dcd ? 0 : 1) << 1) | ((value.Cts ? 0 : 1) << 2) | ((value.Ri ? 0 : 1) << 6));
        _mfp.GpipInput = (byte)((gpip & ~LineMask) | inactiveHigh);
    }

    public void Dispose() => Unbind();

    private void OnSerialClock()
    {
        if (_mfp is null || _receiveQueue.Count == 0) return;
        if (_receiveClocksRemaining == 0)
        {
            PendingByte pending = _receiveQueue.Peek();
            SerialByte decoded = SerialFrameCodec.Transfer(pending.Value, pending.Settings, _mfp.ReceiveSettings);
            int frameBits = 1 + _mfp.ReceiveSettings.DataBits + (_mfp.ReceiveSettings.Parity == SerialParity.None ? 0 : 1) + _mfp.ReceiveSettings.StopBits;
            _receiveClocksRemaining = Math.Max(1, (int)Math.Ceiling(frameBits * (double)_mfp.ReceiveSettings.Baud / pending.Settings.Baud));
            _receiveQueue.Dequeue();
            _receiveQueue.Enqueue(new PendingByte(decoded.Value, pending.Settings, decoded.FramingError, decoded.ParityError, _receiveClocksRemaining));
        }
        PendingByte current = _receiveQueue.Dequeue();
        _receiveClocksRemaining = current.ClocksRemaining - 1;
        if (_receiveClocksRemaining <= 0)
        {
            _mfp.Receive(current.Value, current.FramingError, current.ParityError);
            _receiveClocksRemaining = 0;
            if (_receiveQueue.Count == 0) UnsubscribeClock();
        }
        else _receiveQueue.Enqueue(current with { ClocksRemaining = _receiveClocksRemaining });
    }

    private void OnTransmitted(byte value)
    {
        if (_mfp is null) return;
        if (WirePlug)
        {
            Enqueue(value, _mfp.TransmitSettings);
            return;
        }
        FarReceived?.Invoke(SerialFrameCodec.Transfer(value, _mfp.TransmitSettings, FarSettings));
    }

    private void Enqueue(byte value, SerialLineSettings settings)
    {
        if (_mfp is null || _receiveQueue.Count >= ReceiveQueueCapacity) return;
        _receiveQueue.Enqueue(new PendingByte(value, settings));
        if (!_clockSubscribed)
        {
            _mfp.SerialClock += OnSerialClock;
            _clockSubscribed = true;
        }
    }

    public void Unbind()
    {
        if (_mfp is not null)
        {
            UnsubscribeClock();
            _mfp.Transmitted -= OnTransmitted;
        }
        _mfp = null;
        _readPsgPortA = null;
        DiscardPending();
    }

    private void UnsubscribeClock()
    {
        if (_clockSubscribed && _mfp is not null) _mfp.SerialClock -= OnSerialClock;
        _clockSubscribed = false;
    }

    private readonly record struct PendingByte(byte Value, SerialLineSettings Settings, bool FramingError = false,
        bool ParityError = false, int ClocksRemaining = 0);
}
