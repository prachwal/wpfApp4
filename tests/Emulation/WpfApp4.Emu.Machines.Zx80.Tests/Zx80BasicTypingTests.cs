using System.Globalization;
using System.Text;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.Zx80.Tests;

/// <summary>
/// End-to-end BASIC on the real ROM: the text is planned through <see cref="Zx80KeyboardMap"/>,
/// pressed key by key through the matrix, and read back off the screen with
/// <see cref="Zx80ScreenText"/>. Covers direct mode, a stored program and RUN.
/// </summary>
public sealed class Zx80BasicTypingTests
{
    private readonly ITestOutputHelper _output;

    public Zx80BasicTypingTests(ITestOutputHelper output) => _output = output;


    [LocalZx80Fact]
    public void DirectMode_Print_ShowsTheText()
    {
        BuiltMachine built = Boot();
        var sb = new StringBuilder();

        Type(built, "PRINT \"HELLO\"\n");
        RunFrames(built, 4);
        DumpScreen(sb, built, "after PRINT \"HELLO\"");
        _output.WriteLine(sb.ToString());

        Assert.Contains("HELLO", Screen(built), StringComparison.Ordinal);
    }

    [LocalZx80Fact]
    public void Program_Run_ShowsTheText()
    {
        BuiltMachine built = Boot();
        var sb = new StringBuilder();

        Type(built, "10 PRINT \"HELLO\"\n");
        RunFrames(built, 4);
        DumpScreen(sb, built, "line stored");

        Type(built, "LIST\n");
        RunFrames(built, 4);
        DumpScreen(sb, built, "after LIST");
        Assert.Contains("HELLO", Screen(built), StringComparison.Ordinal);

        Type(built, "RUN\n");
        RunFrames(built, 6);
        DumpScreen(sb, built, "after RUN");
        _output.WriteLine(sb.ToString());

        Assert.Contains("HELLO", Screen(built), StringComparison.Ordinal);
    }

    [LocalZx80Fact]
    public void Program_Run_ComputesArithmetic()
    {
        BuiltMachine built = Boot();

        Type(built, "10 PRINT 6*7\n");
        RunFrames(built, 4);
        Type(built, "RUN\n");
        RunFrames(built, 6);

        Assert.Contains("42", Screen(built), StringComparison.Ordinal);
    }

    private static BuiltMachine Boot()
    {
        BuiltMachine built = Zx80Machine.Create(File.ReadAllBytes(LocalZx80Rom.Find()!));
        RunFrames(built, 20);
        return built;
    }

    private static void Type(BuiltMachine built, string text)
    {
        Assert.True(Zx80KeyboardMap.TryPlan(text, out List<Zx80KeyStroke> plan), text);
        Zx80Bus bus = Zx80TestMachine.Bus(built);
        foreach (Zx80KeyStroke stroke in plan)
        {
            if (stroke.Shift)
            {
                bus.Keyboard.SetKey(Zx80KeyboardMap.ShiftRow, Zx80KeyboardMap.ShiftColumn, pressed: true);
            }

            bus.Keyboard.SetKey(stroke.Row, stroke.Column, pressed: true);
            RunFrames(built, 3);
            bus.Keyboard.SetKey(stroke.Row, stroke.Column, pressed: false);
            if (stroke.Shift)
            {
                bus.Keyboard.SetKey(Zx80KeyboardMap.ShiftRow, Zx80KeyboardMap.ShiftColumn, pressed: false);
            }

            RunFrames(built, 3);
        }
    }

    private static string Screen(BuiltMachine built)
    {
        return Zx80ScreenText.ReadDisplayFile(Zx80TestMachine.Bus(built));
    }

    private static void DumpScreen(StringBuilder sb, BuiltMachine built, string label)
    {
        string[] lines = Screen(built).Split('\n');
        sb.AppendLine(label + ":");
        for (int row = 0; row < lines.Length; row++)
        {
            if (lines[row].Length > 0)
            {
                sb.Append(CultureInfo.InvariantCulture, $"  {row,2}: [{lines[row]}]");
                sb.AppendLine();
            }
        }
    }

    private static void RunFrames(BuiltMachine built, int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            _ = built.Machine.Run(Zx80Machine.FrameCycles, CancellationToken.None);
        }
    }
}
