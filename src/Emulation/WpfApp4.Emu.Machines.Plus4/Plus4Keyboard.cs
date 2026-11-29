using WpfApp4.Emu.Machines.Commodore;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Console;

namespace WpfApp4.Emu.Machines.Plus4;

/// <summary>
/// Klawiatura Commodore 16 / Plus/4: macierz 8x8 skanowana przez $FD30/$FF08 (wiersz = bit maski wybierany niskim, kolumna = bit odczytu). Polozenie klawiszy jest wyprowadzane
/// z tablic dekodowania KERNAL-a (bez recznie wpisanej macierzy): nieshiftowana ($E026) i shiftowana (+65 B), indeks = wiersz * 8 + kolumna.
/// Wejscie tekstowe (<see cref="IConsoleEndpoint"/>): ASCII, kody PETSCII oraz sekwencje ESC [ ... z terminala; macierz mozna tez sterowac wprost (<see cref="IC64KeyMatrix"/>: row = wiersz, column = kolumna).
/// </summary>
public sealed class Plus4Keyboard : IDevice, IConsoleEndpoint, IConsoleBreakEndpoint, IC64KeyMatrix, ICbmModifierKeys
{
    private const int Capacity = 256;
    private const long KeyPressCycles = 100_000;
    private const long KeyReleaseGapCycles = 40_000;
    private const byte Ctrl = 0x04, Stop = 0x03, Shift = 0x01, Commodore = 0x02;

    private readonly object _gate = new();
    private readonly Dictionary<byte, (int Group, int Bit)> _plain = [];
    private readonly Dictionary<byte, (int Group, int Bit)> _shifted = [];
    private readonly (int Group, int Bit) _leftShift;
    private readonly Queue<(int Group, int Bit, bool Shift, (int Group, int Bit)? Modifier)> _pending = new();
    private readonly bool[,] _keys = new bool[8, 8];
    private readonly bool[,] _held = new bool[8, 8];
    private readonly StringBuilder _escape = new();
    private TaskCompletionSource? _spaceWaiter;
    private (int Group, int Bit, bool Shift, (int Group, int Bit)? Modifier)? _pressed;
    private long _cyclesLeft, _gapLeft;

    /// <param name="kernal">KERNAL 8 KiB: z niego czytane sa tablice klawiszy.</param>
    public Plus4Keyboard(ReadOnlySpan<byte> kernal)
    {
        var start = kernal.IndexOf(new byte[] { 0x14, 0x0D, 0x5C, 0x8C, 0x85, 0x89, 0x86, 0x40 });
        if (start < 0 || start + 64 + 1 + 64 > kernal.Length) throw new ArgumentException("Nie znaleziono tablic klawiatury w KERNAL-u Plus/4.", nameof(kernal));
        for (var index = 0; index < 64; index++)
        {
            var group = index / 8;
            var bit = index % 8;
            var plain = kernal[start + index];
            var shifted = kernal[start + 65 + index]; // po 64 bajtach i znaczniku konca ($FF)
            _plain.TryAdd(plain, (group, bit));
            if (shifted != plain) _shifted.TryAdd(shifted, (group, bit));
            if (plain == Shift && _leftShift == default) _leftShift = (group, bit);
        }
    }

    public string Name => "Plus/4 keyboard";
    public byte BreakCharacter => Stop;
    public event Action<byte>? OutputByte { add { } remove { } }

    /// <summary>Plus/4 nie ma klawisza RESTORE: zdarzenie istnieje tylko dla zgodnosci z IC64KeyMatrix i nigdy nie jest wywolywane.</summary>
    public static event Action<bool>? RestoreChanged { add { } remove { } }

