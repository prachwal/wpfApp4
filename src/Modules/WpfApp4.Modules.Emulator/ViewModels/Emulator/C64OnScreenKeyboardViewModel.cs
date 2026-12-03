using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WpfApp4.ViewModels.Emulator;

/// <summary>The C64 key matrix as the on-screen keyboard presses it: a key is held and released, the same way the keyboard scan sees a real key.</summary>
public interface IC64OnScreenKeySink
{
    void SetMatrixKey(int row, int column, bool pressed);

    /// <summary>The RESTORE key (its NMI line, not the matrix).</summary>
    void PulseRestore();
}

/// <summary>How a key of the on-screen keyboard acts.</summary>
public enum OnScreenKeyKind
{
    /// <summary>Pressed for <see cref="C64OnScreenKeyboardViewModel.HoldTime"/>, then released.</summary>
    Key,

    /// <summary>Sticky: one press holds it until the next press (SHIFT, C=, CTRL).</summary>
    Latch,

    /// <summary>Pulses the RESTORE line.</summary>
    Restore,
}

/// <summary>One keycap. <see cref="Label"/> follows the language; the legend of a symbol key is fixed by the machine.</summary>
public sealed partial class OnScreenKeyItem(string id, OnScreenKeyKind kind, int row, int column, bool needsShift, string legend, string? legendKey, string shiftedLegend) : ObservableObject
{
    public string Id { get; } = id;

    public OnScreenKeyKind Kind { get; } = kind;

    /// <summary>Matrix row (the CIA port A bit) of the key; for a latch, the matrix position of the modifier.</summary>
    public int Row { get; } = row;

    /// <summary>Matrix column (the CIA port B bit).</summary>
    public int Column { get; } = column;

    /// <summary>True for a key that is only typed with SHIFT (F2, F4, F6, F8, INST, CRSR UP, CRSR LEFT, and the shifted keycaps).</summary>
    public bool NeedsShift { get; } = needsShift;

    /// <summary>The legend printed on the keycap, unless it is translated (<see cref="LegendKey"/>).</summary>
    public string Legend { get; } = legend;

    /// <summary>The resource key of a word legend (RUN/STOP, RESTORE, ...), or null for a symbol.</summary>
    public string? LegendKey { get; } = legendKey;

    /// <summary>The character printed on the top of the keycap, reached with SHIFT; empty when none.</summary>
    public string ShiftedLegend { get; } = shiftedLegend;

    [ObservableProperty]
    public partial string Label { get; set; } = legend;

    /// <summary>For a latch: whether it is held now.</summary>
    [ObservableProperty]
    public partial bool IsLatched { get; set; }
}

/// <summary>A row of keycaps as on the C64 keyboard, top to bottom.</summary>
public sealed record OnScreenKeyRow(IReadOnlyList<OnScreenKeyItem> Keys);

/// <summary>
/// The C64 on-screen keyboard. Keys press the same matrix the physical keyboard drives, held for <see cref="HoldTime"/>;
/// SHIFT, C= and CTRL are sticky. Several presses of one key overlap through a count, so a release never cuts a later press short.
/// </summary>
public sealed partial class C64OnScreenKeyboardViewModel : ObservableObject
{
    /// <summary>How long a key stays down: a few keyboard scans (the C64 KERNAL scans about every 16 ms).</summary>
    public static readonly TimeSpan HoldTime = TimeSpan.FromMilliseconds(100);

    private const int ShiftRow = 1, ShiftColumn = 7;

    private readonly IC64OnScreenKeySink _sink;
    private readonly Func<string, string> _legend;
    private readonly Func<TimeSpan, Task> _delay;
    private readonly int[,] _holds = new int[8, 8];
    private readonly Dictionary<string, OnScreenKeyItem> _byId = new(StringComparer.Ordinal);

    /// <param name="sink">The matrix of the running machine.</param>
    /// <param name="legend">Translates a resource key into a word legend.</param>
    /// <param name="delay">Waits for the hold time; tests pass their own.</param>
    public C64OnScreenKeyboardViewModel(IC64OnScreenKeySink sink, Func<string, string> legend, Func<TimeSpan, Task>? delay = null)
    {
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        _legend = legend ?? throw new ArgumentNullException(nameof(legend));
        _delay = delay ?? (time => Task.Delay(time));
        Rows = BuildRows();
        foreach (var key in Rows.SelectMany(row => row.Keys)) _byId.Add(key.Id, key);
        KeyIds = [.. _byId.Keys];
        RefreshLegends();
    }

    [ObservableProperty]
    public partial bool IsVisible { get; set; }

    /// <summary>The panel heading, in the current language.</summary>
    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    /// <summary>The keycaps, one entry per row, in the order of the real keyboard.</summary>
    public IReadOnlyList<OnScreenKeyRow> Rows { get; }

    /// <summary>Every key id, for MCP.</summary>
    public IReadOnlyList<string> KeyIds { get; }

