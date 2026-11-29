using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Console;

namespace WpfApp4.Emu.Machines.Pet;

/// <summary>Znaczenie wpisywanych znaków: PET, Waterloo (6809) albo Waterloo microAPL.</summary>
public enum PetKeyboardLayout
{
    Commodore,
    Waterloo,
    WaterlooApl,
}

/// <summary>
/// Klawiatura PET: macierz 10 wierszy x 8 kolumn. KERNAL (EDIT ROM) wybiera wiersz niskim nibblem portu A PIA1 (dekoder 4→10),
/// a kolumny czyta z portu B: bit = 1 oznacza klawisz wciśnięty (linia podciągnięta). Pozycje klawiszy bierzemy z tabeli
/// dekodowania EDIT ROM-u (ta sama, której używa KERNAL: 80 bajtów kodu PETSCII), a nie z ręcznie przepisanej macierzy.
/// Wejście tekstowe (<see cref="IConsoleEndpoint"/>): ASCII, PETSCII i sekwencje ESC [ ... z terminala.
/// </summary>
public sealed class PetKeyboard : IDevice, IConsoleEndpoint, IConsoleBreakEndpoint, IC64KeyMatrix
{
    private const int Capacity = 256;
    private const long KeyPressCycles = 90_000;
    private const long KeyReleaseGapCycles = 40_000;
    // Shift idzie przed klawiszem, jak pod palcami: wciśnięte w tym samym cyklu w połowie skanowania klawiatury
    // dawały czasem klawisz bez Shiftu (np. HOME zamiast CLR).
    private const long ShiftLeadCycles = 40_000;
    private const byte Stop = 0x03;

    /// <summary>Sygnatura tabeli klawiatury w EDIT ROM (początek pierwszego wiersza BASIC 1/2: "=", ".", 0xFF, 0x03...).</summary>
    private static readonly byte[] TableSignature = [0x3D, 0x2E, 0xFF, 0x03, 0x3C, 0x20, 0x5B, 0x12];

    /// <summary>Sygnatura początku tabeli dekodowania EDIT ROM biznesowego (8032/8096), w kolejności ROM-u.</summary>
    private static readonly byte[] BusinessTableSignature = [0x16, 0x04, 0x3A, 0x03, 0x39, 0x36, 0x33, 0xDF];

    /// <summary>Tabela BASIC 2 (2001/4032): kody PETSCII kolejnych komórek macierzy (wiersz * 8 + kolumna).</summary>
    private static readonly byte[] FallbackTable =
    [
        0x21, 0x23, 0x25, 0x26, 0x28, 0x5F, 0x13, 0x1D,
        0x22, 0x24, 0x27, 0x5C, 0x29, 0xFF, 0x11, 0x14,
        0x51, 0x45, 0x54, 0x55, 0x4F, 0x5E, 0x37, 0x39,
        0x57, 0x52, 0x59, 0x49, 0x50, 0xFF, 0x38, 0x2F,
        0x41, 0x44, 0x47, 0x4A, 0x4C, 0xFF, 0x34, 0x36,
        0x53, 0x46, 0x48, 0x4B, 0x3A, 0xFF, 0x35, 0x2A,
        0x5A, 0x43, 0x42, 0x4D, 0x3B, 0x0D, 0x31, 0x33,
        0x58, 0x56, 0x4E, 0x2C, 0x3F, 0xFF, 0x32, 0x2B,
        0x00, 0x40, 0x5D, 0xFF, 0x3E, 0x00, 0x30, 0x2D,
        0x12, 0x5B, 0x20, 0x3C, 0x03, 0xFF, 0x2E, 0x3D
    ];

