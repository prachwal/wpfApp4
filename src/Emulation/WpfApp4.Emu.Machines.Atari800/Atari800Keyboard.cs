using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Console;
using WpfApp4.Emu.Machines.Atari800.Chips;

namespace WpfApp4.Emu.Machines.Atari800;

/// <summary>Interfejs klawiatury hosta do kodera klawiszy POKEY.</summary>
public sealed class Atari800Keyboard(AtariPokey pokey) : IDevice, IConsoleEndpoint
{
    private const long KeyPressCycles = 24_000;
    private const long KeyReleaseGapCycles = 24_000;
    private readonly AtariPokey _pokey = pokey ?? throw new ArgumentNullException(nameof(pokey));
    private readonly Lock _gate = new();
    private readonly Queue<(byte KeyCode, bool Shift, bool Control)> _queuedKeys = [];
    private long _cyclesUntilRelease;
    private long _cyclesUntilNextPress;

    public string Name => "Atari keyboard";

    public event Action<byte>? OutputByte { add { } remove { } }

    public bool TryEnqueueInput(byte value)
    {
        if (!TryMapAscii((char)value, out byte keyCode, out bool shift)) return false;
        lock (_gate)
        {
            _queuedKeys.Clear();
            _cyclesUntilNextPress = 0;
            _pokey.SetKey(keyCode, shift);
            _cyclesUntilRelease = KeyPressCycles;
        }
        return true;
    }

    public void TypeAscii(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        lock (_gate)
        {
            foreach (char ch in text)
            {
                if (TryMapAscii(ch, out byte keyCode, out bool shift))
                {
                    _queuedKeys.Enqueue((keyCode, shift, false));
                }
            }

            PumpQueueLocked();
        }
    }

    public ValueTask WaitForInputSpaceAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    public void SetKeyCode(byte? keyCode, bool shift = false, bool control = false)
    {
        lock (_gate)
        {
            _queuedKeys.Clear();
            _cyclesUntilNextPress = 0;
            _pokey.SetKey(keyCode, shift, control);
            _cyclesUntilRelease = 0;
        }
    }

    public void SetKeys(IEnumerable<byte> keyCodes, bool shift = false, bool control = false)
    {
        lock (_gate)
        {
            _queuedKeys.Clear();
            _cyclesUntilNextPress = 0;
            _pokey.SetKeys(keyCodes, shift, control);
            _cyclesUntilRelease = 0;
        }
    }

    public void SetBreak(bool pressed)
    {
        lock (_gate) _pokey.SetBreak(pressed);
    }

    public void Reset() => SetKeyCode(null);

    public void Advance(long cycles)
    {
        if (cycles <= 0) return;
        lock (_gate)
        {
            if (_cyclesUntilRelease > 0)
            {
                if (cycles >= _cyclesUntilRelease)
                {
                    _pokey.SetKey(null);
                    _cyclesUntilRelease = 0;
                    _cyclesUntilNextPress = _queuedKeys.Count > 0 ? KeyReleaseGapCycles : 0;
                }
                else
                {
                    _cyclesUntilRelease -= cycles;
                }

                return;
            }

            if (_cyclesUntilNextPress > 0)
            {
                if (cycles >= _cyclesUntilNextPress)
                {
                    _cyclesUntilNextPress = 0;
                    PumpQueueLocked();
                }
                else
                {
                    _cyclesUntilNextPress -= cycles;
                }
            }
        }
    }

    private void PumpQueueLocked()
    {
        if (_cyclesUntilRelease == 0 && _cyclesUntilNextPress == 0 && _queuedKeys.TryDequeue(out (byte KeyCode, bool Shift, bool Control) next))
        {
            _pokey.SetKey(next.KeyCode, next.Shift, next.Control);
            _cyclesUntilRelease = KeyPressCycles;
        }
    }

    public static bool TryMapAscii(char character, out byte keyCode, out bool shift)
    {
        if (character is >= 'a' and <= 'z') character = (char)(character - ('a' - 'A'));

        (int mappedCode, bool mappedShift) = character switch
        {
            'A' => (0x3F, false), 'B' => (0x15, false), 'C' => (0x12, false), 'D' => (0x3A, false),
            'E' => (0x2A, false), 'F' => (0x38, false), 'G' => (0x3D, false), 'H' => (0x39, false),
            'I' => (0x0D, false), 'J' => (0x01, false), 'K' => (0x05, false), 'L' => (0x00, false),
            'M' => (0x25, false), 'N' => (0x23, false), 'O' => (0x08, false), 'P' => (0x0A, false),
            'Q' => (0x2F, false), 'R' => (0x28, false), 'S' => (0x3E, false), 'T' => (0x2D, false),
            'U' => (0x0B, false), 'V' => (0x10, false), 'W' => (0x2E, false), 'X' => (0x16, false),
            'Y' => (0x2B, false), 'Z' => (0x17, false),
            '0' or ')' => (0x32, character == ')'), '1' or '!' => (0x1F, character == '!'),
            '2' or '"' => (0x1E, character == '"'), '3' or '#' => (0x1A, character == '#'),
            '4' or '$' => (0x18, character == '$'), '5' or '%' => (0x1D, character == '%'),
            '6' or '&' => (0x1B, character == '&'), '7' or '\'' => (0x33, character == '\''),
            '8' or '@' => (0x35, character == '@'), '9' or '(' => (0x30, character == '('),
            ' ' => (0x21, false), '\r' or '\n' => (0x0C, false), '\b' => (0x34, false), '\t' => (0x2C, false),
            '-' or '_' => (0x0E, character == '_'), '=' or '|' => (0x0F, character == '|'),
            ';' or ':' => (0x02, character == ':'), '+' or '\\' => (0x06, character == '\\'),
            '*' or '^' => (0x07, character == '^'),',' or '[' => (0x20, character == '['),
            '.' or ']' => (0x22, character == ']'), '/' or '?' => (0x26, character == '?'),
            '<' => (0x36, false), '>' => (0x37, false), // z SHIFT to CLEAR i INSERT
            _ => (0xFF, false),
        };
        keyCode = (byte)mappedCode;
        shift = mappedShift;
        return mappedCode != 0xFF;
    }
}
