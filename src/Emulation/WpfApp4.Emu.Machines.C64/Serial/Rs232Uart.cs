using System.Collections.Concurrent;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Serial;

/// <summary>Bitowy model UART RS-232 podłączony do portu użytkownika Commodore.</summary>
public sealed class Rs232Uart : IDisposable
{
    private readonly IUserPort _port;
    private int _cyclesPerBit;
    private readonly ConcurrentQueue<byte> _receiveQueue = new();
    private byte _portBInput = 0xFF;
    private byte _transmitValue;
    private int _transmitBit = -1;
    private bool _checkingTransmitStart;
    private long _transmitCyclesUntilSample;
    private bool _receiveActive;
    private int _receiveBit = -1;
    private long _receiveCyclesUntilBitEnd;
    private long _flagPulseRemaining;
    private bool _disposed;

    public Rs232Uart(IUserPort port, int cyclesPerBit)
    {
        ArgumentNullException.ThrowIfNull(port);
        ArgumentOutOfRangeException.ThrowIfLessThan(cyclesPerBit, 2);
        _port = port;
        _cyclesPerBit = cyclesPerBit;
        _port.Pa2PinChanged += OnTransmitPinChanged;
    }

    /// <summary>Kompletny bajt odebrany z linii TX portu użytkownika.</summary>
    public event Action<byte>? ByteReceived;

    /// <summary>Liczba cykli zegara maszyny przypadająca na komórkę bitu.</summary>
    public int CyclesPerBit
    {
        get => _cyclesPerBit;
        set => _cyclesPerBit = ValidateCyclesPerBit(value);
    }

    /// <summary>Dodaje bajt do nadania do maszyny przez PB0 i FLAG2.</summary>
    public void QueueReceive(byte value) => _receiveQueue.Enqueue(value);

    /// <summary>Przesuwa dekoder i nadajnik o podaną liczbę cykli maszyny.</summary>
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        AdvanceTransmit(cycles);
        AdvanceReceive(cycles);
    }

    public void Reset()
    {
        _transmitValue = 0;
        _transmitBit = -1;
        _checkingTransmitStart = false;
        _transmitCyclesUntilSample = 0;
        _receiveActive = false;
        _receiveBit = -1;
        _receiveQueueByte = 0;
        _receiveCyclesUntilBitEnd = 0;
        _flagPulseRemaining = 0;
        while (_receiveQueue.TryDequeue(out _)) { }
        SetReceiveData(true);
        _port.SetFlag2Input(true);
    }

    public void Dispose()
    {
        if (_disposed) return;
        Reset();
        _port.Pa2PinChanged -= OnTransmitPinChanged;
        _disposed = true;
    }

    private void OnTransmitPinChanged(bool high)
    {
        if (!high && _transmitBit < 0)
        {
            _transmitValue = 0;
            _transmitBit = 0;
            _checkingTransmitStart = true;
            _transmitCyclesUntilSample = _cyclesPerBit / 2;
        }
    }

    private void AdvanceTransmit(long cycles)
    {
        while (_transmitBit >= 0 && cycles > 0)
        {
            var elapsed = Math.Min(cycles, _transmitCyclesUntilSample);
            cycles -= elapsed;
            _transmitCyclesUntilSample -= elapsed;
            if (_transmitCyclesUntilSample > 0) return;

            if (_checkingTransmitStart)
            {
                if (_port.Pa2PinHigh)
                {
                    _transmitBit = -1;
                    return;
                }
                _checkingTransmitStart = false;
                _transmitCyclesUntilSample = _cyclesPerBit;
                continue;
            }

            if (_transmitBit < 8)
            {
                if (_port.Pa2PinHigh) _transmitValue |= (byte)(1 << _transmitBit);
                _transmitBit++;
                _transmitCyclesUntilSample = _cyclesPerBit;
                continue;
            }

            if (_port.Pa2PinHigh) ByteReceived?.Invoke(_transmitValue);
            _transmitBit = -1;
        }
    }

    private void AdvanceReceive(long cycles)
    {
        StartReceiveIfQueued();

        while (cycles > 0 && _receiveActive)
        {
            var untilNextEvent = _flagPulseRemaining > 0
                ? Math.Min(_receiveCyclesUntilBitEnd, _flagPulseRemaining)
                : _receiveCyclesUntilBitEnd;
            var elapsed = Math.Min(cycles, untilNextEvent);
            cycles -= elapsed;
            _receiveCyclesUntilBitEnd -= elapsed;
            if (_flagPulseRemaining > 0)
            {
                _flagPulseRemaining -= elapsed;
                if (_flagPulseRemaining == 0) _port.SetFlag2Input(true);
            }
            if (_receiveCyclesUntilBitEnd > 0) continue;

            _receiveBit++;
            if (_receiveBit < 8)
            {
                SetReceiveData((_receiveQueueByte >> _receiveBit & 1) != 0);
                _receiveCyclesUntilBitEnd = _cyclesPerBit;
                continue;
            }

            if (_receiveBit == 8)
            {
                SetReceiveData(true);
                _receiveCyclesUntilBitEnd = _cyclesPerBit;
                continue;
            }

            _receiveActive = false;
            StartReceiveIfQueued();
        }
    }

    private byte _receiveQueueByte;

    private void StartReceiveIfQueued()
    {
        if (_receiveActive || !_receiveQueue.TryDequeue(out _receiveQueueByte)) return;
        _receiveBit = -1;
        _receiveActive = true;
        _receiveCyclesUntilBitEnd = _cyclesPerBit;
        _flagPulseRemaining = 1;
        SetReceiveData(false);
        _port.SetFlag2Input(false);
    }

    private void SetReceiveData(bool high)
    {
        _portBInput = high ? (byte)(_portBInput | 0x01) : (byte)(_portBInput & 0xFE);
        _port.SetPortBInput(_portBInput);
    }

    private static int ValidateCyclesPerBit(int cyclesPerBit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(cyclesPerBit, 2);
        return cyclesPerBit;
    }
}