    /// <summary>Tabela BASIC 4 biznesowa (ROM zapisuje wiersze 9..0 i kolumny 7..0).</summary>
    private static readonly byte[] FallbackBusinessTable =
    [
        0x32, 0x35, 0x38, 0x2D, 0xB8, 0x1D, 0x0E, 0x05,
        0x31, 0x34, 0x37, 0xB0, 0xB7, 0xDE, 0x06, 0xB9,
        0x9B, 0x53, 0x46, 0x48, 0xDD, 0x4B, 0x3B, 0xB5,
        0x41, 0x44, 0x47, 0x4A, 0x0D, 0x4C, 0xC0, 0xB6,
        0x09, 0x57, 0x52, 0x59, 0xDC, 0x49, 0x50, 0x14,
        0x51, 0x45, 0x54, 0x55, 0x11, 0x4F, 0xDB, 0xB4,
        0x5A, 0x56, 0x4E, 0x2C, 0xB0, 0x0F, 0x10, 0xB2,
        0x00, 0x43, 0x42, 0x2E, 0xAE, 0x19, 0x00, 0xB3,
        0x12, 0x58, 0x20, 0x4D, 0x13, 0x15, 0x2F, 0xB1,
        0xDF, 0x33, 0x36, 0x39, 0x03, 0x3A, 0x04, 0x16
    ];

    private readonly object _gate = new();
    private readonly Dictionary<byte, (int Row, int Column)> _keys = [];
    private readonly bool _businessKeyboard;
    private readonly Queue<(byte Code, bool Shift)> _pending = new();
    private readonly bool[,] _held = new bool[10, 8];
    private readonly bool[,] _auto = new bool[10, 8];
    private readonly StringBuilder _escape = new();
    private TaskCompletionSource? _spaceWaiter;
    private (int Row, int Column)? _pressed;
    private (int Row, int Column)? _pressedShift;
    private long _cyclesLeft, _gapLeft, _leadLeft;
    private int _selectedRow;

    /// <param name="editRom">ROM EDIT (2 KiB): z niego czytana jest tabela dekodowania klawiatury, gdy zawiera znaną sygnaturę.</param>
    public PetKeyboard(ReadOnlySpan<byte> editRom, bool businessKeyboard = false)
    {
        _businessKeyboard = businessKeyboard;
        var table = ResolveTable(editRom, businessKeyboard);
        KeyTable = table;
        for (var cell = 0; cell < table.Length; cell++)
        {
            var code = table[cell];
            if (code is 0xFF or 0x00) continue;
            _keys.TryAdd(code, (cell / 8, cell % 8));
        }
    }

    /// <summary>Układ w chwili wpisywania; SuperPET zmienia go razem z procesorem i zestawem znaków.</summary>
    public Func<PetKeyboardLayout> Layout { get; set; } = static () => PetKeyboardLayout.Commodore;

    // microAPL: kod znaku -> klawisz tabeli EDIT ROM-u i Shift (odczytane z ROM-u; "+" leży np. na klawiszu ":").
    private static readonly Dictionary<byte, (byte Key, bool Shift)> AplKeys = new()
    {
        [(byte)'!'] = ((byte)'1', true), [(byte)'@'] = ((byte)'2', true), [(byte)'#'] = ((byte)'3', true),
        [(byte)'$'] = ((byte)'4', true), [(byte)'%'] = ((byte)'5', true), [(byte)'^'] = ((byte)'6', true),
        [(byte)'&'] = ((byte)'7', true), [(byte)'*'] = ((byte)'8', true), [(byte)'('] = ((byte)'9', true),
        [(byte)')'] = (0xB0, true), [(byte)'='] = ((byte)'-', false), [(byte)'+'] = ((byte)'-', true),
        [(byte)'`'] = (0xDE, false), [(byte)'~'] = (0xDE, true), [(byte)'{'] = (0xDD, false), [(byte)'}'] = (0xDD, true),
        [(byte)';'] = ((byte)';', false), [(byte)':'] = ((byte)';', true), [(byte)'\''] = (0xC0, false), [(byte)'"'] = (0xC0, true),
        [(byte)'\\'] = (0xDC, false), [(byte)'|'] = (0xDC, true), [(byte)'['] = (0xDB, false), [(byte)']'] = (0xDB, true),
        [(byte)'.'] = ((byte)'.', false), [(byte)'>'] = ((byte)'.', true), [(byte)','] = ((byte)',', false), [(byte)'<'] = ((byte)',', true),
        [(byte)'/'] = ((byte)'/', false), [(byte)'?'] = ((byte)'/', true), [(byte)'-'] = ((byte)':', false), [(byte)'_'] = ((byte)':', true),
    };

    public string Name => "PET keyboard";

