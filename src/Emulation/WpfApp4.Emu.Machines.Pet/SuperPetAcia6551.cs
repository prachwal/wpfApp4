using WpfApp4.Emu.Machines.Serial;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Pet;

public sealed class SuperPetAcia6551 : IDevice
{
    private static readonly int[] BaudRates = [0, 50, 75, 110, 135, 150, 300, 600, 1200, 1800, 2400, 3600, 4800, 7200, 9600, 19200];
    private readonly SerialHostEndpoint _endpoint;
    private readonly int _clockHz;
    private byte _data, _command, _control, _receiveData;
    private bool _receiveFull, _transmitEmpty = true, _irq, _overrun, _parityError, _framingError, _dcdHigh = true, _dsrHigh = true;
    private long _transmitCycles, _receiveCycles;
    private byte _transmitData;
    private bool _receiving;

    public SuperPetAcia6551(SerialHostEndpoint endpoint, int clockHz)
    {
        _endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        _clockHz = clockHz;
    }

    public string Name => "SuperPET 6551 ACIA";
    public bool Irq => _irq;
    public bool Dtr => (_command & 1) != 0;
    public bool DcdHigh => _dcdHigh;
    public bool DsrHigh => _dsrHigh;

    public byte Peek(uint register) => (register & 3) switch
    {
        0 => _receiveData,
        1 => Status,
        2 => _command,
        _ => _control
    };

    public byte Read(uint register) => (register & 3) switch
    {
        0 => ReadData(),
        1 => ReadStatus(),
        2 => _command,
        _ => _control
    };

    public void Write(uint register, byte value)
    {
        switch (register & 3)
        {
            case 0:
                _transmitEmpty = false;
                _transmitData = value;
                _transmitCycles = FrameCycles();
                if ((_command & 0x10) != 0 && (_command & 0x0C) == 0) ReceiveByte(value);
                break;
            case 1:
                // Reset programowy (zapis rejestru statusu) wg karty katalogowej R6551: zeruje bity 0-4 rejestru
                // komend i flagę przepełnienia; rejestr sterujący (prędkość, format) zostaje.
                _command &= 0xE0;
                _overrun = _irq = false;
                break;
            case 2:
                _command = value;
                break;
            case 3:
                _control = value;
                break;
        }
    }

    public void SetModemLines(bool dcdHigh, bool dsrHigh)
    {
        if ((_dcdHigh != dcdHigh || _dsrHigh != dsrHigh) && Dtr) _irq = true;
        _dcdHigh = dcdHigh;
        _dsrHigh = dsrHigh;
    }

    public SuperPetAciaState CaptureState() => new(_data, _command, _control, _receiveData, _transmitData, _receiveFull,
        _transmitEmpty, _irq, _overrun, _parityError, _framingError, _dcdHigh, _dsrHigh, _receiving, _transmitCycles, _receiveCycles);

    public void RestoreState(SuperPetAciaState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        (_data, _command, _control, _receiveData, _transmitData) = (state.Data, state.Command, state.Control, state.ReceiveData, state.TransmitData);
        (_receiveFull, _transmitEmpty, _irq, _overrun) = (state.ReceiveFull, state.TransmitEmpty, state.Irq, state.Overrun);
        (_parityError, _framingError, _dcdHigh, _dsrHigh, _receiving) = (state.ParityError, state.FramingError, state.DcdHigh, state.DsrHigh, state.Receiving);
        (_transmitCycles, _receiveCycles) = (state.TransmitCycles, state.ReceiveCycles);
    }

    public void Reset()
    {
        _data = _command = _control = _receiveData = 0;
        _receiveFull = _overrun = _parityError = _framingError = _irq = false;
        _transmitEmpty = true;
        _transmitCycles = _receiveCycles = 0;
        _receiving = false;
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (_transmitCycles > 0)
        {
            _transmitCycles -= cycles;
            if (_transmitCycles <= 0)
            {
                if ((_command & 0x10) == 0) _endpoint.SendOutput(_transmitData);
                _transmitEmpty = true;
                if ((_command & 0x0C) == 0x04) _irq = true;
            }
        }
        if (_receiving)
        {
            _receiveCycles -= cycles;
            if (_receiveCycles <= 0)
            {
                ReceiveByte(_data);
                _receiving = false;
            }
        }
        if (!_receiving && !_receiveFull && (_command & 1) != 0 && _endpoint.TryReadInput(out _data))
        {
            _receiving = true;
            _receiveCycles = FrameCycles();
        }
    }

    public void ReceiveByte(byte value, bool parityError = false, bool framingError = false)
    {
        if ((_command & 1) == 0) return;
        if (_receiveFull) _overrun = true;
        else
        {
            _receiveData = value;
            _receiveFull = true;
            _parityError = parityError;
            _framingError = framingError;
        }
        _irq = ReceiverIrqEnabled || _irq;
    }

    private bool ReceiverIrqEnabled => (_command & 0x03) == 0x01;

    private byte ReadData()
    {
        var value = _receiveData;
        _receiveFull = false;
        _overrun = false;
        _parityError = false;
        _framingError = false;
        if (!ReceiverIrqEnabled && (_command & 0x0C) != 0x04) _irq = false;
        return value;
    }

    private byte ReadStatus()
    {
        var value = Status;
        _irq = false;
        return value;
    }

    private byte Status => (byte)((_irq ? 0x80 : 0) | (_dsrHigh ? 0x40 : 0) | (_dcdHigh ? 0x20 : 0)
        | (_transmitEmpty ? 0x10 : 0) | (_receiveFull ? 0x08 : 0) | (_overrun ? 0x04 : 0)
        | (_framingError ? 0x02 : 0) | (_parityError ? 0x01 : 0));

    private long FrameCycles()
    {
        var baud = BaudRates[_control & 15];
        if (baud == 0) return 0;
        var dataBits = 8 - ((_control >> 5) & 3);
        var stopBits = (_control & 0x80) != 0 ? 2 : 1;
        return (long)Math.Ceiling((double)_clockHz / baud * (1 + dataBits + stopBits));
    }
}

public sealed record SuperPetAciaState(
    byte Data, byte Command, byte Control, byte ReceiveData, byte TransmitData, bool ReceiveFull, bool TransmitEmpty, bool Irq,
    bool Overrun, bool ParityError, bool FramingError, bool DcdHigh, bool DsrHigh, bool Receiving, long TransmitCycles, long ReceiveCycles);
