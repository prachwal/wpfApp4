using System.Numerics;

namespace WpfApp4.Emu.Machines.SinclairQl;

/// <summary>Bit serial ZX8302 link to the high level model of the 8049 IPC.</summary>
public sealed class QlIpcHle
{
    public const int SerialQueueCapacity = 20;
    private const int KeyboardQueueCapacity = 7;
    private readonly ushort[] _keys = new ushort[KeyboardQueueCapacity];
    private readonly Queue<ushort> _keyReply = new(KeyboardQueueCapacity);
    private readonly Queue<ushort> _textKeys = new();
    private int _keyCount;
    private int _pressedKey = -1;
    private int _keyboardModifiers;
    private bool _keyHeld;
    private ushort? _textKey;
    private readonly Queue<byte>[] _serialInput = [new(), new()];
    private readonly Queue<byte> _serialReply = new(SerialQueueCapacity);
    private readonly bool[] _serialOpen = new bool[2];
    private readonly byte[] _matrixRows = new byte[8];
    private readonly byte[] _hostMatrixRows = new byte[8];
    private readonly byte[][] _joystickRows = [new byte[8], new byte[8]];
    private readonly byte[] _soundParameters = new byte[8];
    private readonly Action<byte, byte, short, short, sbyte, byte, byte, byte>? _startSound;
    private readonly Action? _stopSound;
    private readonly Func<bool>? _soundIsPlaying;
    private bool _beepRequested;
    private byte _input;
    private int _inputBits;
    private byte _command;
    private int _parameterBits;
    private ushort _reply;
    private int _replyBits;
    private bool _dataHigh;
    private int _selectedSerialChannel = -1;

    public bool BeepRequested => _soundIsPlaying?.Invoke() ?? _beepRequested;
    public int PendingKeys => _keyCount;
    public int SelectedSerialChannel => _selectedSerialChannel;
    public bool IsSerialChannelOpen(int channel) => _serialOpen[channel];
    public int PendingSerialBytes(int channel) => _serialInput[channel].Count;
    public byte LinkStatus => _dataHigh ? (byte)0x80 : (byte)0; // Immediate acknowledge (bit 6 clear).

    public QlIpcHle(Action<byte, byte, short, short, sbyte, byte, byte, byte>? startSound = null, Action? stopSound = null, Func<bool>? soundIsPlaying = null)
    {
        _startSound = startSound;
        _stopSound = stopSound;
        _soundIsPlaying = soundIsPlaying;
    }

    public void QueueTextKeys(ReadOnlySpan<ushort> keys)
    {
        foreach (ushort key in keys) _textKeys.Enqueue(key);
    }

    internal void AdvanceKeyboardFrame()
    {
        // Paste one press followed by a released frame. The 8049's typeahead buffer
        // sets an overflow flag for physical input, so pasted text must wait for room.
        if (_textKey.HasValue)
        {
            _textKey = null;
            ScanKeyboard();
        }
        else if (_textKeys.Count != 0 && _keyCount < KeyboardQueueCapacity)
        {
            for (int row = 0; row < 8; row++)
                if (ReadMatrixRow(row) != 0) return;
            _textKey = _textKeys.Dequeue();
            ScanKeyboard();
        }
    }