    public byte BreakCharacter => Stop;

    public event Action<byte>? OutputByte { add { } remove { } }

    /// <summary>Tabela kodów PETSCII w kolejności komórek macierzy (wiersz * 8 + kolumna); do testów i klawiatury ekranowej.</summary>
    public IReadOnlyList<byte> KeyTable { get; private set; } = [];

    /// <summary>Pozycja klawisza o danym kodzie PETSCII: null, gdy kod nie ma klawisza.</summary>
    public (int Row, int Column)? Find(byte petscii) => _keys.TryGetValue(petscii, out var position) ? position : null;

    /// <summary>Wiersz wybrany przez PIA1: dolny nibble portu A to numer wiersza dekodera 4→10.</summary>
    public void SelectRow(byte portAValue)
    {
        var row = portAValue & 0x0F;
        _selectedRow = row < 10 ? row : -1;
    }

    /// <summary>Kolumny wybranego wiersza; bit = 1 to klawisz wciśnięty (linia podciągnięta do VCC).</summary>
    public byte ReadColumns()
    {
        lock (_gate)
        {
            if (_selectedRow is < 0 or >= 10) return 0xFF;
            byte result = 0xFF;
            for (var column = 0; column < 8; column++)
                if (_held[_selectedRow, column] || _auto[_selectedRow, column]) result &= (byte)~(1 << column);
            return result;
        }
    }

