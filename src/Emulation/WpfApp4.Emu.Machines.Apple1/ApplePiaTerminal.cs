using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Pia;

namespace WpfApp4.Emu.Machines.Apple1;

/// <summary>State of <see cref="ApplePiaTerminal"/> kept in a save state.</summary>
public sealed record ApplePiaTerminalState(
    Pia6820StateSnapshot Pia, byte[] Screen, int Cursor, long VideoCycles,
    long DisplayBusyCycles, byte[] DisplayQueue, byte[] Input, bool InputActive);

/// <summary>
/// Apple I keyboard and video terminal behind the 6820 PIA ($D010-$D013). Keys arrive with bit 7 set and strobe
/// CA1. Characters written to port B go to a 40x24 screen that can only scroll forward; PB7 reads 1 while the
/// terminal is busy. Not thread safe: the host serialises access.
/// The hardware behaviour (capitals only, '_' as the monitor's rubout, separate RESET and CLEAR SCREEN keys, a
/// forward-only 40x24 display of about 60 characters a second) follows the Apple-1 Operation Manual (1976).
/// </summary>
public sealed class ApplePiaTerminal : IMemoryMapped
{
    public const int Columns = 40;
    public const int Rows = 24;
    public const int InputCapacity = 256;

    /// <summary>The terminal accepts one character per video field, about 60 a second at 1.022727 MHz.</summary>
    public const int FieldCycles = 17_045;

    private const int CursorBlinkCycles = 511_364;

    private readonly int _displayBusyPeriod;
    private readonly byte[] _screen = new byte[Columns * Rows];
    private readonly Queue<byte> _input = new();
    private readonly Queue<byte> _display = new();
    private readonly Pia6820 _pia = new();
    private int _cursor;
    private long _videoCycles;
    private long _displayBusyCycles;
    private bool _inputActive;

    public ApplePiaTerminal(int displayBusyCycles = FieldCycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(displayBusyCycles);
        _displayBusyPeriod = displayBusyCycles;
        Array.Fill(_screen, (byte)' ');
        _pia.PortBOutput += OnPortBOutput;
    }

    /// <summary>Every character the video section accepted.</summary>
    public event Action<byte>? OutputByte;

    public string Name => "Apple I PIA 6820";

    /// <summary>Changes whenever the visible picture changes.</summary>
    public long FrameVersion { get; private set; }

    /// <summary>The cursor is a blinking '@'.</summary>
    public bool CursorVisible => ((_videoCycles / CursorBlinkCycles) & 1) == 0;

    public bool CanAcceptInput => _input.Count < InputCapacity;

    /// <summary>The picture, cursor included.</summary>
    public void CopyTextCellsTo(Span<byte> destination)
    {
        if (destination.Length != _screen.Length)
        {
            throw new ArgumentException("The Apple I frame has 40 x 24 cells.", nameof(destination));
        }

        _screen.CopyTo(destination);
        if (CursorVisible)
        {
            destination[_cursor] = (byte)'@';
        }
    }

    /// <summary>The screen without the cursor, one line per row.</summary>
    public string ReadText()
    {
        StringBuilder text = new((Columns + 1) * Rows);
        for (int row = 0; row < Rows; row++)
        {
            _ = text.Append(Encoding.ASCII.GetString(_screen, row * Columns, Columns).TrimEnd()).Append('\n');
        }

        return text.ToString().TrimEnd('\n');
    }

    public byte Read(uint offset)
    {
        byte value = _pia.Read(offset);
        if (offset == 0 && _inputActive && (_pia.Peek(1) & 0x04) != 0)
        {
            _ = _input.Dequeue();
            _inputActive = false;
            _pia.SetCa1(false);
            ActivateNextInput();
        }

        return value;
    }

    /// <summary>Register read without side effects, for the debugger.</summary>
    public byte Peek(uint offset) => _pia.Peek(offset);

    public void Write(uint offset, byte value)
    {
        _pia.Write(offset, value);

        // A key typed before the program programmed CRA must still raise the flag with the chosen edge.
        if (offset == 1 && _inputActive && (_pia.Peek(1) & 0x04) != 0)
        {
            _pia.SetCa1(false);
            _pia.SetCa1(true);
        }
    }

