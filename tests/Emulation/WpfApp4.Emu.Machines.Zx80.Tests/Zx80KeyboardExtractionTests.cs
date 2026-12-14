using System.Globalization;
using System.Text;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Zx80.Tests;

/// <summary>
/// Locks the ZX80 keyboard legend to the real ROM: every matrix key is pressed on a fresh boot and
/// the reported word read back off the screen through the ROM's own font. The expectations are the
/// measured legend (<see cref="Zx80KeyboardMap"/> is built from the same table), so this fails if
/// the matrix, the key scan, the video decode or the character generator regress.
/// </summary>
public sealed class Zx80KeyboardMatrixTests
{
    /// <summary>K-mode keywords per matrix position, measured on the real ROM.</summary>
    private static readonly (int Row, int Col, string Keyword)[] KeywordKeys =
    [
        (0, 2, "CLEAR"), (0, 3, "CLS"), (0, 4, "GO SUB"),
        (1, 0, "LIST"), (1, 1, "STOP"), (1, 2, "DIM"), (1, 3, "FOR"), (1, 4, "GO TO"),
        (2, 0, "NEW"), (2, 1, "LOAD"), (2, 2, "SAVE"), (2, 3, "RUN"), (2, 4, "CONTINUE"),
        (5, 1, "PRINT"), (5, 2, "INPUT"), (5, 3, "IF"), (5, 4, "REM"),
        (6, 2, "LET"), (6, 3, "RANDOMISE"), (6, 4, "POKE"),
        (7, 3, "NEXT"), (7, 4, "RETURN"),
    ];

    private static readonly (int Row, int Col, char Digit)[] DigitKeys =
    [
        (3, 0, '1'), (3, 1, '2'), (3, 2, '3'), (3, 3, '4'), (3, 4, '5'),
        (4, 4, '6'), (4, 3, '7'), (4, 2, '8'), (4, 1, '9'), (4, 0, '0'),
    ];

    private static readonly (int Row, int Col, string Keyword)[] ShiftedKeys =
    [
        (3, 0, "NOT"), (3, 1, "AND"), (3, 2, "THEN"), (3, 3, "TO"), (7, 4, "OR"),
    ];

    private readonly ITestOutputHelper _output;

    public Zx80KeyboardMatrixTests(ITestOutputHelper output) => _output = output;

    private static readonly uint[] Frame = new uint[256 * 192];

    [LocalZx80Fact]
    public void EveryKeywordKey_ShowsItsKeywordOnScreen()
    {
        var sb = new StringBuilder();
        foreach ((int row, int col, string keyword) in KeywordKeys)
        {
            BuiltMachine built = Boot();
            Press(built, row, col, shift: false);
            string screen = Screen(built).Trim();
            sb.AppendLine(CultureInfo.InvariantCulture, $"({row},{col}) -> {keyword}: [{screen}]");
            Assert.Contains(keyword, screen, StringComparison.Ordinal);
        }

        _output.WriteLine(sb.ToString());
    }

    [LocalZx80Fact]
    public void EveryDigitKey_ShowsItsDigitOnScreen()
    {
        var sb = new StringBuilder();
        foreach ((int row, int col, char digit) in DigitKeys)
        {
            BuiltMachine built = Boot();
            Press(built, row, col, shift: false);
            string screen = Screen(built).Trim();
            sb.AppendLine(CultureInfo.InvariantCulture, $"({row},{col}) -> {digit}: [{screen}]");
            Assert.Contains(digit.ToString(), screen, StringComparison.Ordinal);
        }

        _output.WriteLine(sb.ToString());
    }