    /// <summary>Wciśnięcie/puszczenie klawisza wprost (row = wiersz macierzy, column = kolumna); do UI i API.</summary>
    public void SetKey(int row, int column, bool pressed)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, 10);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(column, 8);
        lock (_gate) _held[row, column] = pressed;
    }

    /// <summary>PET nie ma klawisza RESTORE na linii NMI (jest tylko RESET na płycie).</summary>
    public void SetRestore(bool pressed) { }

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

    public void Reset()
    {
        TaskCompletionSource? waiter;
        lock (_gate)
        {
            _pending.Clear();
            Array.Clear(_held);
            Array.Clear(_auto);
            _escape.Clear();
            _pressed = null;
            _pressedShift = null;
            _cyclesLeft = _gapLeft = _leadLeft = 0;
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
                    if (_leadLeft > 0)
                    {
                        var lead = Math.Min(remaining, _leadLeft);
                        _leadLeft -= lead;
                        remaining -= lead;
                        if (_leadLeft == 0) _auto[pressed.Row, pressed.Column] = true;
                        continue;
                    }
                    var step = Math.Min(remaining, _cyclesLeft);
                    _cyclesLeft -= step;
                    remaining -= step;
                    if (_cyclesLeft > 0) continue;
                    _auto[pressed.Row, pressed.Column] = false;
                    if (_pressedShift is { } shift) _auto[shift.Row, shift.Column] = false;
                    _pressed = null;
                    _pressedShift = null;
                    _gapLeft = KeyReleaseGapCycles;
                    continue;
                }
                if (_gapLeft > 0)
                {
                    var step = Math.Min(remaining, _gapLeft);
                    _gapLeft -= step;
                    remaining -= step;
                    continue;
                }
                if (_pending.Count == 0) break;
                if (TryMap(_pending.Dequeue(), out var position, out var shifted))
                {
                    if (shifted)
                    {
                        var shift = _businessKeyboard ? (Row: 6, Column: 0) : (Row: 8, Column: 0);
                        _pressedShift = shift;
                        _auto[shift.Row, shift.Column] = true;
                        _leadLeft = ShiftLeadCycles;
                    }
                    else
                    {
                        _auto[position.Row, position.Column] = true;
                    }
                    _pressed = position;
                    _cyclesLeft = KeyPressCycles;
                }
                if (_spaceWaiter is not null && _pending.Count < Capacity)
                {
                    waiter = _spaceWaiter;
                    _spaceWaiter = null;
                }
            }
        }
        waiter?.TrySetResult();
    }

    /// <summary>
    /// Klawisz dla kodu PETSCII: wprost z tabeli EDIT ROM albo z Shiftem. Kursor w górę i w lewo, CLR i INST to Shift
    /// na klawiszach w dół, w prawo, HOME i DEL. Na klawiaturze biznesowej Shift daje też znaki nad cyframi i
    /// interpunkcją (kody z bitem 7 w tabeli ROM-u to klawiatura numeryczna, na której Shift nic nie zmienia).
    /// </summary>
    private bool TryMap((byte Code, bool Shift) input, out (int Row, int Column) position, out bool shifted)
    {
        var code = input.Code;
        if (input.Shift)
        {
            shifted = true;
            return _keys.TryGetValue(code, out position);
        }

        byte? unshifted = code switch
        {
            0x91 or 0x93 or 0x94 or 0x9D => (byte)(code & 0x7F),
            >= (byte)'!' and <= (byte)')' when _businessKeyboard => (byte)(code + 0x10),
            (byte)'*' when _businessKeyboard => (byte)':',
            (byte)'+' when _businessKeyboard => (byte)';',
            (byte)'<' or (byte)'>' or (byte)'?' or (byte)'=' when _businessKeyboard => (byte)(code - 0x10),
            _ => null,
        };
        shifted = unshifted is not null;
        var key = unshifted ?? code;
        return _keys.TryGetValue(key, out position);
    }

    private static byte[] ResolveTable(ReadOnlySpan<byte> editRom, bool businessKeyboard)
    {
        var signature = businessKeyboard ? BusinessTableSignature : TableSignature;
        if (editRom.Length >= signature.Length)
        {
            var start = editRom.IndexOf(signature);
            if (start >= 0 && start + 80 <= editRom.Length)
            {
                // KERNAL czyta kod komórki (wiersz * 8 + kolumna) jako bajt spod $E6F7 + (80 - komórka):
                // tabela leży w ROM-ie od końca, więc odwracamy 80-bajtowy obszar.
                var table = new byte[80];
                for (var cell = 0; cell < 80; cell++) table[cell] = editRom[start + 79 - cell];
                return table;
            }
        }
        return businessKeyboard ? FallbackBusinessTable : FallbackTable;
    }

    private bool Enqueue(byte value)
    {
        if (_escape.Length > 0) return EnqueueEscape(value);
        var layout = Layout();
        if (layout == PetKeyboardLayout.WaterlooApl && AplKeys.TryGetValue(value, out var apl))
        {
            Push(apl.Key, apl.Shift);
            return true;
        }

        switch (value)
        {
            case 0x1B:
                _escape.Append('');
                return true;
            case (byte)'0' when _businessKeyboard:
                Push(0xB0);
                return true;
            case 0x7F or 0x08:
                Push(0x14); // DELETE: kursor w lewo i skasowanie znaku
                return true;
            case 0x0A:
                Push(0x0D);
                return true;
            // W Waterloo wielka litera to Shift; w BASIC-u PET obie wielkości to ten sam klawisz bez Shiftu.
            case >= (byte)'A' and <= (byte)'Z' when layout != PetKeyboardLayout.Commodore:
                Push(value, shift: true);
                return true;
            case >= (byte)'a' and <= (byte)'z':
                Push((byte)(value - 32));
                return true;
            default:
                Push(value);
                return true;
        }
    }

    private void Push(byte code, bool shift = false)
    {
        if (_pending.Count >= Capacity) return;
        _pending.Enqueue((code, shift));
    }

    private bool EnqueueEscape(byte value)
    {
        _escape.Append((char)value);
        var text = _escape.ToString();
        if (text is "\e" or "\e[" or "\eO" or "\e[1" or "\e[2" or "\e[3" or "\e[4" or "\e[5" or "\e[6" or "\e[19") return true;
        _escape.Clear();
        // Strzałki: ESC [ A..D; kolejność kodów PET: w górę 0x91, w dół 0x11, w prawo 0x1D, w lewo 0x9D.
        switch (text)
        {
            case "\e[A": Push(0x91); break;
            case "\e[B": Push(0x11); break;
            case "\e[C": Push(0x1D); break;
            case "\e[D": Push(0x9D); break;
            case "\e[H": Push(0x13); break; // HOME
            case "\e[19~": Push(0x93); break; // CLR (znak wysuwu strony)
            default:
                if (text.Length == 1) Push(value);
                break;
        }
        return true;
    }
}
