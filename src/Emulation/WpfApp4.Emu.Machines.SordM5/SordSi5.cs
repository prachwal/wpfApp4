namespace WpfApp4.Emu.Machines.SordM5;

public sealed record SordSi5State(byte Mode, byte Command, int ControlStage, byte Status,
    byte? Receive, byte? Transmit, byte[] Incoming, long ReceiveTicks, long TransmitTicks, byte? Shift = null);

/// <summary>Byte-level asynchronous 8251 interface, clocked by M5 CTC channel 2.</summary>
public sealed class SordSi5
{
    private readonly Queue<byte> _incoming = new();
    private byte _mode;
    private byte _command;
    private int _controlStage;
    private byte _status = 5;
    private byte? _receive;
    private byte? _transmit;
    private byte? _shift;
    private long _receiveTicks;
    private long _transmitTicks;

    public event Action<byte>? Transmitted;
    public bool ReceiveReady => _receive.HasValue;

    public bool TryReceive(byte value)
    {
        if (_incoming.Count >= 256) return false;
        _incoming.Enqueue(value);
        return true;
    }

    public void Reset()
    {
        _incoming.Clear();
        ResetControl();
    }

    private void ResetControl()
    {
        _mode = _command = 0;
        _controlStage = 0;
        _status = 5;
        _receive = _transmit = _shift = null;
        _receiveTicks = _transmitTicks = 0;
    }

    public byte ReadData()
    {
        byte value = _receive ?? 0;
        _receive = null;
        _status &= 0xfd;
        return value;
    }

    public byte ReadStatus() => (byte)(_status | 0x80);

    public void WriteData(byte value)
    {
        if (_transmit.HasValue) return;
        _transmit = value;
        _status &= 0xfe; // TxRDY reports the holding register, even when Tx is disabled.
        if ((_command & 1) != 0) _status &= 0xfb;
    }

    public void WriteControl(byte value)
    {
        if (_controlStage == 0)
        {
            _mode = value;
            _controlStage = (value & 3) != 0 ? 3 : (value & 0x80) != 0 ? 2 : 1;
            return;
        }
        if (_controlStage < 3)
        {
            _controlStage++;
            return;
        }
        if ((value & 0x40) != 0)
        {
            ResetControl();
            return;
        }
        _command = value;
        if ((value & 1) == 0) _status |= 4;
        else if (_transmit.HasValue || _shift.HasValue) _status &= 0xfb;
        if ((value & 0x10) != 0) _status &= 0xc7;
        if ((value & 4) == 0)
        {
            _receive = null;
            _status &= 0xfd;
            _receiveTicks = 0;
        }
    }

    private int FrameTicks()
    {
        int divisor = (_mode & 3) switch { 2 => 16, 3 => 64, _ => 1 };
        int bits = 1 + 5 + ((_mode >> 2) & 3) + ((_mode & 0x10) != 0 ? 1 : 0);
        int stopHalfBits = ((_mode >> 6) & 3) switch { 2 => 3, 3 => 4, _ => 2 };
        return ((2 * bits + stopHalfBits) * divisor + 1) / 2;
    }

    // perf-reviewed 2026-12-20: SI-5 1M transfers, Release best of five 167.1 -> 169.7 ms, 40 -> 40 B.
    internal void Advance(long pulses)
    {
        if ((_command & 1) != 0)
        {
            long remaining = pulses;
            while (remaining > 0)
            {
                if (_shift is null)
                {
                    if (_transmit is not { } next) break;
                    _shift = next;
                    _transmit = null;
                    _transmitTicks = FrameTicks();
                    _status = (byte)((_status | 1) & 0xfb);
                }
                if (remaining < _transmitTicks)
                {
                    _transmitTicks -= remaining;
                    break;
                }
                remaining -= _transmitTicks;
                byte tx = _shift.Value;
                _shift = null;
                _transmitTicks = 0;
                if (!_transmit.HasValue) _status |= 4;
                Transmitted?.Invoke(tx);
            }
        }
        if ((_command & 4) == 0 || _incoming.Count == 0) return;

        if (_receiveTicks == 0) _receiveTicks = FrameTicks();
        _receiveTicks -= pulses;
        while (_receiveTicks <= 0 && _incoming.TryDequeue(out byte value))
        {
            if (_receive.HasValue) _status |= 0x10;
            _receive = value;
            _status |= 2;
            _receiveTicks += FrameTicks();
        }
        if (_incoming.Count == 0) _receiveTicks = 0;
    }

    internal SordSi5State Capture() =>
        new(_mode, _command, _controlStage, _status, _receive, _transmit, [.. _incoming], _receiveTicks, _transmitTicks, _shift);

    internal void Restore(SordSi5State state)
    {
        _mode = state.Mode;
        _command = state.Command;
        _controlStage = state.ControlStage;
        _status = state.Status;
        _receive = state.Receive;
        _transmit = state.Transmit;
        _shift = state.Shift;
        // Older snapshots stored the in-flight character in Transmit.
        if (_shift is null && state.TransmitTicks > 0)
        {
            _shift = _transmit;
            _transmit = null;
            _status |= 1;
        }
        _incoming.Clear();
        foreach (byte value in state.Incoming) _incoming.Enqueue(value);
        _receiveTicks = state.ReceiveTicks;
        _transmitTicks = state.TransmitTicks;
    }
}
