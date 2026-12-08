namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaKeyboardSnapshot(byte[] Queue, bool[] Held, bool Synced, bool PoweringUp, bool Awaiting,
    int Wait, byte Sending, bool CapsLight, bool Overflowed);

/// <summary>
/// A500 keyboard on CIA-A's serial port (Amiga Hardware Reference Manual, appendix G). It sends one raw key code at a
/// time, bit 7 set for key up, rotated left and inverted, and waits for the computer to pulse the serial line. Without
/// that pulse it clocks single 1 bits until it gets one; then it sends the power-up key stream ($FD, keys, $FE) after
/// a reset, or $F9 and the lost code again. Ctrl and both Amiga keys pull reset.
/// </summary>
// ponytail: the real controller keeps 10 keys; the queue is 256 so that pasted text fits. $FC (failed self test) never
// happens and the reset warning ($78) is a feature of other Amigas' keyboards.
public sealed class AmigaKeyboard
{
    public const byte CapsLock = 0x62, Control = 0x63, LeftAmiga = 0x66, RightAmiga = 0x67;
    /// <summary>Key codes that can wait to be sent.</summary>
    public const int Capacity = 256;
    private const byte LostSync = 0xF9, BufferOverflow = 0xFA, PowerUpStart = 0xFD, PowerUpEnd = 0xFE;
    private const int TransmitLines = 8;             // eight bits of about 60 us, in PAL lines
    private const int HandshakeTimeoutLines = 2230;  // 143 ms
    private const int Slots = Capacity + 3;          // room for the protocol's own codes beside a full buffer

    private readonly byte[] _queue = new byte[Slots];
    private readonly bool[] _held = new bool[0x68];
    private int _head, _count, _wait;
    private bool _synced, _poweringUp = true, _awaiting, _capsLight, _overflowed;
    private byte _sending;

    public int Waiting => _count;
    /// <summary>The reset combination was pressed and the machine has not been reset yet.</summary>
    public bool ResetPending { get; private set; }

    public void SetKey(byte code, bool down)
    {
        if (code >= _held.Length || _held[code] == down) return;
        _held[code] = down;
        if (down && _held[Control] && _held[LeftAmiga] && _held[RightAmiga]) { ResetPending = true; return; }
        if (code != CapsLock) { Enqueue((byte)(code | (down ? 0 : 0x80))); return; }
        // Caps Lock reports its light, not the key: down when it goes on, up when it goes off.
        if (!down) return;
        _capsLight = !_capsLight;
        Enqueue((byte)(CapsLock | (_capsLight ? 0 : 0x80)));
    }

    public void ReleaseAll()
    {
        for (int code = 0; code < _held.Length; code++)
        {
            if (_held[code]) SetKey((byte)code, false);
        }
    }

    public void Handshake()
    {
        if (!_awaiting) return;
        _awaiting = false;
        _wait = TransmitLines;
        if (_synced) return;
        _synced = true;
        if (_poweringUp)
        {
            _poweringUp = false;
            PushFront(PowerUpStart); // what was pressed so far is inside the stream
            PushBack(PowerUpEnd);
        }
        else PushFront(LostSync);
    }

    // perf-reviewed 2026-12-08: once per raster line, idle cost three tests; no allocation.
    public void ClockLine(AmigaCia8520 cia)
    {
        if (_awaiting)
        {
            if (--_wait > 0) return;
            if (_synced)
            {
                _synced = false;
                if (_sending != LostSync) PushFront(_sending);
            }
            _awaiting = false;
        }

        if (!_synced)
        {
            cia.ReceiveSerialBit(false); // a 1 on the keyboard's data line is a low pin
            Await();
            return;
        }

        if (_count == 0)
        {
            if (!_overflowed) return;
            _overflowed = false;
            PushBack(BufferOverflow);
        }

        if (_wait > 0) { _wait--; return; }
        _sending = _queue[_head];
        _head = (_head + 1) % Slots;
        _count--;
        cia.ReceiveSerial((byte)~((_sending << 1) | (_sending >> 7)));
        Await();
    }

    public AmigaKeyboardSnapshot Capture()
    {
        byte[] waiting = new byte[_count];
        for (int i = 0; i < _count; i++) waiting[i] = _queue[(_head + i) % Slots];
        return new(waiting, (bool[])_held.Clone(), _synced, _poweringUp, _awaiting, _wait, _sending, _capsLight, _overflowed);
    }

    /// <summary>Null is a state saved before the keyboard was part of it: one that is already talking.</summary>
    public void Restore(AmigaKeyboardSnapshot? snapshot)
    {
        Reset();
        if (snapshot is null) { _synced = true; _poweringUp = false; return; }
        if (snapshot.Queue.Length > Slots || snapshot.Held.Length != _held.Length || snapshot.Wait is < 0 or > HandshakeTimeoutLines)
            throw new ArgumentException("Invalid Amiga keyboard snapshot.", nameof(snapshot));
        snapshot.Queue.CopyTo(_queue, 0);
        _count = snapshot.Queue.Length;
        snapshot.Held.CopyTo(_held, 0);
        (_synced, _poweringUp, _awaiting) = (snapshot.Synced, snapshot.PoweringUp, snapshot.Awaiting);
        (_wait, _sending, _capsLight, _overflowed) = (snapshot.Wait, snapshot.Sending, snapshot.CapsLight, snapshot.Overflowed);
        ReleaseAll(); // the host holds none of the keys of the saved moment
    }

    public void Reset()
    {
        Array.Clear(_held);
        _head = _count = _wait = 0;
        _synced = _awaiting = _capsLight = _overflowed = ResetPending = false;
        _poweringUp = true;
        _sending = 0;
    }

    private void Await()
    {
        _awaiting = true;
        _wait = HandshakeTimeoutLines;
    }

    private void Enqueue(byte code)
    {
        if (_count >= Capacity) { _overflowed = true; return; }
        PushBack(code);
    }

    private void PushBack(byte code)
    {
        if (_count == Slots) return;
        _queue[(_head + _count) % Slots] = code;
        _count++;
    }

    private void PushFront(byte code)
    {
        if (_count == Slots) return;
        _head = (_head + Slots - 1) % Slots;
        _queue[_head] = code;
        _count++;
    }
}