    public bool EnqueueSerialByte(int channel, byte value)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)channel, 2u);
        Queue<byte> queue = _serialInput[channel];
        if (!_serialOpen[channel] || queue.Count >= SerialQueueCapacity) return false;
        queue.Enqueue(value);
        return true;
    }
    public void ClearSerialInput(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)channel, 2u);
        _serialInput[channel].Clear();
    }
    public void SetMatrixRow(int row, byte pressedKeys)
    {
        _matrixRows[row] = pressedKeys;
        ScanKeyboard();
    }

    public byte ReadMatrixRow(int row)
    {
        int keys = _matrixRows[row] | _hostMatrixRows[row] | _joystickRows[0][row] | _joystickRows[1][row];
        if (_textKey is { } textKey)
        {
            if (row == 7) keys |= ReverseModifierBits(textKey >> 8);
            if (row == 7 - ((textKey >> 3) & 7)) keys |= 1 << (textKey & 7);
        }
        return (byte)keys;
    }

    public void SetHostMatrixRows(ReadOnlySpan<byte> rows)
    {
        rows.CopyTo(_hostMatrixRows);
        ScanKeyboard();
    }

    public void SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)port, 2u);
        byte[] rows = _joystickRows[port];
        Array.Clear(rows);
        if (port == 0)
        {
            if (left) rows[1] |= 0x02;
            if (up) rows[1] |= 0x04;
            if (right) rows[1] |= 0x10;
            if (down) rows[1] |= 0x80;
            if (fire) rows[1] |= 0x40;
        }
        else
        {
            if (left) rows[0] |= 0x02;
            if (up) rows[0] |= 0x01;
            if (right) rows[0] |= 0x10;
            if (down) rows[0] |= 0x08;
            if (fire) rows[0] |= 0x20;
        }
        ScanKeyboard();
    }

    private void ScanKeyboard()
    {
        // 8049 listing $0503–05FA. Host transitions already provide stable contacts.
        int row7 = ReadMatrixRow(7);
        int modifiers = ReverseModifierBits(row7);
        int key = -1;
        for (int row = 7; row >= 0; row--)
        {
            int keys = row == 7 ? row7 & 0xF8 : ReadMatrixRow(row);
            if (keys == 0) continue;
            if (key >= 0 || !BitOperations.IsPow2(keys))
            {
                key = -1;
                break;
            }
            key = ((7 - row) << 3) | BitOperations.TrailingZeroCount(keys);
        }

        if (key >= 0 && key != _pressedKey)
        {
            // $058D–05B5: the eighth key sets the lost flag on the seventh record.
            if (_keyCount < KeyboardQueueCapacity) _keys[_keyCount++] = (ushort)((modifiers << 8) | key);
            else _keys[^1] |= 0x800;
            _keyHeld = true;
        }
        else if (key < 0 || modifiers != _keyboardModifiers)
        {
            _keyHeld = false;
        }
        _keyboardModifiers = modifiers;
        _pressedKey = key;
    }

    private static int ReverseModifierBits(int bits) => ((bits & 1) << 2) | (bits & 2) | ((bits & 4) >> 2);

    public void WriteLink(byte value)
    {
        if (value == 1) // Link initialization used at QDOS startup.
        {
            ResetLink();
            return;
        }

        if ((value & 0xFC) != 0x0C) return;

        // QDOS reads twice per clock (busy, then data), so only a write advances the reply.
        if (_replyBits > 0)
        {
            _dataHigh = ((_reply >> --_replyBits) & 1) != 0;
            if (_replyBits == 0)
            {
                if (_keyReply.TryDequeue(out ushort key)) PrepareReply(key, 12);
                else if (_serialReply.TryDequeue(out byte data)) PrepareReply(data, 8);
            }
            return;
        }

        _dataHigh = false;
        _input = (byte)((_input << 1) | ((value >> 1) & 1));
        if (_parameterBits > 0)
        {
            if (_command == 10)
            {
                int bitsRemaining = --_parameterBits;
                if ((bitsRemaining & 7) == 0)
                {
                    _soundParameters[7 - bitsRemaining / 8] = _input;
                    _input = 0;
                    if (bitsRemaining == 0) StartSound();
                }
                return;
            }
            if (--_parameterBits == 0 && _command == 9)
                PrepareReply(ReadMatrixRow(_input & 7), 8);
            if (_parameterBits == 0) _input = 0;
            return;
        }

        if (++_inputBits != 4) return;
        _command = _input;
        _input = 0;
        _inputBits = 0;
        switch (_command)
        {
            case 1:
                PrepareReply((ushort)((_keyCount != 0 || _keyHeld ? 1 : 0) |
                    (BeepRequested ? 2 : 0) | (_pressedKey >= 0 && !_keyHeld ? 4 : 0) | (_keyHeld ? 8 : 0) |
                    (SerialDataReady(0) ? 0x10 : 0) | (SerialDataReady(1) ? 0x20 : 0)), 8);
                break;
            case 8:
                // $024D–0274: held flag and count, followed by one 12-bit record per key.
                for (int i = 0; i < _keyCount; i++) _keyReply.Enqueue(_keys[i]);
                PrepareReply((ushort)((_keyHeld ? 8 : 0) | _keyCount), 4);
                _keyCount = 0;
                break;
            case 9:
            case 12:
            case 13:
                _parameterBits = 4;
                break;
            case 10:
                _parameterBits = 64;
                break;
            case 11:
                _beepRequested = false;
                _stopSound?.Invoke();
                break;
            case 2: OpenSerialChannel(0); break;
            case 3: OpenSerialChannel(1); break;
            case 4: CloseSerialChannel(0); break;
            case 5: CloseSerialChannel(1); break;
            case 6: PrepareSerialReply(0); break;
            case 7: PrepareSerialReply(1); break;
        }
    }

    private void OpenSerialChannel(int channel)
    {
        _serialOpen[channel] = true;
        _selectedSerialChannel = channel;
    }

    private void CloseSerialChannel(int channel)
    {
        _serialOpen[channel] = false;
        _serialInput[channel].Clear();
        if (_selectedSerialChannel == channel)
            _selectedSerialChannel = _serialOpen[1 - channel] ? 1 - channel : -1;
    }

    // QDOS $FE8-$102A (Minerva/MG ROM): status bit 4/5 reports SER1/SER2 data; RDS1/RDS2 reply byte is
    // bits 7-5 = error flags (OR-ed into system variables, not modelled) and bits 4-0 = number of bytes that
    // follow in the same transfer, read 8 bits at a time (the ROM reads three at once while 3 or more remain).
    private bool SerialDataReady(int channel) => _serialOpen[channel] && _serialInput[channel].Count != 0;

    private void PrepareSerialReply(int channel)
    {
        Queue<byte> input = _serialInput[channel];
        int count = _serialOpen[channel] ? Math.Min(input.Count, 0x1F) : 0;
        PrepareReply((ushort)count, 8);
        _serialReply.Clear();
        for (int i = 0; i < count; i++) _serialReply.Enqueue(input.Dequeue());
    }

    private void PrepareReply(ushort value, int bits)
    {
        _reply = value;
        _replyBits = bits;
    }

    public QlIpcSnapshot Capture() => new(_beepRequested, (byte[])_matrixRows.Clone(),
        _input, _inputBits, _command, _parameterBits, _reply, _replyBits, _dataHigh, (byte[])_soundParameters.Clone(),
        (byte[])_hostMatrixRows.Clone(), [(byte[])_joystickRows[0].Clone(), (byte[])_joystickRows[1].Clone()],
        [_serialInput[0].ToArray(), _serialInput[1].ToArray()], (bool[])_serialOpen.Clone(), _selectedSerialChannel,
        new(_keys[.._keyCount], _keyReply.ToArray(), _textKeys.ToArray(), _pressedKey, _keyboardModifiers, _keyHeld, _textKey),
        _serialReply.ToArray());

    public void Restore(QlIpcSnapshot snapshot)
    {
        Reset();
        if (snapshot.Keyboard is { } keyboard)
        {
            _keyCount = Math.Min(keyboard.Keys.Length, KeyboardQueueCapacity);
            keyboard.Keys.AsSpan(0, _keyCount).CopyTo(_keys);
            foreach (ushort key in keyboard.ReplyKeys.Take(KeyboardQueueCapacity)) _keyReply.Enqueue(key);
            foreach (ushort key in keyboard.TextKeys) _textKeys.Enqueue(key);
            _pressedKey = keyboard.PressedKey;
            _keyboardModifiers = keyboard.Modifiers;
            _keyHeld = keyboard.Held;
            _textKey = keyboard.TextKey;
        }
        if (snapshot.SerialInput is { Length: 2 })
            for (int channel = 0; channel < 2; channel++)
                foreach (byte value in snapshot.SerialInput[channel].Take(SerialQueueCapacity)) _serialInput[channel].Enqueue(value);
        if (snapshot.SerialReply is not null)
            foreach (byte value in snapshot.SerialReply.Take(SerialQueueCapacity)) _serialReply.Enqueue(value);
        if (snapshot.SerialOpen is { Length: 2 }) snapshot.SerialOpen.CopyTo(_serialOpen, 0);
        _selectedSerialChannel = snapshot.SelectedSerialChannel is >= 0 and < 2 ? snapshot.SelectedSerialChannel : -1;
        _beepRequested = snapshot.BeepRequested;
        if (snapshot.MatrixRows is { Length: 8 }) snapshot.MatrixRows.CopyTo(_matrixRows, 0);
        if (snapshot.HostMatrixRows is { Length: 8 }) snapshot.HostMatrixRows.CopyTo(_hostMatrixRows, 0);
        if (snapshot.JoystickRows is { Length: 2 })
            for (int port = 0; port < 2; port++)
                if (snapshot.JoystickRows[port] is { Length: 8 }) snapshot.JoystickRows[port].CopyTo(_joystickRows[port], 0);
        _input = snapshot.Input;
        _inputBits = snapshot.InputBits;
        _command = snapshot.Command;
        _parameterBits = snapshot.ParameterBits;
        _reply = snapshot.Reply;
        _replyBits = snapshot.ReplyBits;
        _dataHigh = snapshot.DataHigh;
        if (snapshot.SoundParameters is { Length: 8 }) snapshot.SoundParameters.CopyTo(_soundParameters, 0);
    }

    public void Reset()
    {
        _keyCount = 0;
        _pressedKey = -1;
        _keyboardModifiers = 0;
        _keyHeld = false;
        _textKey = null;
        _textKeys.Clear();
        Array.Clear(_matrixRows);
        Array.Clear(_hostMatrixRows);
        foreach (byte[] rows in _joystickRows) Array.Clear(rows);
        _beepRequested = false;
        foreach (Queue<byte> queue in _serialInput) queue.Clear();
        Array.Clear(_serialOpen);
        _selectedSerialChannel = -1;
        _stopSound?.Invoke();
        ResetLink();
    }

    private void ResetLink()
    {
        _keyReply.Clear();
        _serialReply.Clear();
        _input = _command = 0;
        _inputBits = _parameterBits = _replyBits = 0;
        _reply = 0;
        _dataHigh = false;
    }

    private void StartSound()
    {
        byte p1 = _soundParameters[0];
        byte p2 = _soundParameters[1];
        short interval = unchecked((short)((_soundParameters[2] << 8) | _soundParameters[3]));
        short duration = unchecked((short)((_soundParameters[4] << 8) | _soundParameters[5]));
        sbyte step = (sbyte)(_soundParameters[6] >> 4);
        if (step >= 8) step -= 16;
        byte wrap = (byte)(_soundParameters[6] & 0x0F);
        byte random = (byte)(_soundParameters[7] >> 4);
        byte fuzz = (byte)(_soundParameters[7] & 0x0F);
        _beepRequested = true;
        _startSound?.Invoke(p1, p2, interval, duration, step, wrap, random, fuzz);
    }
}

public sealed record QlIpcSnapshot(bool BeepRequested, byte[]? MatrixRows,
    byte Input, int InputBits, byte Command, int ParameterBits, ushort Reply, int ReplyBits, bool DataHigh,
    byte[]? SoundParameters = null, byte[]? HostMatrixRows = null, byte[][]? JoystickRows = null,
    byte[][]? SerialInput = null, bool[]? SerialOpen = null, int SelectedSerialChannel = -1,
    QlIpcKeyboardSnapshot? Keyboard = null, byte[]? SerialReply = null);

public sealed record QlIpcKeyboardSnapshot(ushort[] Keys, ushort[] ReplyKeys, ushort[] TextKeys, int PressedKey,
    int Modifiers, bool Held, ushort? TextKey);
