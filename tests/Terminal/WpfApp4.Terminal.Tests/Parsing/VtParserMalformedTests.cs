using System.Text;
using WpfApp4.Terminal.Parsing;
using WpfApp4.Terminal.Screen;
using WpfApp4.Terminal.Tests.Vectors;

namespace WpfApp4.Terminal.Tests.Parsing;

public sealed class VtParserMalformedTests
{
    [Fact]
    public void Feed_ShouldRestartSequence_WhenEscapeArrivesInsideCsi()
    {
        var sink = new VtParserTests.RecordingSink();
        var parser = new VtParser(sink);

        parser.Feed("\u001b[1\u001b[2m"u8);

        sink.Events.Should().Equal("E:CSI:m:[2]:False");
    }

    [Fact]
    public void Feed_ShouldIgnoreWholeSequence_WhenColonSubParameterAppears()
    {
        var sink = new VtParserTests.RecordingSink();
        var parser = new VtParser(sink);

        parser.Feed("\u001b[38:5:1mA\u001b[1m"u8);

        sink.Events.Should().Equal("P:65", "E:CSI:m:[1]:False");
    }

    [Fact]
    public void Feed_ShouldDropNulAndDelete_WhenTheyAppearInsideCsi()
    {
        var sink = new VtParserTests.RecordingSink();
        var parser = new VtParser(sink);

        parser.Feed(new byte[] { 0x1B, (byte)'[', (byte)'1', 0x00, (byte)';', (byte)'2', 0x7F, (byte)'m' });

        sink.Events.Should().Equal("E:CSI:m:[1,2]:False");
    }

    [Fact]
    public void Feed_ShouldKeepPartialSequence_WhenItIsSplitAcrossFeeds()
    {
        var sink = new VtParserTests.RecordingSink();
        var parser = new VtParser(sink);

        parser.Feed("\u001b[1"u8);
        parser.Feed("2;3H"u8);

        sink.Events.Should().Equal("E:CSI:H:[12,3]:False");
    }

    [Fact]
    public void Feed_ShouldCancelTruncatedSequence_WhenCanOrSubArrives()
    {
        var sink = new VtParserTests.RecordingSink();
        var parser = new VtParser(sink);

        parser.Feed("\u001b[1;2\u0018A\u001b[3\u001aB"u8);

        sink.Events.Should().Equal("C:24", "P:65", "C:26", "P:66");
    }

    [Fact]
    public void Reset_ShouldDropTruncatedEscape_WhenInputContinuesLater()
    {
        var sink = new VtParserTests.RecordingSink();
        var parser = new VtParser(sink);
        parser.Feed("\u001b"u8);

        parser.Reset();
        parser.Feed("A"u8);

        sink.Events.Should().Equal("P:65");
    }

    [Fact]
    public void Feed_ShouldExecuteControlAndKeepEscapePending_WhenControlFollowsEscape()
    {
        var sink = new VtParserTests.RecordingSink();
        var parser = new VtParser(sink);

        parser.Feed("\u001b\u00077"u8);

        sink.Events.Should().Equal("C:7", "E:ESC:7");
    }

    [Fact]
    public void Feed_ShouldIgnoreCsi_WhenParameterFollowsIntermediate()
    {
        var sink = new VtParserTests.RecordingSink();
        var parser = new VtParser(sink);

        parser.Feed("\u001b[1 2mA"u8);

        sink.Events.Should().Equal("P:65");
    }

    [Fact]
    public void Feed_ShouldRecoverNextSequence_WhenPrivateMarkerIsFollowedByEscape()
    {
        var sink = new VtParserTests.RecordingSink();
        var parser = new VtParser(sink);

        parser.Feed("\u001b[<\u001b[5A"u8);

        sink.Events.Should().Equal("E:CSI:A:[5]:False");
    }

    [Fact]
    public void Feed_ShouldClearIntermediates_BetweenEscapeSequences()
    {
        var sink = new VtParserTests.RecordingSink();
        var parser = new VtParser(sink);

        parser.Feed("\u001b#8\u001b(0"u8);

        sink.Events.Should().Equal("E:ESC:#8", "E:ESC:(0");
    }

    [Fact]
    public void Feed_ShouldFinishDecAlignmentTest_WhenEscapeIsSplitAcrossFeeds()
    {
        var harness = new TerminalHarness();

        harness.Feed("\u001b#"u8);
        harness.Feed("8"u8);

        harness.Line(1).Should().Be(new string('E', harness.Columns));
        harness.Line(ScreenModel.Rows).Should().Be(new string('E', harness.Columns));
    }

    [Fact]
    public void Feed_ShouldApplyPrivateMode_WhenCsiIsSplitAcrossFeeds()
    {
        var harness = new TerminalHarness();

        harness.Feed("\u001b[?7"u8);
        harness.Feed("h"u8);

        harness.IsAutoWrap.Should().BeTrue();
    }

    [Fact]
    public void Feed_ShouldClampCursor_WhenPositionParametersOverflow()
    {
        var harness = new TerminalHarness();

        harness.Feed("\u001b[99999;99999H"u8);

        harness.CursorRow.Should().Be(ScreenModel.Rows);
        harness.CursorColumn.Should().Be(harness.Columns);
    }

    [Fact]
    public void Feed_ShouldNotMoveCursor_WhenCupIsTruncatedUntilNextFeed()
    {
        var harness = new TerminalHarness();

        harness.Feed("\u001b[5;"u8);
        int rowWhileTruncated = harness.CursorRow;
        harness.Feed("1H"u8);

        rowWhileTruncated.Should().Be(1);
        harness.CursorRow.Should().Be(5);
        harness.CursorColumn.Should().Be(1);
    }

    [Fact]
    public void Feed_ShouldPrintCharacterAfterCan_WhenSequenceWasTruncated()
    {
        var harness = new TerminalHarness();

        harness.Feed("\u001b[5;1\u0018X"u8);

        harness.CellCharacter(1, 1).Should().Be('X');
        harness.CursorColumn.Should().Be(2);
    }
}
