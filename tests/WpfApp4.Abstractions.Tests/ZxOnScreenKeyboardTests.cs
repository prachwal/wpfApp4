using WpfApp4.ViewModels.OnScreen;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

/// <summary>
/// The ZX80/ZX81 on-screen keyboard: a press must be one matrix press (the ROM's scan sees it like a
/// finger on the real key), SHIFT must latch, and the word labels must follow the language.
/// </summary>
public sealed class ZxOnScreenKeyboardTests
{
    private sealed class RecordingSink : IZxOnScreenKeySink
    {
        public List<(byte Row, byte Column)> Taps { get; } = [];

        public List<(byte Row, byte Column, bool Pressed)> Sets { get; } = [];

        public void Tap(byte row, byte column) => Taps.Add((row, column));

        public void SetKey(byte row, byte column, bool pressed) => Sets.Add((row, column, pressed));
    }

    private static ZxOnScreenKeyboardViewModel Create(
        RecordingSink sink,
        Func<string>? title = null,
        Func<ZxOnScreenKeyDefinition, string>? label = null) =>
        new(
            [
                new ZxOnScreenKeyDefinition(0, 0, "SHIFT", "SHIFT", string.Empty, string.Empty, IsLatch: true),
                new ZxOnScreenKeyDefinition(1, 0, "A", "A", "LIST", string.Empty),
                new ZxOnScreenKeyDefinition(1, 1, "S", "S", "STOP", string.Empty),
                new ZxOnScreenKeyDefinition(6, 0, "ENTER", "ENTER", string.Empty, string.Empty),
            ],
            sink,
            label ?? (definition => definition.Label),
            title ?? (() => "keyboard"));

    private static string Ids(IEnumerable<ZxOnScreenKeyItem> keys) =>
        string.Join('|', keys.Select(key => key.Id));

    [Fact]
    public void Rows_AreGroupedByMatrixRowInColumnOrder()
    {
        ZxOnScreenKeyboardViewModel keyboard = Create(new RecordingSink());

        Assert.Equal(3, keyboard.Rows.Count);
        Assert.Equal("SHIFT", Ids(keyboard.Rows[0].Keys));
        Assert.Equal("A|S", Ids(keyboard.Rows[1].Keys));
        Assert.Equal("ENTER", Ids(keyboard.Rows[2].Keys));
        Assert.Equal("SHIFT|A|S|ENTER", Ids(keyboard.Items));
    }

    [Fact]
    public void Press_TapsTheMatrixPositionOnce()
    {
        RecordingSink sink = new();
        ZxOnScreenKeyboardViewModel keyboard = Create(sink);

        Assert.True(keyboard.Press("A"));

        (byte Row, byte Column) tap = Assert.Single(sink.Taps);
        Assert.Equal(((byte)1, (byte)0), tap);
        Assert.Empty(sink.Sets);
    }

    [Fact]
    public void Press_UnknownIdIsRefusedWithoutAnyPress()
    {
        RecordingSink sink = new();
        ZxOnScreenKeyboardViewModel keyboard = Create(sink);

        Assert.False(keyboard.Press("Z"));
        Assert.Empty(sink.Taps);
        Assert.Empty(sink.Sets);
    }

    [Fact]
    public void Shift_LatchesUntilPressedAgain()
    {
        RecordingSink sink = new();
        ZxOnScreenKeyboardViewModel keyboard = Create(sink);

        Assert.True(keyboard.Press("SHIFT"));
        Assert.True(keyboard.IsShiftLatched);
        Assert.Equal(((byte)0, (byte)0, true), Assert.Single(sink.Sets));

        // While SHIFT is held the other keys still tap the matrix; the ROM composes the shifted legend.
        Assert.True(keyboard.Press("A"));
        Assert.Equal(((byte)1, (byte)0), Assert.Single(sink.Taps));

        Assert.True(keyboard.Press("SHIFT"));
        Assert.False(keyboard.IsShiftLatched);
        Assert.Equal(2, sink.Sets.Count);
        Assert.Equal(((byte)0, (byte)0, false), sink.Sets[1]);
    }

    [Fact]
    public void ToggleVisibilityCommand_FlipsIsVisible()
    {
        ZxOnScreenKeyboardViewModel keyboard = Create(new RecordingSink());
        Assert.True(keyboard.IsVisible);

        keyboard.ToggleVisibilityCommand.Execute(null);
        Assert.False(keyboard.IsVisible);

        keyboard.ToggleVisibilityCommand.Execute(null);
        Assert.True(keyboard.IsVisible);
    }

    [Fact]
    public void RefreshLabels_ReReadsTheTitleAndTheWords()
    {
        string word = "SHIFT";
        string title = "keyboard";
        ZxOnScreenKeyboardViewModel keyboard = Create(
            new RecordingSink(),
            () => title,
            definition => definition.Id == "SHIFT" ? word : definition.Label);

        word = "SHIFT/PL";
        title = "klawiatura";
        keyboard.RefreshLabels();

        Assert.Equal("klawiatura", keyboard.Title);
        Assert.Equal("SHIFT/PL", keyboard.Items.Single(item => item.Id == "SHIFT").Label);
        Assert.Equal("A", keyboard.Items.Single(item => item.Id == "A").Label);
    }
}
