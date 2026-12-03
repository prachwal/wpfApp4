using System.Text;
using WpfApp4.Terminal;
using WpfApp4.Terminal.Keyboard;
using WpfApp4.Terminal.Screen;
using WpfApp4.Terminal.SetUp;

namespace WpfApp4.Terminal.Tests;

public sealed class Vt100TerminalTests
{
    private static byte[] Bytes(string text) => Encoding.ASCII.GetBytes(text);

    [Fact]
    public void Feed_PrintsTextOnTheScreen()
    {
        var terminal = new Vt100Terminal();

        terminal.Feed(Bytes("Hello\r\nWorld"));

        terminal.ScreenText().Should().StartWith("Hello\nWorld");
    }

    [Fact]
    public void Feed_CursorPositionReport_SendsReplyToHost()
    {
        var terminal = new Vt100Terminal();
        byte[]? reply = null;
        terminal.HostOutput += data => reply = data;

        terminal.Feed(Bytes("ab\u001B[6n"));

        Encoding.ASCII.GetString(reply!).Should().Be("\u001B[1;3R");
    }

    [Fact]
    public void Feed_ApplicationCursorMode_IsReported()
    {
        var terminal = new Vt100Terminal();

        terminal.Feed(Bytes("\u001B[?1h"));

        terminal.ApplicationCursorKeys.Should().BeTrue();
    }

    [Fact]
    public void Settings_Columns132_ChangesTheScreenWidth()
    {
        var terminal = new Vt100Terminal();

        terminal.Settings = TerminalSettings.FactoryDefaults with { Columns = 132 };

        terminal.Columns.Should().Be(132);
        var snapshot = new ScreenSnapshot();
        terminal.CopyTo(snapshot);
        snapshot.Columns.Should().Be(132);
    }

    [Fact]
    public void Version_ChangesWhenTheScreenChanges()
    {
        var terminal = new Vt100Terminal();
        var before = terminal.Version;

        terminal.Feed(Bytes("x"));

        terminal.Version.Should().BeGreaterThan(before);
    }

    [Fact]
    public void Feed_PlainText_AllocatesNothing()
    {
        var terminal = new Vt100Terminal();
        byte[] text = Encoding.ASCII.GetBytes(new string('x', 4096));
        terminal.Feed(text);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10; i++)
        {
            terminal.Feed(text);
        }

        (GC.GetAllocatedBytesForCurrentThread() - before).Should().BeLessThan(1024);
    }

    [Fact]
    public void Bell_RaisesEvent()
    {
        var terminal = new Vt100Terminal();
        var rang = false;
        terminal.Bell += () => rang = true;

        terminal.Feed([0x07]);

        rang.Should().BeTrue();
    }
}

public sealed class VtKeyEncoderTests
{
    private static string Encode(VtKey key, VtKeyModes modes)
    {
        Span<byte> buffer = stackalloc byte[VtKeyEncoder.MaxSequenceLength];
        int length = VtKeyEncoder.Encode(key, modes, buffer);
        return Encoding.ASCII.GetString(buffer[..length]);
    }

    [Theory]
    [InlineData(VtKey.Up, "\u001B[A", "\u001BOA")]
    [InlineData(VtKey.Left, "\u001B[D", "\u001BOD")]
    public void Arrows_UseCursorModeToChooseTheSequence(VtKey key, string normal, string application)
    {
        Encode(key, new VtKeyModes(ApplicationCursor: false, KeypadApplication: false, NewLine: false)).Should().Be(normal);
        Encode(key, new VtKeyModes(ApplicationCursor: true, KeypadApplication: false, NewLine: false)).Should().Be(application);
    }

    [Theory]
    [InlineData(VtKey.Pf1, "\u001BOP")]
    [InlineData(VtKey.Pf4, "\u001BOS")]
    public void PfKeys_SendSs3Sequences(VtKey key, string expected) =>
        Encode(key, default).Should().Be(expected);

    [Fact]
    public void Keypad_NumericAndApplicationModes()
    {
        Encode(VtKey.Keypad5, new VtKeyModes(false, KeypadApplication: false, false)).Should().Be("5");
        Encode(VtKey.Keypad5, new VtKeyModes(false, KeypadApplication: true, false)).Should().Be("\u001BOu");
    }

    [Fact]
    public void Enter_SendsCrOrCrLfInNewLineMode()
    {
        Encode(VtKey.Enter, default).Should().Be("\r");
        Encode(VtKey.Enter, new VtKeyModes(false, false, NewLine: true)).Should().Be("\r\n");
    }

    [Fact]
    public void Backspace_SendsDelOrBsBySetting()
    {
        Encode(VtKey.Backspace, new VtKeyModes(false, false, false, BackspaceSendsDelete: true)).Should().Be("\u007F");
        Encode(VtKey.Backspace, new VtKeyModes(false, false, false, BackspaceSendsDelete: false)).Should().Be("\b");
    }

    [Fact]
    public void Encode_ReturnsZeroWhenBufferIsTooSmall()
    {
        Span<byte> buffer = stackalloc byte[2];

        VtKeyEncoder.Encode(VtKey.Pf1, default, buffer).Should().Be(0);
    }

    [Theory]
    [InlineData('a', 0x01)]
    [InlineData('C', 0x03)]
    [InlineData('z', 0x1A)]
    [InlineData('[', 0x1B)]
    [InlineData('?', 0x7F)]
    [InlineData(' ', 0x00)]
    public void EncodeControl_MapsCtrlCodes(char ch, byte expected)
    {
        Span<byte> buffer = stackalloc byte[1];

        VtKeyEncoder.EncodeControl(ch, buffer).Should().Be(1);
        buffer[0].Should().Be(expected);
    }

    [Fact]
    public void EncodeControl_RejectsLettersWithoutCode()
    {
        Span<byte> buffer = stackalloc byte[1];

        VtKeyEncoder.EncodeControl('1', buffer).Should().Be(0);
    }

    [Fact]
    public void EncodeText_MapsNewLineToCrAndNonAsciiToQuestionMark()
    {
        Span<byte> buffer = stackalloc byte[8];

        int count = VtKeyEncoder.EncodeText("a\nżb", buffer);

        Encoding.ASCII.GetString(buffer[..count]).Should().Be("a\r?b");
    }
}