    public void SetKey(int row, int column, bool pressed)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(row, 7);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(column, 7);
        lock (_gate) _held[row, column] = pressed;
    }

    public bool TryEnqueueChord(CbmModifier modifier, byte value)
    {
        lock (_gate) return EnqueuePetscii(ToPetscii(value), ModifierKey(modifier));
    }

    public void SetModifier(CbmModifier modifier, bool held)
    {
        if (ModifierKey(modifier) is not { } key) return;
        lock (_gate) _held[key.Group, key.Bit] = held;
    }

    // CTRL i C= leza w tablicy dekodowania KERNAL-a pod wlasnymi kodami, jak SHIFT.
    private (int Group, int Bit)? ModifierKey(CbmModifier modifier) =>
        modifier != CbmModifier.None && _plain.TryGetValue((byte)modifier, out var key) ? key : null;

    public void SetRestore(bool pressed) { }

    /// <summary>Pozycje klawisza o danym kodzie PETSCII (do klawiatury ekranowej i API): null, gdy kod nie ma klawisza.</summary>
    public (int Group, int Bit, bool Shift)? FindPetscii(byte petscii)
    {
        if (_plain.TryGetValue(petscii, out var plain)) return (plain.Group, plain.Bit, false);
        if (_shifted.TryGetValue(petscii, out var shifted)) return (shifted.Group, shifted.Bit, true);
        return null;
    }

    public bool TryEnqueueInput(byte value)
    {
        lock (_gate) return Enqueue(value);
    }

    public ValueTask WaitForInputSpaceAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_pending.Count < Capacity) return ValueTask.CompletedTask;
            _spaceWaiter ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return new ValueTask(_spaceWaiter.Task.WaitAsync(cancellationToken));
        }
    }

    /// <summary>Kolumny widziane przy wybranych wierszach (bit maski 0 = wiersz wybrany): bit 0 = klawisz wcisniety.</summary>
    public byte ReadRows(byte selectedColumns)
    {
        lock (_gate)
        {
            byte rows = 0xFF;
            for (var group = 0; group < 8; group++)
            {
                if ((selectedColumns & (1 << group)) != 0) continue;
                for (var bit = 0; bit < 8; bit++)
                    if (_keys[group, bit] || _held[group, bit]) rows &= (byte)~(1 << bit);
            }
            return rows;
        }
    }

    public void Reset()
    {
        TaskCompletionSource? waiter;
        lock (_gate)
        {
            _pending.Clear();
            Array.Clear(_keys);
            Array.Clear(_held);
            _escape.Clear();
            _pressed = null;
            _cyclesLeft = _gapLeft = 0;
            waiter = _spaceWaiter;
            _spaceWaiter = null;
        }
        waiter?.TrySetResult();
    }

    public void Advance(long cycles)
    {
        var remaining = cycles;
        TaskCompletionSource? waiter = null;
        lock (_gate)
        {
            while (remaining > 0)
            {
                if (_pressed is { } pressed)
                {
                    var step = Math.Min(remaining, _cyclesLeft);
                    _cyclesLeft -= step;
                    remaining -= step;
                    if (_cyclesLeft > 0) continue;
                    _keys[pressed.Group, pressed.Bit] = false;
                    if (pressed.Shift) _keys[_leftShift.Group, _leftShift.Bit] = false;
                    if (pressed.Modifier is { } releasedModifier) _keys[releasedModifier.Group, releasedModifier.Bit] = false;
                    _pressed = null;
                    _gapLeft = KeyReleaseGapCycles;
                }
                else if (_gapLeft > 0)
                {
                    var step = Math.Min(remaining, _gapLeft);
                    _gapLeft -= step;
                    remaining -= step;
                }
                else if (_pending.Count > 0)
                {
                    var key = _pending.Dequeue();
                    _keys[key.Group, key.Bit] = true;
                    if (key.Shift) _keys[_leftShift.Group, _leftShift.Bit] = true;
                    if (key.Modifier is { } pressedModifier) _keys[pressedModifier.Group, pressedModifier.Bit] = true;
                    _pressed = key;
                    _cyclesLeft = KeyPressCycles;
                    waiter ??= _spaceWaiter;
                    if (waiter is not null) _spaceWaiter = null;
                }
                else break;
            }
        }
        waiter?.TrySetResult();
    }

    private bool Enqueue(byte value)
    {
        if (_escape.Length > 0) return Escape(value);
        if (value == 0x1B) { _escape.Append('\u001b'); return true; }
        return EnqueuePetscii(ToPetscii(value));
    }

    // Sekwencje terminala: ESC [ A/B/C/D/H, ESC [ n ~ (3 = DEL, 11..18 = F1..F8, 19 = CLR, 20 = INST), ESC [ 1 ~ = HOME.
    private bool Escape(byte value)
    {
        _escape.Append((char)value);
        if (_escape.Length == 2)
        {
            if (value is (byte)'[' or (byte)'O') return true;
            _escape.Clear();
            return Enqueue(value);
        }
        if (value is >= 0x30 and <= 0x3F) return true;       // parametr
        var text = _escape.ToString(2, _escape.Length - 3);
        _escape.Clear();
        byte? petscii = value switch
        {
            (byte)'A' => 0x91, (byte)'B' => 0x11, (byte)'C' => 0x1D, (byte)'D' => 0x9D, (byte)'H' => 0x13,
            (byte)'~' when int.TryParse(text, out var n) => n switch
            {
                1 => 0x13, 3 => 0x14, 11 => 0x85, 12 => 0x89, 13 => 0x86, 14 => 0x8A, 15 => 0x87, 16 => 0x8B, 17 => 0x88, 18 => 0x8C, 19 => 0x93, 20 => 0x94, _ => null
            },
            _ => null
        };
        return petscii is null || EnqueuePetscii(petscii.Value);
    }

    private static byte ToPetscii(byte ascii) => ascii switch
    {
        >= (byte)'a' and <= (byte)'z' => (byte)(ascii - 'a' + 0x41),
        >= (byte)'A' and <= (byte)'Z' => (byte)(ascii - 'A' + 0x41), // wielkie litery to ten sam klawisz co male (jak w C64Keyboard)
        (byte)'\n' => 0x0D,
        0x08 or 0x7F => 0x14,
        _ => ascii
    };

    private bool EnqueuePetscii(byte petscii, (int Group, int Bit)? modifier = null)
    {
        if (FindPetscii(petscii) is not { } key) return true;
        if (_pending.Count >= Capacity) return false;
        _pending.Enqueue((key.Group, key.Bit, key.Shift, modifier));
        return true;
    }
}