    /// <summary>Presses a key by id as a real key would: held, then released (a latch toggles). False for an unknown id.</summary>
    public bool Press(string id)
    {
        if (!_byId.TryGetValue(id, out var key))
        {
            return false;
        }

        PressKey(key);
        return true;
    }

    [RelayCommand]
    private void PressKey(OnScreenKeyItem? key)
    {
        if (key is not null)
        {
            PressKeyItem(key);
        }
    }

    [RelayCommand]
    private void ToggleVisibility() => IsVisible = !IsVisible;

    /// <summary>Re-reads the word legends; call after the language changes.</summary>
    public void RefreshLegends()
    {
        Title = _legend("Osk_Header");
        foreach (var key in _byId.Values)
        {
            key.Label = key.LegendKey is { } resourceKey ? _legend(resourceKey) : key.Legend;
        }
    }

    /// <summary>Whether SHIFT is latched on.</summary>
    public bool IsShiftLatched => _byId["SHIFT"].IsLatched;

    private void PressKeyItem(OnScreenKeyItem key)
    {
        switch (key.Kind)
        {
            case OnScreenKeyKind.Restore:
                _sink.PulseRestore();
                return;
            case OnScreenKeyKind.Latch:
                key.IsLatched = !key.IsLatched;
                if (key.IsLatched) Hold(key.Row, key.Column); else Release(key.Row, key.Column);
                return;
            default:
                if (key.NeedsShift) Hold(ShiftRow, ShiftColumn);
                Hold(key.Row, key.Column);
                _ = ReleaseAfterHoldAsync(key);
                return;
        }
    }

    private async Task ReleaseAfterHoldAsync(OnScreenKeyItem key)
    {
        await _delay(HoldTime);
        Release(key.Row, key.Column);
        if (key.NeedsShift) Release(ShiftRow, ShiftColumn);
    }

    private void Hold(int row, int column)
    {
        if (_holds[row, column]++ == 0) _sink.SetMatrixKey(row, column, true);
    }

    private void Release(int row, int column)
    {
        if (_holds[row, column] == 0) return;
        if (--_holds[row, column] == 0) _sink.SetMatrixKey(row, column, false);
    }

