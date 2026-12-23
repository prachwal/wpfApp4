using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Z80Sio;

/// <summary>Snapshot of Z80 SIO internal registers and receive FIFOs for save-state persistence.</summary>
public sealed record Z80SioStateSnapshot(
    byte[] WriteRegistersCh0,
    byte[] WriteRegistersCh1,
    byte[] ReceiveCh0,
    byte[] ReceiveCh1,
    byte[] RegisterPointers,
    bool[] ReceiveInterruptPending,
    bool[] ReceiveInterruptArmed,
    bool[] FirstReceiveInterruptPending,
    bool[] ReceiveOverrun,
    bool[] ReceiveSpecialPending,
    bool[] TransmitInterruptPending,
    byte[] TransmitBuffers,
    bool[] TransmitPending);

/// <summary>Dual-channel Zilog Z80 Serial I/O (SIO) controller used for Kaypro keyboard/bell and RS-232.</summary>
public sealed class Z80Sio : IPortMapped
{
    /// <summary>Z80 SIO manual: three receive buffer registers in a FIFO; the fourth character overruns.</summary>
    public const int ReceiveFifoDepth = 3;

    private readonly byte[][] _writeRegisters = [new byte[8], new byte[8]];
    private readonly Queue<byte>[] _receive = [new(), new()];
    private readonly byte[] _registerPointers = new byte[2];
    private readonly bool[] _receiveInterruptPending = new bool[2];
    private readonly bool[] _receiveInterruptArmed = [true, true];
    private readonly bool[] _firstReceiveInterruptPending = new bool[2];
    private readonly bool[] _receiveOverrun = new bool[2];
    private readonly bool[] _receiveSpecialPending = new bool[2];
    private readonly bool[] _transmitInterruptPending = new bool[2];
    private readonly byte[] _transmitBuffers = new byte[2];
    private readonly bool[] _transmitPending = new bool[2];

    public string Name => "Z80 SIO";

    public event Action<byte>? TransmitA;

    public event Action<byte>? TransmitB;

    public bool InterruptRequested =>
        _receiveInterruptPending[0] || _receiveInterruptPending[1]
        || _transmitInterruptPending[0] || _transmitInterruptPending[1];

    public byte In(ushort port) => port switch
    {
        0 or 1 => ReadData(port),
        2 or 3 => ReadControl(port - 2),
        _ => 0xFF
    };

    public void Out(ushort port, byte value)
    {
        switch (port)
        {
            case 0:
                WriteData(0, value);
                break;
            case 1:
                WriteData(1, value);
                break;
            case 2:
                WriteControl(0, value);
                break;
            case 3:
                WriteControl(1, value);
                break;
        }
    }

    public bool TryReceive(byte value) => TryReceive(1, value);

