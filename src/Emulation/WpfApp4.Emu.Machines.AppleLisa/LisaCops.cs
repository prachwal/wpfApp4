using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.Machines.AppleLisa;

public sealed record LisaCopsSnapshot(byte LastCommand, bool KeyboardAddressed, bool HostDrivingPort, bool MouseEnabled,
    byte MouseCadence, byte[] Keys, bool ReadyHigh, long Ca1PulseCycles, bool MouseReported = false, bool ButtonDown = false);

/// <summary>
/// The keyboard/mouse COPS421 on the far side of the keyboard VIA, as HLE: its own firmware is not emulated, only the
/// contract the boot ROM uses. The host writes a command by latching it in ORA and then driving DDRA to $FF; the chip
/// answers by raising PB6 (CRDY) and drops it again when the host releases port A. That is the ROM's sequence at
/// $FE0960-$FE09B2: ORA latch, then a wait for PB6 low, DDRA = $FF, a wait for PB6 high, DDRA = 0, IER = $82 (CA1).
/// The ready pulse is the acknowledgement the hardware manual asks for: a key byte is handed to the host only after a
/// command has been acknowledged that way, and never while the host still drives port A. The event itself lands in ORA
/// and raises CA1; the ROM polls IFR bit 1 at $FE2DC0-$FE2DC8 and reads ORA at $FE2DCA.
/// </summary>
public sealed class LisaCops
{
    /// <summary>PB6 of the keyboard VIA: command ready (CRDY) from the COPS to the host.</summary>
    public const byte ReadyLine = 0x40;
    public const int KeyQueueCapacity = 256;
    /// <summary>The byte the ROM's reader takes as "a keyboard event follows" ($FE2D40); the event code comes after it.</summary>
    public const byte KeyEventPrefix = 0x80;
    /// <summary>The keyboard data line low phase plus the ACK, about 20 us at 7,8336 MHz.</summary>
    private const long Ca1PulseCycles = 180;

    private readonly Via6522 _via;
    private readonly byte[] _keys = new byte[KeyQueueCapacity];
    private int _keyHead;
    private int _keyCount;
    private bool _keyboardAddressed;
    private bool _hostDriving;
    private bool _readyHigh;
    private byte _lastCommand;
    private bool _mouseEnabled;
    private bool _mouseReported;
    private bool _buttonDown;
    private byte _mouseCadence;
    private long _ca1Pulse;

    public LisaCops(Via6522 via)
    {
        ArgumentNullException.ThrowIfNull(via);
        _via = via;
        _via.PortAOutputChanged += OnPortAOutputChanged;
    }

    public byte LastCommand => _lastCommand;
    /// <summary>True once the host has addressed the chip with a command that completed the CRDY handshake.</summary>
    public bool KeyboardAddressed => _keyboardAddressed;
    public bool HostDrivingPort => _hostDriving;
    public bool ReadyHigh => _readyHigh;
    /// <summary>$70 | (enable &lt;&lt; 3) | cadence: the only command whose bits the sources describe.</summary>
    public bool MouseEnabled => _mouseEnabled;
    public byte MouseCadence => _mouseCadence;
    public int QueuedKeys => _keyCount;
    /// <summary>True once the chip has told the host a mouse is there ($86), which the ROM needs for its hit test.</summary>
    public bool MouseReported => _mouseReported;
    public bool ButtonDown => _buttonDown;
    /// <summary>False when there is neither a queued key nor a CA1 pulse, so the machine clock can skip the call.</summary>
    public bool HasWork => _keyCount > 0 || _ca1Pulse > 0;

    public bool TryQueueKey(byte code)
    {
        if (_keyCount == KeyQueueCapacity) return false;
        _keys[(_keyHead + _keyCount) % KeyQueueCapacity] = code;
        _keyCount++;
        return true;
    }

    /// <summary>
    /// Queues one pointer packet: the present marker the first time, then $00 and the two signed deltas, which is exactly
    /// what the ROM reads through $FE2D48-$FE2D54. False when the queue cannot take it.
    /// </summary>
    public bool QueueMouse(int deltaX, int deltaY)
    {
        int needed = _mouseReported ? 3 : 4;
        if (_keyCount + needed > KeyQueueCapacity) return false;
        if (!_mouseReported) { _ = TryQueueKey(LisaMouse.Present); _mouseReported = true; }
        _ = TryQueueKey(LisaMouse.PacketStart);
        _ = TryQueueKey((byte)Math.Clamp(deltaX, -LisaMouse.MaxStep, LisaMouse.MaxStep));
        _ = TryQueueKey((byte)Math.Clamp(deltaY, -LisaMouse.MaxStep, LisaMouse.MaxStep));
        return true;
    }