    // The keyboard as printed: function keys, then the rows of the C64 keyboard. Matrix positions are row = CIA1 port A bit, column = port B bit
    // (the same table as C64Keyboard's host mapping: '1' is (7,0), SHIFT is (1,7), C= is (7,5), CTRL is (7,2), RUN/STOP is (7,7)).
    private static IReadOnlyList<OnScreenKeyRow> BuildRows()
    {
        return
        [
            Row(
                K("F1", OnScreenKeyKind.Key, 0, 4, false, "F1", null, ""),
                K("F2", OnScreenKeyKind.Key, 0, 4, true, "F2", null, ""),
                K("F3", OnScreenKeyKind.Key, 0, 5, false, "F3", null, ""),
                K("F4", OnScreenKeyKind.Key, 0, 5, true, "F4", null, ""),
                K("F5", OnScreenKeyKind.Key, 0, 6, false, "F5", null, ""),
                K("F6", OnScreenKeyKind.Key, 0, 6, true, "F6", null, ""),
                K("F7", OnScreenKeyKind.Key, 0, 3, false, "F7", null, ""),
                K("F8", OnScreenKeyKind.Key, 0, 3, true, "F8", null, ""),
                K("RESTORE", OnScreenKeyKind.Restore, -1, -1, false, "RESTORE", "Osk_Key_Restore", "")),
            Row(
                K("ARROW_LEFT", OnScreenKeyKind.Key, 7, 1, false, "←", null, "π"),
                K("D1", OnScreenKeyKind.Key, 7, 0, false, "1", null, "!"),
                K("D2", OnScreenKeyKind.Key, 7, 3, false, "2", null, "\""),
                K("D3", OnScreenKeyKind.Key, 1, 0, false, "3", null, "#"),
                K("D4", OnScreenKeyKind.Key, 1, 3, false, "4", null, "$"),
                K("D5", OnScreenKeyKind.Key, 2, 0, false, "5", null, "%"),
                K("D6", OnScreenKeyKind.Key, 2, 3, false, "6", null, "&"),
                K("D7", OnScreenKeyKind.Key, 3, 0, false, "7", null, "'"),
                K("D8", OnScreenKeyKind.Key, 3, 3, false, "8", null, "("),
                K("D9", OnScreenKeyKind.Key, 4, 0, false, "9", null, ")"),
                K("D0", OnScreenKeyKind.Key, 4, 3, false, "0", null, ""),
                K("PLUS", OnScreenKeyKind.Key, 5, 0, false, "+", null, ""),
                K("MINUS", OnScreenKeyKind.Key, 5, 3, false, "-", null, ""),
                K("POUND", OnScreenKeyKind.Key, 6, 0, false, "£", null, ""),
                K("HOME", OnScreenKeyKind.Key, 6, 3, false, "HOME", "Osk_Key_Home", "CLR"),
                K("DEL", OnScreenKeyKind.Key, 0, 0, false, "DEL", "Osk_Key_Del", "INST")),
            Row(
                K("CTRL", OnScreenKeyKind.Latch, 7, 2, false, "CTRL", "Osk_Key_Ctrl", ""),
                K("Q", OnScreenKeyKind.Key, 7, 6, false, "Q", null, ""),
                K("W", OnScreenKeyKind.Key, 1, 1, false, "W", null, ""),
                K("E", OnScreenKeyKind.Key, 1, 6, false, "E", null, ""),
                K("R", OnScreenKeyKind.Key, 2, 1, false, "R", null, ""),
                K("T", OnScreenKeyKind.Key, 2, 6, false, "T", null, ""),
                K("Y", OnScreenKeyKind.Key, 3, 1, false, "Y", null, ""),
                K("U", OnScreenKeyKind.Key, 3, 6, false, "U", null, ""),
                K("I", OnScreenKeyKind.Key, 4, 1, false, "I", null, ""),
                K("O", OnScreenKeyKind.Key, 4, 6, false, "O", null, ""),
                K("P", OnScreenKeyKind.Key, 5, 1, false, "P", null, ""),
                K("AT", OnScreenKeyKind.Key, 5, 6, false, "@", null, ""),
                K("ASTERISK", OnScreenKeyKind.Key, 6, 1, false, "*", null, ""),
                K("UP_ARROW", OnScreenKeyKind.Key, 6, 6, false, "↑", null, "")),
            Row(
                K("RUN_STOP", OnScreenKeyKind.Key, 7, 7, false, "RUN/STOP", "Osk_Key_RunStop", ""),
                K("A", OnScreenKeyKind.Key, 1, 2, false, "A", null, ""),
                K("S", OnScreenKeyKind.Key, 1, 5, false, "S", null, ""),
                K("D", OnScreenKeyKind.Key, 2, 2, false, "D", null, ""),
                K("F", OnScreenKeyKind.Key, 2, 5, false, "F", null, ""),
                K("G", OnScreenKeyKind.Key, 3, 2, false, "G", null, ""),
                K("H", OnScreenKeyKind.Key, 3, 5, false, "H", null, ""),
                K("J", OnScreenKeyKind.Key, 4, 2, false, "J", null, ""),
                K("K", OnScreenKeyKind.Key, 4, 5, false, "K", null, ""),
                K("L", OnScreenKeyKind.Key, 5, 2, false, "L", null, ""),
                K("COLON", OnScreenKeyKind.Key, 5, 5, false, ":", null, "["),
                K("SEMICOLON", OnScreenKeyKind.Key, 6, 2, false, ";", null, "]"),
                K("EQUALS", OnScreenKeyKind.Key, 6, 5, false, "=", null, ""),
                K("RETURN", OnScreenKeyKind.Key, 0, 1, false, "RETURN", "Osk_Key_Return", "")),
            Row(
                K("SHIFT", OnScreenKeyKind.Latch, ShiftRow, ShiftColumn, false, "SHIFT", "Osk_Key_Shift", ""),
                K("CBM", OnScreenKeyKind.Latch, 7, 5, false, "C=", null, ""),
                K("Z", OnScreenKeyKind.Key, 1, 4, false, "Z", null, ""),
                K("X", OnScreenKeyKind.Key, 2, 7, false, "X", null, ""),
                K("C", OnScreenKeyKind.Key, 2, 4, false, "C", null, ""),
                K("V", OnScreenKeyKind.Key, 3, 7, false, "V", null, ""),
                K("B", OnScreenKeyKind.Key, 3, 4, false, "B", null, ""),
                K("N", OnScreenKeyKind.Key, 4, 7, false, "N", null, ""),
                K("M", OnScreenKeyKind.Key, 4, 4, false, "M", null, ""),
                K("COMMA", OnScreenKeyKind.Key, 5, 7, false, ",", null, "<"),
                K("PERIOD", OnScreenKeyKind.Key, 5, 4, false, ".", null, ">"),
                K("SLASH", OnScreenKeyKind.Key, 6, 7, false, "/", null, "?")),
            Row(
                K("SPACE", OnScreenKeyKind.Key, 7, 4, false, "SPACE", "Osk_Key_Space", ""),
                K("CRSR_DOWN", OnScreenKeyKind.Key, 0, 7, false, "↓", null, ""),
                K("CRSR_UP", OnScreenKeyKind.Key, 0, 7, true, "↑", null, ""),
                K("CRSR_RIGHT", OnScreenKeyKind.Key, 0, 2, false, "→", null, ""),
                K("CRSR_LEFT", OnScreenKeyKind.Key, 0, 2, true, "←", null, "")),
        ];

        static OnScreenKeyItem K(string id, OnScreenKeyKind kind, int row, int column, bool needsShift, string legend, string? legendKey, string shifted) =>
            new(id, kind, row, column, needsShift, legend, legendKey, shifted);

        static OnScreenKeyRow Row(params OnScreenKeyItem[] keys) => new(keys);
    }
}
