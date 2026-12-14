using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WpfApp4.ViewModels.OnScreen;

/// <summary>The machine side of a ZX on-screen keyboard: a tap is one matrix press, a latch holds a
/// key down until it is released.</summary>
public interface IZxOnScreenKeySink
{
    void Tap(byte row, byte column);

    void SetKey(byte row, byte column, bool pressed);
}

/// <summary>One keycap: a matrix position, the legend printed on it, the keyword the ROM inserts in
/// K mode and the shifted legend, which the view draws above and below the key.</summary>
public readonly record struct ZxOnScreenKeyDefinition(
    byte Row,
    byte Column,
    string Id,
    string Label,
    string Keyword,
    string ShiftedLegend,
    bool IsLatch = false);

/// <summary>One key of the on-screen keyboard; <see cref="Label"/> follows the language.</summary>
public sealed partial class ZxOnScreenKeyItem(ZxOnScreenKeyDefinition definition) : ObservableObject
{
    public ZxOnScreenKeyDefinition Definition { get; } = definition;

    public string Id => Definition.Id;

    public byte Row => Definition.Row;

    public byte Column => Definition.Column;

    public bool IsLatch => Definition.IsLatch;

    /// <summary>The BASIC keyword the ROM inserts when this key is pressed on a fresh line.</summary>
    public string Keyword => Definition.Keyword;

    /// <summary>The legend reached with SHIFT; empty when the key has none.</summary>
    public string ShiftedLegend => Definition.ShiftedLegend;

    /// <summary>The legend printed on the keycap (a glyph, or a word in the panel's language).</summary>
    [ObservableProperty]
    public partial string Label { get; set; } = definition.Label;

    /// <summary>For a latch (SHIFT): whether it is held now.</summary>
    [ObservableProperty]
    public partial bool IsLatched { get; set; }
}

/// <summary>One physical row of the matrix, laid out left to right.</summary>
public sealed class ZxOnScreenKeyRow(IReadOnlyList<ZxOnScreenKeyItem> keys)
{
    public IReadOnlyList<ZxOnScreenKeyItem> Keys { get; } = keys;
}

/// <summary>
/// The ZX80 and ZX81 on-screen keyboards: the same 8×5 matrix the ROM scans, so a press is
/// indistinguishable from a physical key — a letter key inserts its keyword while the cursor is in
/// K, and its letter once the ROM has moved the cursor to L. The key table itself comes from each
/// machine's measured legend (<c>Zx80KeyboardMap.ToKeycaps</c> / <c>Zx81KeyboardMap.ToKeycaps</c>),
/// never from a hand-written copy.
/// </summary>
public sealed partial class ZxOnScreenKeyboardViewModel : ObservableObject
{
    private readonly IZxOnScreenKeySink _sink;
    private readonly Func<ZxOnScreenKeyDefinition, string> _label;
    private readonly Func<string> _title;

    public ZxOnScreenKeyboardViewModel(
        IEnumerable<ZxOnScreenKeyDefinition> keys,
        IZxOnScreenKeySink sink,
        Func<ZxOnScreenKeyDefinition, string> label,
        Func<string> title)
    {
        ArgumentNullException.ThrowIfNull(keys);
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        _label = label ?? throw new ArgumentNullException(nameof(label));
        _title = title ?? throw new ArgumentNullException(nameof(title));

        Items = [.. keys.Select(key => new ZxOnScreenKeyItem(key) { Label = label(key) })];
        Rows = [.. Items.GroupBy(item => item.Row).OrderBy(group => group.Key)
            .Select(group => new ZxOnScreenKeyRow([.. group.OrderBy(item => item.Column)]))];
        KeyIds = [.. Items.Select(item => item.Id)];
        Title = title();
    }

    public IReadOnlyList<ZxOnScreenKeyItem> Items { get; }

    public IReadOnlyList<ZxOnScreenKeyRow> Rows { get; }

    /// <summary>Every key id, in matrix order: what MCP's on-screen keyboard tool presses.</summary>
    public IReadOnlyList<string> KeyIds { get; }

    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    /// <summary>Whether the keys are shown; the card header stays visible either way.</summary>
    [ObservableProperty]
    public partial bool IsVisible { get; set; } = true;

    /// <summary>Whether the single latch (SHIFT) is held.</summary>
    [ObservableProperty]
    public partial bool IsShiftLatched { get; set; }

    [RelayCommand]
    private void ToggleVisibility() => IsVisible = !IsVisible;

    [RelayCommand]
    private void PressKey(ZxOnScreenKeyItem? key)
    {
        if (key is not null)
        {
            Press(key);
        }
    }

    /// <summary>Presses a key by id; false for an unknown id.</summary>
    public bool Press(string keyId)
    {
        ArgumentNullException.ThrowIfNull(keyId);
        ZxOnScreenKeyItem? key = Items.FirstOrDefault(item => string.Equals(item.Id, keyId, StringComparison.Ordinal));
        if (key is null)
        {
            return false;
        }

        Press(key);
        return true;
    }

    /// <summary>Presses one key: a latch toggles and holds, anything else is tapped.</summary>
    public void Press(ZxOnScreenKeyItem key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!key.IsLatch)
        {
            _sink.Tap(key.Row, key.Column);
            return;
        }

        bool latched = !key.IsLatched;
        key.IsLatched = latched;
        _sink.SetKey(key.Row, key.Column, latched);
        IsShiftLatched = latched;
    }

    /// <summary>Re-reads the title and the word labels (after a language change); a glyph key is not
    /// translated and the toolkit's change check keeps this free of needless notifications.</summary>
    public void RefreshLabels()
    {
        Title = _title();
        foreach (ZxOnScreenKeyItem item in Items)
        {
            item.Label = _label(item.Definition);
        }
    }
}
