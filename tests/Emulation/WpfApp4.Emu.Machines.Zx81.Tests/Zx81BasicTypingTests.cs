using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Zx81.Tests;

/// <summary>
/// End-to-end BASIC on the real ROM: the text is planned through <see cref="Zx81KeyboardMap"/>,
/// pressed key by key through the matrix, and read back with
/// <see cref="Zx81ScreenText.ReadDisplayFile"/> — the display file the ROM itself builds. Covers
/// direct mode, a stored program, RUN and floating point.
/// </summary>
public sealed class Zx81BasicTypingTests
{
    private readonly ITestOutputHelper _output;

    public Zx81BasicTypingTests(ITestOutputHelper output) => _output = output;

    [LocalZx81Fact]
    public void DirectMode_Print_ShowsTheText()
    {
        BuiltMachine built = Boot();

        Type(built, "PRINT \"HELLO\"\n");
        RunFrames(built, 20);

        Assert.Contains("HELLO", DisplayScreen(built), StringComparison.Ordinal);
        Assert.Contains("HELLO", Screen(built), StringComparison.Ordinal);
    }

    [LocalZx81Fact]
    public void Program_Run_ShowsTheText()
    {
        BuiltMachine built = Boot();

        Type(built, "10 PRINT \"HELLO\"\n");
        RunFrames(built, 20);

        Type(built, "LIST\n");
        RunFrames(built, 20);
        Assert.Contains("HELLO", DisplayScreen(built), StringComparison.Ordinal);
        Assert.Contains("HELLO", Screen(built), StringComparison.Ordinal);

        Type(built, "RUN\n");
        RunFrames(built, 20);
        string screen = Screen(built);
        _output.WriteLine(screen);
        Assert.Contains("HELLO", DisplayScreen(built), StringComparison.Ordinal);
        Assert.Contains("HELLO", screen, StringComparison.Ordinal);
    }

    [LocalZx81Fact]
    public void Program_Run_ComputesFloatingPoint()
    {
        BuiltMachine built = Boot();

        Type(built, "10 PRINT 1/3\n");
        RunFrames(built, 20);
        Type(built, "RUN\n");
        RunFrames(built, 20);

        // The ZX81's five-byte floating point prints 1/3 as 0.33333333.
        Assert.Contains("0.33333333", DisplayScreen(built), StringComparison.Ordinal);
        Assert.Contains("0.33333333", Screen(built), StringComparison.Ordinal);
    }

    [LocalZx81Fact]
    public void FullScreenRedraw_UpdatesZx81DisplayAcrossFrames()
    {
        BuiltMachine built = Boot();
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        var frame = new uint[Zx81Display.Width * Zx81Display.Height];

        long bootVersion = bus.Display.CopyFrameTo(frame);
        Assert.Contains("K", Zx81ScreenText.Read(frame, bus.Rom), StringComparison.Ordinal);

        // Frame 1: multi-line program LIST + RUN reaches Zx81Display (including row 0).
        Type(built, "10 PRINT \"ALPHA\"\n");
        RunFrames(built, 20);
        Type(built, "20 PRINT \"BETA\"\n");
        RunFrames(built, 20);
        Type(built, "LIST\n");
        RunFrames(built, 20);

        long listVersion = bus.Display.CopyFrameTo(frame);
        string listText = Zx81ScreenText.Read(frame, bus.Rom);
        Assert.True(listVersion > bootVersion);
        Assert.Contains("ALPHA", listText, StringComparison.Ordinal);
        Assert.Contains("BETA", listText, StringComparison.Ordinal);

        Type(built, "RUN\n");
        RunFrames(built, 20);
        long runVersion = bus.Display.CopyFrameTo(frame);
        string[] runLines = Zx81ScreenText.Decode(frame, bus.Rom);
        Assert.True(runVersion > listVersion);
        Assert.Equal("ALPHA", runLines[0]);
        Assert.Equal("BETA", runLines[1]);

        // Frame 2: CLS clears previous lines and a subsequent PRINT updates row 0 in Zx81Display.
        Type(built, "CLS\n");
        RunFrames(built, 20);
        long clsVersion = bus.Display.CopyFrameTo(frame);
        string clsText = Zx81ScreenText.Read(frame, bus.Rom);
        Assert.True(clsVersion > runVersion);
        Assert.DoesNotContain("ALPHA", clsText, StringComparison.Ordinal);
        Assert.DoesNotContain("BETA", clsText, StringComparison.Ordinal);

        Type(built, "PRINT \"GAMMA\"\n");
        RunFrames(built, 20);
        long nextVersion = bus.Display.CopyFrameTo(frame);
        string[] nextLines = Zx81ScreenText.Decode(frame, bus.Rom);
        Assert.True(nextVersion > clsVersion);
        Assert.Equal("GAMMA", nextLines[0]);
    }

    private static BuiltMachine Boot()
    {
        BuiltMachine built = Zx81Machine.Create(File.ReadAllBytes(LocalZx81Rom.Find()!));
        RunFrames(built, 20);
        return built;
    }

    private static void Type(BuiltMachine built, string text)
    {
        Assert.True(Zx81KeyboardMap.TryPlan(text, out List<Zx81KeyStroke> plan), text);
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        foreach (Zx81KeyStroke stroke in plan)
        {
            if (stroke.Shift)
            {
                bus.Keyboard.SetKey(Zx81KeyboardMap.ShiftRow, Zx81KeyboardMap.ShiftColumn, pressed: true);
            }

            bus.Keyboard.SetKey(stroke.Row, stroke.Column, pressed: true);
            RunFrames(built, 2);
            bus.Keyboard.SetKey(stroke.Row, stroke.Column, pressed: false);
            if (stroke.Shift)
            {
                bus.Keyboard.SetKey(Zx81KeyboardMap.ShiftRow, Zx81KeyboardMap.ShiftColumn, pressed: false);
            }

            // The ZX81 redraws the whole edit line after every accepted key; a key arriving while
            // it is still drawing is lost, so each press gets room to settle.
            RunFrames(built, 8);
        }
    }

    private static string Screen(BuiltMachine built) =>
        Zx81ScreenText.ReadDisplayFile(Zx81TestMachine.Bus(built));

    private static string DisplayScreen(BuiltMachine built)
    {
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        var frame = new uint[Zx81Display.Width * Zx81Display.Height];
        _ = bus.Display.CopyFrameTo(frame);
        return Zx81ScreenText.Read(frame, bus.Rom);
    }

    private static void RunFrames(BuiltMachine built, int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            _ = built.Machine.Run(Zx81Machine.FrameCycles, CancellationToken.None);
        }
    }
}
