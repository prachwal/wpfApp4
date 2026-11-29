using WpfApp4.Emu.Machines.Serial;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.C64.Cycle;

namespace WpfApp4.Emu.Machines.Plus4;

/// <summary>Model 6551 ACIA do komunikacji szeregowej Plus/4.</summary>
internal sealed class Plus4Acia6551 : IDevice
{
    private static readonly int[] BaudRates = [0, 50, 75, 110, 135, 150, 300, 600, 1200, 1800, 2400, 3600, 4800, 7200, 9600, 19200];
    private readonly SerialHostEndpoint _endpoint;
    private readonly int _clockHz;
    private byte _data;
    private byte _command;
    private byte _control;
    private bool _receiveFull;
    private bool _transmitEmpty = true;
    private bool _transmitIrqPending;
    private long _transmitIrqCyclesRemaining;
    private bool _transmitActive;
    private byte _transmitByte;
    private long _transmitCyclesRemaining;
    private bool _transmitHoldingFull;
    private byte _transmitHoldingByte;
    private bool _receiveActive;
    private byte _receiveByte;
    private long _receiveCyclesRemaining;
    private bool _overrun;

    public Plus4Acia6551(SerialHostEndpoint endpoint, int clockHz)
    {
        _endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockHz);
        _clockHz = clockHz;
    }

    public string Name => "Plus/4 6551 ACIA";
    public bool Irq => (_receiveFull && (_command & 0x03) == 0x01)
        || (_transmitIrqPending && (_command & 0x0C) == 0x04);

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
                _transmitIrqPending = false;
                if (_transmitEmpty)
                {
                    _transmitHoldingByte = value;
                    _transmitHoldingFull = true;
                    _transmitEmpty = false;
                }
                break;
            case 1:
                Reset();
                break;
            case 2:
                _command = value;
                if (_transmitEmpty && (_command & 0x0C) == 0x04)
                {
                    _transmitIrqPending = true;
                    _transmitIrqCyclesRemaining = GetFrameCycles();
                }
                break;
            case 3:
                _control = value;
                break;
        }
    }

    public void Reset()
    {
        _data = _command = _control = 0;
        _receiveFull = _receiveActive = _transmitActive = _transmitHoldingFull = false;
        _transmitEmpty = true;
        _transmitIrqPending = false;
        _transmitIrqCyclesRemaining = 0;
        _transmitCyclesRemaining = _receiveCyclesRemaining = 0;
        _overrun = false;
        _endpoint.Reset();
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        AdvanceTransmit(cycles);
        AdvanceReceive(cycles);
    }

    private byte ReadData()
    {
        _receiveFull = false;
        _overrun = false;
        return _data;
    }

    private byte ReadStatus()
    {
        var status = (byte)0; // DSR i DCD aktywne: host jest podłączony.
        if (Irq) status |= 0x80;
        if (_transmitEmpty) status |= 0x10;
        if (_receiveFull) status |= 0x08;
        if (_overrun) status |= 0x04;
        _transmitIrqPending = false;
        return status;
    }

    private void AdvanceTransmit(long cycles)
    {
        AdvanceTransmitIrq(cycles);
        while (cycles > 0)
        {
            if (!_transmitActive && !StartTransmit()) return;
            var elapsed = Math.Min(cycles, _transmitCyclesRemaining);
            cycles -= elapsed;
            _transmitCyclesRemaining -= elapsed;
            if (_transmitCyclesRemaining > 0) continue;
            _endpoint.SendOutput(_transmitByte);
            _transmitActive = false;
        }
    }

    private bool StartTransmit()
    {
        if (!_transmitHoldingFull) return false;
        var baud = GetBaudRate();
        if (baud == 0) return false;
        _transmitByte = _transmitHoldingByte;
        _transmitHoldingFull = false;
        _transmitActive = true;
        _transmitEmpty = true;
        _transmitCyclesRemaining = GetFrameCycles();
        if ((_command & 0x0C) == 0x04)
        {
            _transmitIrqPending = true;
            _transmitIrqCyclesRemaining = _transmitCyclesRemaining;
        }
        return true;
    }

    private void AdvanceTransmitIrq(long cycles)
    {
        if ((_command & 0x0C) != 0x04 || !_transmitEmpty) return;
        _transmitIrqCyclesRemaining -= cycles;
        if (_transmitIrqCyclesRemaining > 0) return;
        var frameCycles = GetFrameCycles();
        if (frameCycles == 0) return;
        _transmitIrqPending = true;
        _transmitIrqCyclesRemaining += frameCycles;
    }

    private void AdvanceReceive(long cycles)
    {
        if (_receiveActive)
        {
            _receiveCyclesRemaining -= cycles;
            if (_receiveCyclesRemaining <= 0)
            {
                if (_receiveFull) _overrun = true;
                else
                {
                    _data = _receiveByte;
                    _receiveFull = true;
                }
                _receiveActive = false;
            }
        }

        if (_receiveActive || _receiveFull || (_command & 0x21) != 0x01 || !_endpoint.TryReadInput(out _receiveByte)) return;
        var baud = GetBaudRate();
        if (baud == 0) return;
        _receiveActive = true;
        _receiveCyclesRemaining = (long)Math.Ceiling((double)_clockHz / baud * GetFrameBits());
    }

    private int GetBaudRate() => BaudRates[_control & 0x0F];

    private long GetFrameCycles()
    {
        var baud = GetBaudRate();
        return baud == 0 ? 0 : (long)Math.Ceiling((double)_clockHz / baud * GetFrameBits());
    }

    private int GetFrameBits()
    {
        var dataBits = 8 - ((_control >> 5) & 3);
        var stopBits = (_control & 0x80) != 0 ? 2 : 1;
        return 1 + dataBits + stopBits;
    }
}
