using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Machines.BbcMicro;

public readonly record struct BbcAdlcRxByte(byte Data, bool Last, bool First, bool Error);
public readonly record struct BbcAdlcTxByte(byte Data, bool Last);
public sealed record BbcMc6854State(BbcAdlcRxByte[] Rx, BbcAdlcTxByte[] Tx, int[] Bits, byte[] Tail,
    byte Cr1, byte Cr2, byte Cr3, byte Cr4, byte Sr1, byte Sr2, int Window, int WindowBits,
    int Ones, int RxBits, int RxByte, int TxOnes, ushort RxCrc, ushort TxCrc,
    bool Receiving, bool RxFirst, bool Transmitting, bool Clock);

// MC6854 register and HDLC bit interface. Register meanings follow MAME mc6854.cpp.
public sealed class BbcMc6854
{
    private readonly Queue<BbcAdlcRxByte> _rx = new(3);
    private readonly Queue<BbcAdlcTxByte> _tx = new(3);
    private readonly Queue<int> _bits = new();
    private readonly Queue<byte> _tail = new(3);
    private byte _cr1 = 0xc0, _cr2, _cr3, _cr4, _sr1, _sr2;
    private int _window, _windowBits, _ones, _rxBits, _rxByte, _txOnes;
    private ushort _rxCrc = 0xffff, _txCrc = 0xffff;
    private bool _receiving, _rxFirst, _transmitting, _clock;

    public bool ClockPresent { [MethodImpl(MethodImplOptions.Synchronized)] get => _clock;
        [MethodImpl(MethodImplOptions.Synchronized)] set => _clock = value; }
    private bool ReceiveReady => _rx.Count >= ((_cr2 & 2) != 0 ? 2 : 1);
    private bool TransmitReady => (_cr2 & 8) != 0 ? (_sr1 & 0x40) != 0
        : _clock && (_cr1 & 0x80) == 0 && _tx.Count < ((_cr2 & 2) != 0 ? 2 : 3);
    public bool Irq { [MethodImpl(MethodImplOptions.Synchronized)] get => ((_cr1 & 2) != 0 && ((ReceiveReady && (_cr1 & 8) == 0)
            || (_sr1 & 4) != 0 || (Status2() & 0x7f) != 0))
        || ((_cr1 & 4) != 0 && ((TransmitReady && (_cr1 & 0x10) == 0) || (_sr1 & 0x30) != 0)); }

    [MethodImpl(MethodImplOptions.Synchronized)]
    public byte Read(int register)
    {
        switch (register & 3)
        {
            case 0:
                byte sr2 = Status2();
                return (byte)((ReceiveReady ? 1 : 0)
                    | ((sr2 & 0x7f) != 0 ? 2 : 0) | (_sr1 & 0x34) | (!_clock ? 0x10 : 0)
                    | (TransmitReady ? 0x40 : 0)
                    | (Irq ? 0x80 : 0));
            case 1: return Status2();
            default:
                if (!_rx.TryDequeue(out var entry)) return 0;
                if (entry.Last) _sr2 |= (byte)(entry.Error ? 0x10 : 2);
                return entry.Data;
        }
    }

    private byte Status2()
    {
        int status = _sr2;
        if (!_clock) status |= 0x20;
        if (_rx.TryPeek(out var entry))
        {
            if (entry.First) status |= 1;
            if (entry.Last) status |= entry.Error ? 0x10 : 2;
        }
        if (_rx.Count >= ((_cr2 & 2) != 0 ? 2 : 1)) status |= 0x80;
        return (byte)status;
    }

    [MethodImpl(MethodImplOptions.Synchronized)]
    public void Write(int register, byte value)
    {
        switch (register & 3)
        {
            case 0:
                _cr1 = value;
                if ((value & 0x60) != 0) ResetReceiver();
                if ((value & 0x40) != 0) _sr1 &= 0xfb;
                if ((value & 0x80) != 0)
                {
                    _tx.Clear(); _bits.Clear(); _transmitting = false; _txCrc = 0xffff; _txOnes = 0;
                    _sr1 &= 0xdf;
                }
                break;
            case 1:
                if ((_cr1 & 1) != 0) _cr3 = value;
                else
                {
                    _cr2 = value;
                    if ((value & 0x20) != 0) { _sr1 &= 0xfb; _sr2 = 0; }
                    if ((value & 0x40) != 0) _sr1 &= 0x8f;
                    if ((value & 0x10) != 0 && _tx.Count > 0) MarkLast();
                }
                break;
            case 2: Enqueue(value, false); break;
            case 3:
                if ((_cr1 & 1) != 0)
                {
                    _cr4 = value;
                    if ((value & 0x20) != 0) { _tx.Clear(); _bits.Clear(); _transmitting = false; }
                }
                else Enqueue(value, true);
                break;
        }
    }

    private void Enqueue(byte value, bool last)
    {
        if ((_cr1 & 0x80) == 0 && _tx.Count < 3) _tx.Enqueue(new(value, last));
    }

    private void MarkLast()
    {
        var entries = _tx.ToArray();
        _tx.Clear();
        for (int i = 0; i < entries.Length; i++) _tx.Enqueue(new(entries[i].Data, i == entries.Length - 1 || entries[i].Last));
    }

    private void ResetReceiver()
    {
        _rx.Clear(); _tail.Clear(); _window = _windowBits = _ones = _rxBits = _rxByte = 0;
        _receiving = false; _rxCrc = 0xffff; _sr2 = 0;
    }

