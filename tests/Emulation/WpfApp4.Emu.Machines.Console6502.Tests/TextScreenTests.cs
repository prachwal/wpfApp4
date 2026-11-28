using WpfApp4.Emu.Abstractions.Terminal;
namespace WpfApp4.Emu.Machines.Console6502.Tests;

public sealed class TextScreenTests
{
    private static TextScreen Written(string text)
    {
        TextScreen screen = new();
        foreach (char c in text)
        {
            screen.Write((byte)c);
        }

        return screen;
    }

    [Fact]
    public void HandlesCarriageReturnLineFeedAndBackspace()
    {
        TextScreen screen = Written("AB\r\nCD\bE\rF");
        Assert.Equal(["AB", "FE"], screen.ReadText().Split('\n'));
        Assert.Equal((1, 1), (screen.CursorColumn, screen.CursorRow));
    }

    [Fact]
    public void WrapsAtColumn80AndScrollsAfterRow25()
    {
        TextScreen screen = Written(new string('x', 81));
        Assert.Equal((1, 1), (screen.CursorColumn, screen.CursorRow));

        screen = Written(string.Concat(Enumerable.Range(0, 26).Select(i => $"L{i}\r\n")));
        string[] lines = screen.ReadText().Split('\n');
        Assert.Equal("L2", lines[0]);
        Assert.Equal("L25", lines[^1]);
        Assert.Equal(TextScreen.Rows - 1, screen.CursorRow);
    }

    [Fact]
    public void IgnoresOtherControlCharacters() => Assert.Equal("AB", Written("A\u0007\u0000B").ReadText());

    [Fact]
    public void RestoreRejectsInvalidDataAndKeepsContent()
    {
        TextScreen screen = Written("KEEP");
        Assert.Throws<ArgumentException>(() => screen.Restore(new byte[10], 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => screen.Restore(new byte[TextScreen.Columns * TextScreen.Rows], 80, 0));
        Assert.Equal("KEEP", screen.ReadText());
    }

    [Fact]
    public void DebuggerPeekDoesNotConsumeConsoleInput()
    {
        Console6502Machine machine = Console6502Machine.Create();
        Assert.True(machine.Console.TryEnqueueInput((byte)'Q'));

        Assert.Equal(0, machine.Peek(0xD000));
        Assert.Equal(0, machine.Peek(0xD001));
        Assert.Equal(0x4C, machine.Peek(0xE034));

        Assert.True(machine.Console.HasInput);
    }
}