    [LocalZx80Fact]
    public void ShiftedDigits_GiveTheShiftedKeywords()
    {
        foreach ((int row, int col, string keyword) in ShiftedKeys)
        {
            BuiltMachine built = Boot();
            Press(built, row, col, shift: true);
            Assert.Contains(keyword, Screen(built), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ToKeycaps_CoversEveryMatrixPositionOnce()
    {
        IReadOnlyList<Zx80Keycap> keycaps = Zx80KeyboardMap.ToKeycaps();

        Assert.Equal(40, keycaps.Count);
        Assert.Equal(40, keycaps.Select(keycap => (keycap.Row, keycap.Column)).Distinct().Count());
        Assert.All(keycaps, keycap =>
        {
            Assert.InRange(keycap.Row, (byte)0, (byte)7);
            Assert.InRange(keycap.Column, (byte)0, (byte)4);
        });
    }

    [Fact]
    public void ToKeycaps_CarriesTheMeasuredLegends()
    {
        Dictionary<(byte Row, byte Column), Zx80Keycap> keycaps =
            Zx80KeyboardMap.ToKeycaps().ToDictionary(keycap => (keycap.Row, keycap.Column));

        Assert.Equal("PRINT", keycaps[(5, 1)].Keyword);
        Assert.Equal("O", keycaps[(5, 1)].Legend);           // the key the on-screen keyboard presses for PRINT
        Assert.Equal("LIST", keycaps[(1, 0)].Keyword);
        Assert.Equal("GO SUB", keycaps[(0, 4)].Keyword);
        Assert.Equal("A", keycaps[(1, 0)].Legend);
        Assert.Equal(string.Empty, keycaps[(5, 0)].Keyword); // the P key has no keyword on the ZX80
        Assert.Equal("P", keycaps[(5, 0)].Legend);
        Assert.Equal("*", keycaps[(5, 0)].Shifted);         // SHIFT+P
        Assert.Equal("NOT", keycaps[(3, 0)].Shifted);       // SHIFT+1
    }

    [Fact]
    public void KeyboardMap_MatchesTheMeasuredLegend()
    {
        foreach ((int row, int col, string keyword) in KeywordKeys)
        {
            Assert.True(Zx80KeyboardMap.Keywords.TryGetValue(keyword, out Zx80KeyStroke stroke), keyword);
            Assert.Equal((row, col), ((int)stroke.Row, (int)stroke.Column));
        }

        foreach ((int row, int col, string keyword) in ShiftedKeys)
        {
            Assert.True(Zx80KeyboardMap.ShiftedKeywords.TryGetValue(keyword, out Zx80KeyStroke stroke), keyword);
            Assert.Equal((row, col), ((int)stroke.Row, (int)stroke.Column));
        }

        foreach ((int row, int col, char digit) in DigitKeys)
        {
            Assert.True(Zx80KeyboardMap.Characters.TryGetValue(digit, out Zx80KeyStroke stroke), digit.ToString());
            Assert.Equal((row, col), ((int)stroke.Row, (int)stroke.Column));
        }
    }

    [Fact]
    public void Plan_TypesAProgramAndRefusesALiteralLetterAtLineStart()
    {
        Assert.True(Zx80KeyboardMap.TryPlan("10 PRINT \"HELLO\"\nRUN\n", out List<Zx80KeyStroke> plan));
        Assert.Equal(Zx80KeyboardMap.Enter, plan[^1]);

        Assert.False(Zx80KeyboardMap.TryPlan("A", out _));
        Assert.False(Zx80KeyboardMap.TryPlan("10 PRINT ~", out _));
    }

    private static BuiltMachine Boot()
    {
        BuiltMachine built = Zx80Machine.Create(File.ReadAllBytes(LocalZx80Rom.Find()!));
        RunFrames(built, 20);
        return built;
    }

    private static void Press(BuiltMachine built, int row, int col, bool shift)
    {
        Zx80Bus bus = Zx80TestMachine.Bus(built);
        if (shift)
        {
            bus.Keyboard.SetKey(Zx80KeyboardMap.ShiftRow, Zx80KeyboardMap.ShiftColumn, pressed: true);
        }

        bus.Keyboard.SetKey(row, col, pressed: true);
        RunFrames(built, 3);
        bus.Keyboard.SetKey(row, col, pressed: false);
        if (shift)
        {
            bus.Keyboard.SetKey(Zx80KeyboardMap.ShiftRow, Zx80KeyboardMap.ShiftColumn, pressed: false);
        }

        RunFrames(built, 3);
    }

    private static string Screen(BuiltMachine built)
    {
        Zx80Bus bus = Zx80TestMachine.Bus(built);
        _ = bus.Display.CopyFrameTo(Frame);
        return Zx80ScreenText.Read(Frame, bus.Rom);
    }

    private static void RunFrames(BuiltMachine built, int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            _ = built.Machine.Run(Zx80Machine.FrameCycles, CancellationToken.None);
        }
    }
}