    /// <summary>
    /// Queues one key. The Apple I keyboard has capitals only, and the Woz monitor uses '_' as rubout,
    /// so lowercase is folded and backspace becomes '_'. Returns false when the queue is full.
    /// </summary>
    public bool TryEnqueueInput(byte value)
    {
        if (!CanAcceptInput)
        {
            return false;
        }

        value &= 0x7F;
        if (value is >= (byte)'a' and <= (byte)'z')
        {
            value -= 0x20;
        }

        if (value is 0x08 or 0x7F)
        {
            value = (byte)'_';
        }

        _input.Enqueue(value);
        ActivateNextInput();
        return true;
    }

    /// <summary>The CLEAR SCREEN key: only the video section is affected.</summary>
    public void ClearScreen()
    {
        Array.Fill(_screen, (byte)' ');
        _cursor = 0;
        FrameVersion++;
    }

    /// <summary>The RESET line: resets the PIA and drops pending keys. The video memory is not cleared.</summary>
    public void Reset()
    {
        _pia.Reset();
        _pia.PortAInput = 0;
        _pia.PortBInput = 0;
        _input.Clear();
        _display.Clear();
        _inputActive = false;
        _displayBusyCycles = 0;
        FrameVersion++;
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        _pia.Advance(cycles);
        bool visible = CursorVisible;
        _videoCycles += cycles;
        if (visible != CursorVisible)
        {
            FrameVersion++;
        }

        if (_displayBusyCycles == 0)
        {
            return;
        }

        _displayBusyCycles = Math.Max(0, _displayBusyCycles - cycles);
        if (_displayBusyCycles == 0)
        {
            _pia.PortBInput = 0;
            if (_display.TryDequeue(out byte next))
            {
                BeginDisplayByte();
                EmitDisplayByte(next);
            }
        }
    }

    public ApplePiaTerminalState CaptureState() => new(
        _pia.CaptureState(), [.. _screen], _cursor, _videoCycles, _displayBusyCycles,
        [.. _display], [.. _input], _inputActive);

    /// <exception cref="InvalidDataException">The state does not describe this terminal.</exception>
    public void RestoreState(ApplePiaTerminalState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Pia is null
            || state.Screen is not { Length: Columns * Rows }
            || state.Cursor is < 0 or >= Columns * Rows
            || state.VideoCycles < 0
            || state.DisplayBusyCycles < 0
            || state.DisplayQueue is not { Length: <= Columns * Rows }
            || state.Input is not { Length: <= InputCapacity }
            || (state.InputActive && state.Input.Length == 0))
        {
            throw new InvalidDataException("Not an Apple I terminal state.");
        }

        _pia.RestoreState(state.Pia);
        state.Screen.CopyTo(_screen, 0);
        _cursor = state.Cursor;
        _videoCycles = state.VideoCycles;
        _displayBusyCycles = state.DisplayBusyCycles;
        Refill(_display, state.DisplayQueue);
        Refill(_input, state.Input);
        _inputActive = state.InputActive;
        FrameVersion++;
    }

    private static void Refill(Queue<byte> queue, byte[] values)
    {
        queue.Clear();
        foreach (byte value in values)
        {
            queue.Enqueue(value);
        }
    }

    private void ActivateNextInput()
    {
        if (!_inputActive && _input.TryPeek(out byte value))
        {
            _pia.PortAInput = (byte)(value | 0x80);
            _inputActive = true;
            _pia.SetCa1(true);
        }
    }

    private void OnPortBOutput(byte value)
    {
        // The first write to port B sets the data direction register, which is not a character.
        if ((_pia.Peek(3) & 0x04) == 0)
        {
            return;
        }

        byte character = (byte)(value & 0x7F);
        if (_displayBusyCycles > 0)
        {
            if (_display.Count < Columns * Rows)
            {
                _display.Enqueue(character);
            }

            return;
        }

        BeginDisplayByte();
        EmitDisplayByte(character);
    }

    private void BeginDisplayByte()
    {
        _displayBusyCycles = _displayBusyPeriod;
        _pia.PortBInput = 0x80;
    }

    private void EmitDisplayByte(byte value)
    {
        if (value == '\r')
        {
            int count = Columns - (_cursor % Columns);
            Array.Fill(_screen, (byte)' ', _cursor, count);
            _cursor += count;
        }
        else if (value >= 0x20)
        {
            _screen[_cursor++] = value >= 0x60 ? (byte)(value - 0x20) : value;
        }

        if (_cursor >= _screen.Length)
        {
            Array.Copy(_screen, Columns, _screen, 0, _screen.Length - Columns);
            Array.Fill(_screen, (byte)' ', _screen.Length - Columns, Columns);
            _cursor -= Columns;
        }

        FrameVersion++;
        OutputByte?.Invoke(value);
    }
}