    // One network clock edge. A null result is an idle line.
    [MethodImpl(MethodImplOptions.Synchronized)]
    public int? TransmitBit()
    {
        if (!_clock || (_cr1 & 0x80) != 0) return null;
        if (_bits.Count == 0 && _tx.TryDequeue(out var entry))
        {
            if (!_transmitting)
            {
                QueueFlag(); _transmitting = true; _txCrc = 0xffff; _txOnes = 0;
            }
            QueueByte(entry.Data, true);
            if (entry.Last)
            {
                ushort fcs = (ushort)~_txCrc;
                QueueByte((byte)fcs, false); QueueByte((byte)(fcs >> 8), false);
                QueueFlag(); _transmitting = false;
            }
        }
        else if (_bits.Count == 0 && _transmitting)
        {
            _sr1 |= 0x20; // transmitter underrun aborts the frame
            for (int i = 0; i < 8; i++) _bits.Enqueue(1);
            _transmitting = false;
        }
        if (!_bits.TryDequeue(out int bit)) return null;
        if (_bits.Count == 0 && !_transmitting) _sr1 |= 0x40;
        return bit;
    }

    private void QueueFlag()
    {
        for (int i = 0; i < 8; i++) _bits.Enqueue((0x7e >> i) & 1);
        _txOnes = 0;
    }

    private void QueueByte(byte value, bool crc)
    {
        for (int i = 0; i < 8; i++)
        {
            int bit = (value >> i) & 1;
            if (crc) _txCrc = CrcBit(_txCrc, bit);
            _bits.Enqueue(bit);
            if (bit == 1 && ++_txOnes == 5) { _bits.Enqueue(0); _txOnes = 0; }
            else if (bit == 0) _txOnes = 0;
        }
    }

    [MethodImpl(MethodImplOptions.Synchronized)]
    public void ReceiveBit(int bit)
    {
        if (!_clock || (_cr1 & 0x40) != 0) return;
        _window |= (bit & 1) << _windowBits++;
        if (_windowBits < 8) return;
        if (_window == 0x7e)
        {
            if (_receiving && _tail.Count == 3 && _rxBits == 0)
            {
                bool error = _rxCrc != 0xf0b8;
                PushRx(_tail.Dequeue(), true, error);
            }
            _tail.Clear(); _window = _windowBits = _ones = _rxBits = _rxByte = 0;
            _rxCrc = 0xffff; _receiving = true; _rxFirst = true;
            if ((_cr3 & 0x10) != 0) _sr1 |= 4;
            return;
        }
        int oldest = _window & 1;
        _window >>= 1; _windowBits--;
        if (!_receiving) return;
        if (oldest == 1)
        {
            if (++_ones > 5) { _receiving = false; _sr2 |= 8; return; }
        }
        else
        {
            if (_ones == 5) { _ones = 0; return; }
            _ones = 0;
        }
        _rxCrc = CrcBit(_rxCrc, oldest);
        _rxByte |= oldest << _rxBits++;
        if (_rxBits == 8)
        {
            _tail.Enqueue((byte)_rxByte); _rxBits = _rxByte = 0;
            if (_tail.Count > 3) PushRx(_tail.Dequeue(), false, false);
        }
    }

    private void PushRx(byte value, bool last, bool error)
    {
        if (_rx.Count == 3) { _sr2 |= 0x40; return; }
        _rx.Enqueue(new(value, last, _rxFirst, error)); _rxFirst = false;
    }

    private static ushort CrcBit(ushort crc, int bit) => (ushort)(((crc ^ bit) & 1) != 0 ? (crc >> 1) ^ 0x8408 : crc >> 1);

    [MethodImpl(MethodImplOptions.Synchronized)]
    public void Collision()
    {
        if (_transmitting || _bits.Count != 0)
        {
            _tx.Clear(); _bits.Clear(); _transmitting = false; _sr1 |= 0x10;
        }
    }

    [MethodImpl(MethodImplOptions.Synchronized)]
    public void Reset()
    {
        _cr1 = 0xc0; _cr2 = _cr3 = _cr4 = _sr1 = 0;
        _tx.Clear(); _bits.Clear(); _transmitting = false; _txCrc = 0xffff; _txOnes = 0;
        ResetReceiver();
    }

    [MethodImpl(MethodImplOptions.Synchronized)]
    public BbcMc6854State Capture() => new(_rx.ToArray(), _tx.ToArray(), _bits.ToArray(), _tail.ToArray(),
        _cr1, _cr2, _cr3, _cr4, _sr1, _sr2, _window, _windowBits, _ones, _rxBits, _rxByte,
        _txOnes, _rxCrc, _txCrc, _receiving, _rxFirst, _transmitting, _clock);

    [MethodImpl(MethodImplOptions.Synchronized)]
    public void Restore(BbcMc6854State state)
    {
        if (state.Rx.Length > 3 || state.Tx.Length > 3 || state.Tail.Length > 3 || state.Bits.Length > 64)
            throw new InvalidDataException("Invalid MC6854 state.");
        _rx.Clear(); foreach (var item in state.Rx) _rx.Enqueue(item);
        _tx.Clear(); foreach (var item in state.Tx) _tx.Enqueue(item);
        _bits.Clear(); foreach (int bit in state.Bits) _bits.Enqueue(bit);
        _tail.Clear(); foreach (byte value in state.Tail) _tail.Enqueue(value);
        _cr1 = state.Cr1; _cr2 = state.Cr2; _cr3 = state.Cr3; _cr4 = state.Cr4; _sr1 = state.Sr1; _sr2 = state.Sr2;
        _window = state.Window; _windowBits = state.WindowBits; _ones = state.Ones; _rxBits = state.RxBits;
        _rxByte = state.RxByte; _txOnes = state.TxOnes; _rxCrc = state.RxCrc; _txCrc = state.TxCrc;
        _receiving = state.Receiving; _rxFirst = state.RxFirst; _transmitting = state.Transmitting; _clock = state.Clock;
    }
}
