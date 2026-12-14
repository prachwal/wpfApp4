using System.Globalization;
using System.Text;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Zx81.Tests;

/// <summary>
/// Measures the ZX81 keyboard legend off the real ROM: each matrix key is pressed on a fresh boot
/// (and again with CAPS SHIFT) and the edit line is read back off the screen through the ROM's own
/// font. The printed table is what <see cref="Zx81KeyboardMap"/> is built from.
/// </summary>
public sealed class Zx81KeyboardExtractionTests
{
    private readonly ITestOutputHelper _output;

    public Zx81KeyboardExtractionTests(ITestOutputHelper output) => _output = output;

    private static readonly uint[] Frame = new uint[256 * 192];

    /// <summary>Every matrix position with its physical key label (the Sinclair layout).</summary>
    public static readonly (int Row, int Col, string Label)[] Keys =
    [
        (0, 1, "Z"), (0, 2, "X"), (0, 3, "C"), (0, 4, "V"),
        (1, 0, "A"), (1, 1, "S"), (1, 2, "D"), (1, 3, "F"), (1, 4, "G"),
        (2, 0, "Q"), (2, 1, "W"), (2, 2, "E"), (2, 3, "R"), (2, 4, "T"),
        (3, 0, "1"), (3, 1, "2"), (3, 2, "3"), (3, 3, "4"), (3, 4, "5"),
        (4, 0, "0"), (4, 1, "9"), (4, 2, "8"), (4, 3, "7"), (4, 4, "6"),
        (5, 0, "P"), (5, 1, "O"), (5, 2, "I"), (5, 3, "U"), (5, 4, "Y"),
        (6, 1, "L"), (6, 2, "K"), (6, 3, "J"), (6, 4, "H"),
        (7, 0, "SPACE"), (7, 1, "PERIOD"), (7, 2, "M"), (7, 3, "N"), (7, 4, "B"),
    ];

    [Fact]
    public void ToKeycaps_CoversEveryMatrixPositionOnce()
    {
        IReadOnlyList<Zx81Keycap> keycaps = Zx81KeyboardMap.ToKeycaps();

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
        Dictionary<(byte Row, byte Column), Zx81Keycap> keycaps =
            Zx81KeyboardMap.ToKeycaps().ToDictionary(keycap => (keycap.Row, keycap.Column));

        Assert.Equal("PRINT", keycaps[(5, 0)].Keyword);
        Assert.Equal("PLOT", keycaps[(2, 0)].Keyword);
        Assert.Equal("LIST", keycaps[(6, 2)].Keyword);
        Assert.Equal("K", keycaps[(6, 2)].Legend);      // the key the on-screen keyboard presses for LIST
        Assert.Equal("**", keycaps[(6, 4)].Shifted);   // SHIFT+H
        Assert.Equal(">=", keycaps[(5, 4)].Shifted);   // SHIFT+Y
        Assert.Equal("P", keycaps[(5, 0)].Legend);
    }

    [LocalZx81Fact]
    public void Dump_KeyLegends()
    {
        var sb = new StringBuilder();
        foreach ((int row, int col, string label) in Keys)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"({row},{col}) {label}: [{PressAndRead(row, col, shift: false)}]");
        }

        _output.WriteLine(sb.ToString());
    }

    [LocalZx81Fact]
    public void Dump_ShiftedKeyLegends()
    {
        var sb = new StringBuilder();
        foreach ((int row, int col, string label) in Keys)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"SHIFT+({row},{col}) {label}: [{PressAndRead(row, col, shift: true)}]");
        }

        _output.WriteLine(sb.ToString());
    }

    private static string PressAndRead(int row, int col, bool shift)
    {
        BuiltMachine built = Zx81Machine.Create(File.ReadAllBytes(LocalZx81Rom.Find()!));
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        RunFrames(built, 20);

        if (shift)
        {
            bus.Keyboard.SetKey(0, 0, pressed: true);
            RunFrames(built, 2);
        }

        bus.Keyboard.SetKey(row, col, pressed: true);
        RunFrames(built, 4);
        bus.Keyboard.SetKey(row, col, pressed: false);
        if (shift)
        {
            bus.Keyboard.SetKey(0, 0, pressed: false);
        }

        RunFrames(built, 8);
        _ = bus.Display.CopyFrameTo(Frame);
        string[] lines = Zx81ScreenText.Decode(Frame, bus.Rom);
        for (int i = lines.Length - 1; i >= 0; i--)
        {
            if (lines[i].Length > 0)
            {
                return lines[i];
            }
        }

        return string.Empty;
    }

    private static void RunFrames(BuiltMachine built, int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            _ = built.Machine.Run(Zx81Machine.FrameCycles, CancellationToken.None);
        }
    }
}
