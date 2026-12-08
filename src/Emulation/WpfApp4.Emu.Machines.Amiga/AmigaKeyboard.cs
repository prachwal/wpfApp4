namespace WpfApp4.Emu.Machines.Amiga;

/// <summary>
/// A500 keyboard on CIA-A's serial port (Amiga Hardware Reference Manual, appendix G). It sends one raw key code at a
/// time, bit 7 set for key up, rotated left and inverted, and waits for the computer to pulse the serial line.
/// </summary>
// ponytail: no power-up key stream and no resync/lost-sync codes; after the timeout the next code is simply sent.
// Codes still waiting are not part of a save state.
public sealed class AmigaKeyboard
{
    public const byte CapsLock = 0x62;
    /// <summary>Codes that can wait to be sent.</summary>
    public const int Capacity = 256;
    private const int TransmitLines = 8;             // eight bits of about 60 us, in PAL lines
    private const int HandshakeTimeoutLines = 2230;  // 143 ms

    private readonly byte[] _queue = new byte[Capacity];
    private readonly bool[] _held = new bool[0x68];
    private int _head, _count, _wait;
    private bool _awaitingHandshake, _capsLight;

    public int Waiting => _count;

    public void SetKey(byte code, bool down)
    {
        if (code >= _held.Length || _held[code] == down) return;
        _held[code] = down;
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
        if (!_awaitingHandshake) return;
        _awaitingHandshake = false;
        _wait = TransmitLines;
    }

    // perf-reviewed 2026-12-08: once per raster line, idle cost two tests; 100 frames 77.6 -> 76.8 ms (noise).
    public void ClockLine(AmigaCia8520 cia)
    {
        if (_awaitingHandshake)
        {
            if (--_wait <= 0) _awaitingHandshake = false;
            return;
        }

        if (_count == 0) return;
        if (_wait > 0) { _wait--; return; }
        byte code = _queue[_head];
        _head = (_head + 1) % Capacity;
        _count--;
        cia.ReceiveSerial((byte)~((code << 1) | (code >> 7)));
        _awaitingHandshake = true;
        _wait = HandshakeTimeoutLines;
    }

    public void Reset()
    {
        Array.Clear(_held);
        _head = _count = _wait = 0;
        _awaitingHandshake = _capsLight = false;
    }

    private void Enqueue(byte code)
    {
        if (_count == Capacity) return;
        _queue[(_head + _count) % Capacity] = code;
        _count++;
    }
}