    /// <summary>Whether a host sender can wait for space without causing a hardware overrun.</summary>
    public bool CanReceive(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)channel, 1u);
        return _receive[channel].Count < ReceiveFifoDepth;
    }

    public bool TryReceive(int channel, byte value)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)channel, 1u);

        if (_receive[channel].Count >= ReceiveFifoDepth)
        {
            _receiveOverrun[channel] = true;
            _receiveSpecialPending[channel] = true;
            UpdateReceiveInterrupt(channel);
            return false;
        }

        _receive[channel].Enqueue(value);
        int mode = _writeRegisters[channel][1] & 0x18;
        if (mode == 0x08 && _receiveInterruptArmed[channel])
        {
            _firstReceiveInterruptPending[channel] = true;
            _receiveInterruptArmed[channel] = false;
            UpdateReceiveInterrupt(channel);
        }
        else if (mode == 0x10)
        {
            _receiveInterruptPending[channel] = true;
        }

        return true;
    }

    public void Reset()
    {
        foreach (byte[] registers in _writeRegisters)
        {
            Array.Clear(registers);
        }

        foreach (Queue<byte> queue in _receive)
        {
            queue.Clear();
        }

        Array.Clear(_registerPointers);
        Array.Clear(_receiveInterruptPending);
        Array.Clear(_firstReceiveInterruptPending);
        Array.Clear(_receiveOverrun);
        Array.Clear(_receiveSpecialPending);
        Array.Clear(_transmitInterruptPending);
        Array.Fill(_receiveInterruptArmed, true);
        Array.Clear(_transmitBuffers);
        Array.Clear(_transmitPending);
    }

    public void Advance(long cycles)
    {
    }

    public Z80SioStateSnapshot CaptureState() => new(
        (byte[])_writeRegisters[0].Clone(),
        (byte[])_writeRegisters[1].Clone(),
        [.. _receive[0]],
        [.. _receive[1]],
        (byte[])_registerPointers.Clone(),
        (bool[])_receiveInterruptPending.Clone(),
        (bool[])_receiveInterruptArmed.Clone(),
        (bool[])_firstReceiveInterruptPending.Clone(),
        (bool[])_receiveOverrun.Clone(),
        (bool[])_receiveSpecialPending.Clone(),
        (bool[])_transmitInterruptPending.Clone(),
        (byte[])_transmitBuffers.Clone(),
        (bool[])_transmitPending.Clone());

    public void RestoreState(Z80SioStateSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        Array.Copy(snapshot.WriteRegistersCh0, _writeRegisters[0], Math.Min(8, snapshot.WriteRegistersCh0.Length));
        Array.Copy(snapshot.WriteRegistersCh1, _writeRegisters[1], Math.Min(8, snapshot.WriteRegistersCh1.Length));

        _receive[0].Clear();
        foreach (byte b in snapshot.ReceiveCh0)
        {
            _receive[0].Enqueue(b);
        }

        _receive[1].Clear();
        foreach (byte b in snapshot.ReceiveCh1)
        {
            _receive[1].Enqueue(b);
        }

        for (int i = 0; i < 2; i++)
        {
            _registerPointers[i] = snapshot.RegisterPointers[i];
            _receiveInterruptPending[i] = snapshot.ReceiveInterruptPending[i];
            _receiveInterruptArmed[i] = snapshot.ReceiveInterruptArmed[i];
            _firstReceiveInterruptPending[i] = snapshot.FirstReceiveInterruptPending[i];
            _receiveOverrun[i] = snapshot.ReceiveOverrun[i];
            _receiveSpecialPending[i] = snapshot.ReceiveSpecialPending[i];
            _transmitInterruptPending[i] = snapshot.TransmitInterruptPending[i];
            _transmitBuffers[i] = snapshot.TransmitBuffers[i];
            _transmitPending[i] = snapshot.TransmitPending[i];
        }
    }

    private byte ReadData(int channel)
    {
        if (_receive[channel].Count == 0)
        {
            return 0;
        }

        byte value = _receive[channel].Dequeue();
        int mode = _writeRegisters[channel][1] & 0x18;
        if (mode == 0x08)
        {
            _firstReceiveInterruptPending[channel] = false;
        }

        UpdateReceiveInterrupt(channel);
        return value;
    }

    private void WriteData(int channel, byte value)
    {
        if (_transmitPending[channel])
        {
            return;
        }

        _transmitInterruptPending[channel] = false;
        _transmitBuffers[channel] = value;
        _transmitPending[channel] = true;
        FlushTransmit(channel);
    }

    private void WriteControl(int channel, byte value)
    {
        byte register = _registerPointers[channel];
        if (register > 0)
        {
            if (register == 2)
            {
                _writeRegisters[channel][register] = value;
            }
            else if (register <= 5)
            {
                int previousReceiveMode = _writeRegisters[channel][1] & 0x18;
                _writeRegisters[channel][register] = value;
                if (register == 1)
                {
                    int receiveMode = value & 0x18;
                    if (receiveMode == 0x08 && previousReceiveMode != receiveMode)
                    {
                        _receiveInterruptArmed[channel] = true;
                        _firstReceiveInterruptPending[channel] = false;
                    }

                    UpdateReceiveInterrupt(channel);
                }

                if (register == 5)
                {
                    FlushTransmit(channel);
                }
            }

            _registerPointers[channel] = 0;
            return;
        }

        byte selectedRegister = (byte)(value & 0x07);
        switch (value & 0x38)
        {
            case 0x20:
                _receiveInterruptArmed[channel] = true;
                if ((_writeRegisters[channel][1] & 0x18) == 0x08)
                {
                    UpdateReceiveInterrupt(channel);
                }

                break;
            case 0x08:
            case 0x10:
            case 0x18:
            case 0x28:
                _transmitInterruptPending[channel] = false;
                break;
            case 0x30:
                _receiveOverrun[channel] = false;
                _receiveSpecialPending[channel] = false;
                UpdateReceiveInterrupt(channel);
                break;
            case 0x38:
                break;
            default:
                _writeRegisters[channel][0] = value;
                break;
        }

        if (selectedRegister != 0)
        {
            _registerPointers[channel] = selectedRegister;
        }
    }

    private byte ReadControl(int channel)
    {
        byte register = _registerPointers[channel];
        _registerPointers[channel] = 0;
        return register switch
        {
            0 => (byte)((_receive[channel].Count > 0 ? 0x01 : 0)
                | (_receiveInterruptPending[channel] ? 0x02 : 0)
                | (IsTransmitBufferEmpty(channel) ? 0x04 : 0)),
            1 => (byte)((IsTransmitBufferEmpty(channel) ? 0x01 : 0) | (_receiveOverrun[channel] ? 0x20 : 0)),
            2 => ReadVector(),
            _ => 0
        };
    }

    /// <summary>
    /// RR2 of channel B: WR2 with, when WR1 (B) bit 2 "status affects vector" is set, bits 3..1 replaced by the highest-priority pending condition
    /// (Z80 SIO manual: B Tx empty 000, B Rx 010, B special 011, A Tx 100, A Rx 110, A special 111; 011 when nothing is pending).
    /// </summary>
    public byte ReadVector()
    {
        byte vector = _writeRegisters[1][2];
        if ((_writeRegisters[1][1] & 0x04) == 0)
        {
            return vector;
        }

        int code = _receiveSpecialPending[0] ? 7
            : _receiveInterruptPending[0] ? 6
            : _transmitInterruptPending[0] ? 4
            : _receiveSpecialPending[1] ? 3
            : _receiveInterruptPending[1] ? 2
            : _transmitInterruptPending[1] ? 0
            : 3;
        return (byte)((vector & 0xF1) | (code << 1));
    }

    private bool IsTransmitBufferEmpty(int channel) => !_transmitPending[channel];

    private void UpdateReceiveInterrupt(int channel)
    {
        int mode = _writeRegisters[channel][1] & 0x18;
        if (mode == 0)
        {
            _receiveInterruptPending[channel] = false;
            _firstReceiveInterruptPending[channel] = false;
            _receiveInterruptArmed[channel] = true;
        }
        else if (mode == 0x08)
        {
            if (_receive[channel].Count > 0 && _receiveInterruptArmed[channel])
            {
                _firstReceiveInterruptPending[channel] = true;
                _receiveInterruptArmed[channel] = false;
            }

            _receiveInterruptPending[channel] = _firstReceiveInterruptPending[channel] || _receiveSpecialPending[channel];
        }
        else if (mode == 0x10)
        {
            _receiveInterruptPending[channel] = _receive[channel].Count > 0 || _receiveSpecialPending[channel];
        }
        else
        {
            _receiveInterruptPending[channel] = _receiveSpecialPending[channel];
        }
    }

    private void FlushTransmit(int channel)
    {
        if (!_transmitPending[channel] || (_writeRegisters[channel][5] & 0x08) == 0)
        {
            return;
        }

        byte value = _transmitBuffers[channel];
        _transmitPending[channel] = false;
        if ((_writeRegisters[channel][1] & 0x02) != 0)
        {
            _transmitInterruptPending[channel] = true;
        }

        if (channel == 0)
        {
            TransmitA?.Invoke(value);
        }
        else
        {
            TransmitB?.Invoke(value);
        }
    }
}