    /// <summary>
    /// Queues one keyboard event the way the ROM's reader at $FE2D38-$FE2D5C expects it: the $80 event prefix followed by
    /// the code from <see cref="LisaKeyboard"/> (bit 7 of the code is the key-down state), which the reader stores at $01B2.
    /// Two bytes, so it needs two free slots and is refused otherwise.
    /// </summary>
    public bool QueueKeyEvent(byte code)
    {
        if (_keyCount + 2 > KeyQueueCapacity) return false;
        _ = TryQueueKey(KeyEventPrefix);
        _ = TryQueueKey(code);
        return true;
    }

    /// <summary>
    /// Queues the button as the two bytes this ROM answers to: the press is <see cref="LisaMouse.Click"/>, which makes the
    /// hit loop return the id of the region under the pointer and clears $02A2 bit 4; the release is
    /// <see cref="LisaMouse.Present"/>, which arms the hit test again so the region under the pointer lights up as before.
    /// </summary>
    public bool QueueButton(bool pressed)
    {
        if (_buttonDown == pressed) return true;
        if (_keyCount == KeyQueueCapacity) return false;
        _buttonDown = pressed;
        _mouseReported = !pressed;
        return TryQueueKey(pressed ? LisaMouse.Click : LisaMouse.Present);
    }

    /// <summary>
    /// One CPU clock slice; the CA1 pulse and the delivery of one queued byte happen here. The next byte only leaves once
    /// the host has read the previous one (its ORA read clears IFR bit 1) and the data line is idle again, so a multi-byte
    /// pointer packet cannot overwrite a byte the ROM is still working on.
    /// </summary>
    public void Advance(long cycles)
    {
        if (_ca1Pulse > 0 && (_ca1Pulse -= cycles) <= 0) _via.SetCa1(false);
        if (_keyCount == 0 || _hostDriving || !_keyboardAddressed || _ca1Pulse > 0) return;
        if (_via.PortADirection != 0 || (_via.Read(11) & 0x01) == 0) return;
        if ((_via.Read(13) & 0x02) != 0) return;
        byte key = _keys[_keyHead];
        _keyHead = (_keyHead + 1) % KeyQueueCapacity;
        _keyCount--;
        _via.PortAInput = key;
        _via.SetCa1(true);
        _ca1Pulse = Ca1PulseCycles;
    }

    public void Reset()
    {
        Array.Clear(_keys);
        _keyHead = _keyCount = 0;
        _keyboardAddressed = _hostDriving = _readyHigh = _mouseEnabled = _mouseReported = _buttonDown = false;
        _lastCommand = _mouseCadence = 0;
        _ca1Pulse = 0;
        _via.SetCa1(false);
    }

    public LisaCopsSnapshot Capture() => new(_lastCommand, _keyboardAddressed, _hostDriving, _mouseEnabled, _mouseCadence,
        QueueInOrder(), _readyHigh, _ca1Pulse, _mouseReported, _buttonDown);

    public void Restore(LisaCopsSnapshot state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Keys.Length > KeyQueueCapacity || state.Ca1PulseCycles < 0) throw new ArgumentException("Invalid Lisa COPS snapshot.", nameof(state));
        ArgumentNullException.ThrowIfNull(state.Keys);
        Array.Clear(_keys);
        state.Keys.CopyTo(_keys, 0);
        _keyHead = 0;
        _keyCount = state.Keys.Length;
        _lastCommand = state.LastCommand; _keyboardAddressed = state.KeyboardAddressed; _hostDriving = state.HostDrivingPort;
        _mouseEnabled = state.MouseEnabled; _mouseCadence = state.MouseCadence; _ca1Pulse = state.Ca1PulseCycles;
        _mouseReported = state.MouseReported; _buttonDown = state.ButtonDown;
        // The ready line and the port-A latches live in the VIA state; only the pulse timer has to be re-armed here.
        _readyHigh = state.ReadyHigh;
    }

    private byte[] QueueInOrder()
    {
        byte[] keys = new byte[_keyCount];
        for (int i = 0; i < _keyCount; i++) keys[i] = _keys[(_keyHead + i) % KeyQueueCapacity];
        return keys;
    }

    private void OnPortAOutputChanged(byte output)
    {
        if (_via.PortADirection == 0xFF)
        {
            if (_hostDriving) { _lastCommand = output; return; }
            _hostDriving = true;
            _lastCommand = output;
            DecodeCommand(output);
            SetReady(true);
            return;
        }
        if (!_hostDriving) return;
        _hostDriving = false;
        _keyboardAddressed = true;
        SetReady(false);
    }

    private void DecodeCommand(byte command)
    {
        if ((command & 0xF0) != 0x70) return;
        _mouseEnabled = (command & 0x08) != 0;
        _mouseCadence = (byte)(command & 0x07);
    }

    private void SetReady(bool level)
    {
        if (_readyHigh == level) return;
        _readyHigh = level;
        _via.PortBInput = level ? (byte)(_via.PortBInput | ReadyLine) : (byte)(_via.PortBInput & ~ReadyLine);
    }
}
