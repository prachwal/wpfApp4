using System.Text;
using WpfApp4.Terminal.Parsing;
using WpfApp4.Terminal.Screen;
using WpfApp4.Terminal.SetUp;
using WpfApp4.Terminal.Tests.Vectors;

namespace WpfApp4.Terminal.Tests.Parsing;

public sealed class EmulatorCoreTests
{
    [Fact]
    public void Print_ShouldWrapOnlyWhenAutoWrapIsEnabled()
    {
        // Arrange
        var harness = new TerminalHarness();
        harness.Feed(Encoding.ASCII.GetBytes("\e[?7h"));
        harness.Feed(Enumerable.Repeat((byte)'A', 80).ToArray());

        // Act
        harness.Feed([(byte)'B']);

        // Assert
        harness.Line(1).Should().Be(new string('A', 80));
        harness.Line(2).Should().Be("B");
        harness.CursorRow.Should().Be(2);
        harness.CursorColumn.Should().Be(2);
        harness.PendingWrap.Should().BeFalse();
    }

    [Fact]
    public void Print_ShouldOverwriteLastColumnWithoutWrapWhenDisabled()
    {
        // Arrange
        var harness = new TerminalHarness();
        byte[] input = Enumerable.Repeat((byte)'A', 80).Append((byte)'B').ToArray();
        harness.Feed(input);

        // Act / Assert
        harness.CellCharacter(1, 79).Should().Be('A');
        harness.CellCharacter(1, 80).Should().Be('B');
        harness.CursorRow.Should().Be(1);
        harness.CursorColumn.Should().Be(80);
        harness.PendingWrap.Should().BeFalse();
    }

    [Fact]
    public void Vt52SinkMethods_ShouldDispatchCommandsAndKeepAnsiIntermediatesIgnored()
    {
        // Arrange
        var screen = new ScreenModel();
        var emulator = new VtEmulator(screen, NullEmulatorEvents.Instance);
        emulator.CursorRow.Should().Be(0);
        emulator.CursorColumn.Should().Be(0);

        // Act
        emulator.EscDispatch([(byte)'$'], (byte)'A');
        emulator.CsiDispatch([], [(byte)'$'], (byte)'A', privateMarker: false);
        emulator.CsiDispatch([2], [], (byte)'l', privateMarker: true);
        emulator.Vt52Dispatch((byte)'B');
        emulator.CursorRow.Should().Be(1);
        emulator.Vt52DirectCursor(5, 5);

        // Assert
        emulator.Screen.Should().BeSameAs(screen);
        emulator.IsVt52Mode.Should().BeTrue();
        emulator.TabStops[8].Should().BeTrue();
        emulator.IsTabStop(8).Should().BeTrue();
        emulator.IsTabStop(7).Should().BeFalse();
        emulator.CursorRow.Should().Be(4);
        emulator.CursorColumn.Should().Be(4);
    }

    [Fact]
    public void KeypadNumericMode_ShouldBeSelectedByEscGreaterThan()
    {
        // Arrange
        var harness = new TerminalHarness();
        harness.Feed(Encoding.ASCII.GetBytes("\e="));
        harness.KeypadApplication.Should().BeTrue();

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("\e>"));

        // Assert
        harness.KeypadApplication.Should().BeFalse();
    }

    [Fact]
    public void StatusReports_ShouldReturnStatusAndCprUsingOriginRelativeRows()
    {
        // Arrange
        var harness = new TerminalHarness();

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("\e[5n\e[6n\e[5;10r\e[?6h\e[3;7H\e[6n"));

        // Assert
        harness.HostOutput.ToArray().Should().Equal(Encoding.ASCII.GetBytes("\e[0n\e[1;1R\e[3;7R"));
    }

    [Fact]
    public void DeviceAttributes_ShouldAnswerDaAndAnsiDecidButIgnoreUnsupportedCsiParameters()
    {
        // Arrange
        var harness = new TerminalHarness();

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("\e[c\e[0c\e[1c\eZ"));

        // Assert
        harness.HostOutput.ToArray().Should().Equal(Encoding.ASCII.GetBytes("\e[?1;2c\e[?1;2c\e[?1;2c"));
    }

    [Fact]
    public void RequestParameters_ShouldUseSettingsAndToggleUnsolicitedReporting()
    {
        // Arrange
        TerminalSettings settings = TerminalSettings.FactoryDefaults with
        {
            BitsPerCharacter = 7,
            ParityEnabled = true,
            ParitySenseEven = true,
            TransmitBaud = 1200,
            ReceiveBaud = 300
        };
        var harness = new TerminalHarness(new ScreenModel(settings.Columns), settings);

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("\e[x"));
        harness.UnsolicitedReportsEnabled.Should().BeTrue();
        harness.Feed(Encoding.ASCII.GetBytes("\e[1x"));

        // Assert
        harness.HostOutput.ToArray().Should().Equal(Encoding.ASCII.GetBytes("\e[2;5;2;64;48;1;0x\e[3;5;2;64;48;1;0x"));
        harness.UnsolicitedReportsEnabled.Should().BeFalse();
    }

    [Fact]
    public void Enq_ShouldSendConfiguredAnswerbackVerbatimAndSendNothingWhenEmpty()
    {
        // Arrange
        var empty = new TerminalHarness();
        TerminalSettings controlsSettings = TerminalSettings.FactoryDefaults with { AnswerbackMessage = "A\rB" };
        var controls = new TerminalHarness(new ScreenModel(controlsSettings.Columns), controlsSettings);
        const string maximumAnswerback = "12345678901234567890";
        TerminalSettings maximumSettings = TerminalSettings.FactoryDefaults with { AnswerbackMessage = maximumAnswerback };
        var maximum = new TerminalHarness(new ScreenModel(maximumSettings.Columns), maximumSettings);

        // Act
        empty.Feed([0x05]);
        controls.Feed([0x05]);
        maximum.Feed([0x05]);

        // Assert
        empty.HostOutput.ToArray().Should().BeEmpty();
        controls.HostOutput.ToArray().Should().Equal((byte)'A', (byte)0x0D, (byte)'B');
        maximum.HostOutput.ToArray().Should().Equal(Encoding.ASCII.GetBytes(maximumAnswerback));
    }

    [Fact]
    public void HostReports_ShouldAllocateNothingAfterWarmup()
    {
        // Arrange
        TerminalSettings settings = TerminalSettings.FactoryDefaults with { AnswerbackMessage = "12345678901234567890" };
        var emulator = new VtEmulator(new ScreenModel(), NullEmulatorEvents.Instance, settings);
        var parser = new VtParser(emulator);
        byte[] input = Encoding.ASCII.GetBytes("\e[x\x05\e[6n\e[c");
        for (int index = 0; index < 5_000; index++) parser.Feed(input);
        long before = GC.GetAllocatedBytesForCurrentThread();

        // Act
        for (int index = 0; index < 1_000; index++) parser.Feed(input);

        // Assert
        GC.GetAllocatedBytesForCurrentThread().Should().Be(before);
    }

    [Fact]
    public void Vt52Mode_ShouldSwitchParserMidFeedAndReturnToAnsi()
    {
        // Arrange
        var harness = new TerminalHarness();

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("A\e[?2l\eA\e<\e[1mB"));

        // Assert
        harness.Line(1).Should().Be("AB");
        harness.CellAttributes(1, 1).Should().Be(CellAttributes.None);
        harness.CellAttributes(1, 2).Should().Be(CellAttributes.Bold);
        harness.AnsiMode.Should().BeTrue();
    }

    [Fact]
    public void Vt52DirectCursor_ShouldKeepParserStateAcrossFeedBoundaries()
    {
        // Arrange
        var harness = new TerminalHarness();
        harness.Feed(Encoding.ASCII.GetBytes("\e[?2l\eY"));

        // Act
        harness.Feed([(byte)'%']);
        harness.Feed([(byte)'*']);

        // Assert
        harness.CursorRow.Should().Be(6);
        harness.CursorColumn.Should().Be(11);
    }

    [Fact]
    public void Vt52Home_ShouldBeAbsoluteWhenOriginModeAndMarginsAreSet()
    {
        // Arrange
        var harness = new TerminalHarness();
        harness.Feed(Encoding.ASCII.GetBytes("\e[5;10r\e[?6h\e[3;4H\e[?2l"));
        harness.CursorRow.Should().Be(7);

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("\eH"));

        // Assert
        harness.CursorRow.Should().Be(1);
        harness.CursorColumn.Should().Be(1);
        harness.TopMargin.Should().Be(5);
        harness.BottomMargin.Should().Be(10);
    }

    [Fact]
    public void Vt52DirectCursor_ShouldKeepRowOnInvalidRowAndClampColumnToLast()
    {
        // Arrange
        var harness = new TerminalHarness();
        harness.Feed(Encoding.ASCII.GetBytes("\e[5;5H\e[?2l"));

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("\eY}~"));

        // Assert
        harness.CursorRow.Should().Be(5);
        harness.CursorColumn.Should().Be(80);
    }

    [Fact]
    public void Vt52DirectCursor_ShouldCancelOnSubAndExecuteTheControl()
    {
        // Arrange
        var harness = new TerminalHarness();
        harness.Feed(Encoding.ASCII.GetBytes("\e[?2l\eY%"));

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("\u001AA"));

        // Assert
        harness.CellCharacter(1, 1).Should().Be('▒');
        harness.CellCharacter(1, 2).Should().Be('A');
        harness.CursorRow.Should().Be(1);
        harness.CursorColumn.Should().Be(3);
    }

    [Fact]
    public void Vt52Graphics_ShouldTakePriorityOverActiveG1Charset()
    {
        // Arrange
        var harness = new TerminalHarness();
        harness.Feed(Encoding.ASCII.GetBytes("\e(A\e)B\x0E\e[?2l"));

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("\eFq\eGq"));

        // Assert
        harness.CellCharacter(1, 1).Should().Be('─');
        harness.CellCharacter(1, 2).Should().Be('q');
    }

    [Fact]
    public void DesignatedDecSpecialGraphics_ShouldMapAtPrintTime()
    {
        // Arrange
        var harness = new TerminalHarness();

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("\e(0q\e(Bq"));

        // Assert
        harness.CellCharacter(1, 1).Should().Be('─');
        harness.CellCharacter(1, 2).Should().Be('q');
    }

    [Fact]
    public void DesignatedUkAndG1Charsets_ShouldMapAtPrintTime()
    {
        // Arrange
        var harness = new TerminalHarness();

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("\e(A#\e)0\x0Eq\x0F#"));

        // Assert
        harness.CellCharacter(1, 1).Should().Be('£');
        harness.CellCharacter(1, 2).Should().Be('─');
        harness.CellCharacter(1, 3).Should().Be('£');
    }

    [Fact]
    public void Reset_ShouldRestoreConfiguredNonvolatileSettings()
    {
        // Arrange
        TerminalSettings settings = TerminalSettings.FactoryDefaults with
        {
            Columns = 132,
            UseUkCharset = true,
            Wrap = true,
            ReverseScreen = true
        };
        var harness = new TerminalHarness(new ScreenModel(), settings);
        harness.Feed(Encoding.ASCII.GetBytes("\e[?3l\e[?7l\e[?5l\e(A\e[1mX"));

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("\ec#"));

        // Assert
        harness.Columns.Should().Be(132);
        harness.IsAutoWrap.Should().BeTrue();
        harness.ReverseScreen.Should().BeTrue();
        harness.G0.Should().Be(CharSet.Uk);
        harness.G1.Should().Be(CharSet.Uk);
        harness.CellCharacter(1, 1).Should().Be('£');
        harness.CellAttributes(1, 1).Should().Be(CellAttributes.None);
        harness.CursorRow.Should().Be(1);
        harness.CursorColumn.Should().Be(2);
    }

    [Fact]
    public void AlignmentTest_ShouldFillScreenAndResetLineAttributesAndMargins()
    {
        // Arrange
        var harness = new TerminalHarness();
        harness.Feed(Encoding.ASCII.GetBytes("\e[5;10r\e[8;20H\e#6"));

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("\e#8"));

        // Assert
        harness.Line(1).Should().Be(new string('E', 80));
        harness.Line(24).Should().Be(new string('E', 80));
        harness.LineAttribute(1).Should().Be(LineAttribute.SingleWidth);
        harness.TopMargin.Should().Be(1);
        harness.BottomMargin.Should().Be(24);
        harness.CursorRow.Should().Be(1);
        harness.CursorColumn.Should().Be(1);
    }

    [Fact]
    public void DoubleWidthLineAttribute_ShouldClearHiddenHalfAndClampCursor()
    {
        // Arrange
        var harness = new TerminalHarness();
        harness.Feed(Encoding.ASCII.GetBytes("\e[1;70H X"));

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("\e#6"));

        // Assert
        harness.LineAttribute(1).Should().Be(LineAttribute.DoubleWidth);
        harness.CellCharacter(1, 41).Should().Be(' ');
        harness.CursorColumn.Should().Be(40);
    }

    [Fact]
    public void SaveAndRestoreCursor_ShouldRestorePositionAttributesAndCharacterSets()
    {
        // Arrange
        var harness = new TerminalHarness();

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("\e(0\e[5;10H\e[1m\e7\e[H\e(B\e[0m\e8q"));

        // Assert
        harness.CellCharacter(5, 10).Should().Be('─');
        harness.CellAttributes(5, 10).Should().Be(CellAttributes.Bold);
        harness.CursorRow.Should().Be(5);
        harness.CursorColumn.Should().Be(11);
        harness.G0.Should().Be(CharSet.DecSpecialGraphics);
    }

    [Fact]
    public void RestoreCursor_ShouldClearPendingWrapWhenDoubleWidthRowTruncatesSavedColumn()
    {
        // Arrange
        var harness = new TerminalHarness();
        harness.Feed(Encoding.ASCII.GetBytes("\e[?7h\e[1;80HA\e7"));
        harness.PendingWrap.Should().BeTrue();

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("\e#6\e8"));

        // Assert
        harness.CursorColumn.Should().Be(40);
        harness.PendingWrap.Should().BeFalse();
    }

    [Fact]
    public void PrivateModes_ShouldUpdateTerminalFlagsAndDECCOLMShouldResetScreen()
    {
        // Arrange
        var harness = new TerminalHarness();
        harness.Feed(Encoding.ASCII.GetBytes("X\e[?1;4;5;8;9;18;19h\e="));

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("\e[?3h"));

        // Assert
        harness.Columns.Should().Be(132);
        harness.Line(1).Should().BeEmpty();
        harness.ApplicationCursorKeys.Should().BeTrue();
        harness.SmoothScroll.Should().BeTrue();
        harness.ReverseScreen.Should().BeTrue();
        harness.AutoRepeat.Should().BeTrue();
        harness.Interlace.Should().BeTrue();
        harness.PrinterFormFeed.Should().BeTrue();
        harness.PrinterExtent.Should().BeTrue();
        harness.KeypadApplication.Should().BeTrue();
    }

    [Fact]
    public void DoubleWidthRows_ShouldUseHalfWidthAndClampCursorAfterVerticalMove()
    {
        // Arrange
        var screen = new ScreenModel();
        screen.SetLineAttribute(0, LineAttribute.DoubleWidth);
        screen.SetLineAttribute(1, LineAttribute.DoubleHeightTop);
        var harness = new TerminalHarness(screen);
        harness.Feed(Encoding.ASCII.GetBytes("\e[?7h"));
        harness.Feed(Enumerable.Repeat((byte)'A', 40).ToArray());
        harness.PendingWrap.Should().BeTrue();
        harness.CursorColumn.Should().Be(40);

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("\e[1;80H\e[B"));

        // Assert
        harness.CursorRow.Should().Be(2);
        harness.CursorColumn.Should().Be(40);
        harness.PendingWrap.Should().BeFalse();
    }

    [Fact]
    public void UnsupportedEraseModes_ShouldLeavePendingWrapUnchanged()
    {
        // Arrange
        var harness = new TerminalHarness();
        harness.Feed(Encoding.ASCII.GetBytes("\e[?7h"));
        harness.Feed(Enumerable.Repeat((byte)'A', 80).ToArray());
        harness.PendingWrap.Should().BeTrue();

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("\e[3J\e[3K"));

        // Assert
        harness.PendingWrap.Should().BeTrue();
        harness.CellCharacter(1, 80).Should().Be('A');
    }

    [Fact]
    public void ScrollAtBottomMargin_ShouldMoveRowsAndKeepCursorAtMargin()
    {
        // Arrange
        var harness = new TerminalHarness();
        harness.Feed(Encoding.ASCII.GetBytes("A\r\nB\r\nC\e[2;3r\e[3;1H"));

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("\eD"));

        // Assert
        harness.Line(1).Should().Be("A");
        harness.Line(2).Should().Be("C");
        harness.Line(3).Should().BeEmpty();
        harness.Line(4).Should().BeEmpty();
        harness.CursorRow.Should().Be(3);
        harness.TopMargin.Should().Be(2);
        harness.BottomMargin.Should().Be(3);
        harness.ScrolledLines.Should().Be(1);
    }

    [Fact]
    public void ReverseIndexAtTopMargin_ShouldScrollRegionDown()
    {
        // Arrange
        var harness = new TerminalHarness();
        harness.Feed(Encoding.ASCII.GetBytes("A\r\nB\r\nC\e[2;3r\e[2;1H"));

        // Act
        harness.Feed(Encoding.ASCII.GetBytes("\eM"));

        // Assert
        harness.Line(1).Should().Be("A");
        harness.Line(2).Should().BeEmpty();
        harness.Line(3).Should().Be("B");
        harness.Line(4).Should().BeEmpty();
        harness.CursorRow.Should().Be(2);
        harness.ScrolledLines.Should().Be(1);
    }

    [Fact]
    public void EraseDisplay_ShouldClearAttributesAndOnlyResetFullyErasedRows()
    {
        // Arrange
        var harness = new TerminalHarness();
        harness.Feed(Encoding.ASCII.GetBytes("\e[7mABCDE\e[2;2H\e[0J"));

        // Act / Assert
        harness.CellCharacter(1, 1).Should().Be('A');
        harness.CellAttributes(1, 1).Should().Be(CellAttributes.Reverse);
        harness.CellCharacter(2, 2).Should().Be(' ');
        harness.CellAttributes(2, 2).Should().Be(CellAttributes.None);
        harness.CursorRow.Should().Be(2);
        harness.CursorColumn.Should().Be(2);
        harness.CurrentAttributes.Should().Be(CellAttributes.Reverse);
    }

    [Fact]
    public void Erase_ShouldClearPhysicalWidthWhenDoubleWidthRowsAreFullyErased()
    {
        // Arrange
        var ed0Screen = DoubleWidthScreen((byte)'X');
        var ed1Screen = DoubleWidthScreen((byte)'Y');
        var el0Screen = DoubleWidthScreen((byte)'Z');
        var el2Screen = DoubleWidthScreen((byte)'W');
        var ed0Harness = new TerminalHarness(ed0Screen);
        var ed1Harness = new TerminalHarness(ed1Screen);
        var el0Harness = new TerminalHarness(el0Screen);
        var el2Harness = new TerminalHarness(el2Screen);

        // Act
        ed0Harness.Feed(Encoding.ASCII.GetBytes("\e[1;1H\e[J"));
        ed1Harness.Feed(Encoding.ASCII.GetBytes("\e[1;40H\e[1J"));
        el0Harness.Feed(Encoding.ASCII.GetBytes("\e[1;1H\e[0K"));
        el2Harness.Feed(Encoding.ASCII.GetBytes("\e[1;1H\e[2K"));

        // Assert
        ed0Screen[0, 60].Should().Be(Cell.Blank);
        ed0Screen.GetLineAttribute(0).Should().Be(LineAttribute.SingleWidth);
        ed1Screen[0, 60].Should().Be(Cell.Blank);
        ed1Screen.GetLineAttribute(0).Should().Be(LineAttribute.SingleWidth);
        el0Screen[0, 60].Should().Be(Cell.Blank);
        el0Screen.GetLineAttribute(0).Should().Be(LineAttribute.DoubleWidth);
        el2Screen[0, 60].Should().Be(Cell.Blank);
        el2Screen.GetLineAttribute(0).Should().Be(LineAttribute.DoubleWidth);
    }

    [Fact]
    public void ModeChanged_ShouldObserveUpdatedNewLineMode()
    {
        // Arrange
        var screen = new ScreenModel();
        var events = new ModeObserver();
        var emulator = new VtEmulator(screen, events);
        events.ReadNewLineMode = () => emulator.NewLineMode;
        var parser = new VtParser(emulator);

        // Act
        parser.Feed(Encoding.ASCII.GetBytes("\e[20h"));

        // Assert
        events.LastObservedMode.Should().BeTrue();
        events.ChangeCount.Should().Be(1);
    }

    [Fact]
    public void TabStops_ShouldSupportSetClearAndDefaultStops()
    {
        // Arrange
        var harness = new TerminalHarness();
        harness.Feed(Encoding.ASCII.GetBytes("\e[1;5H\eH\e[1;5H\e[0g\r\tX"));

        // Act / Assert
        harness.CellCharacter(1, 9).Should().Be('X');
        harness.CursorColumn.Should().Be(10);
    }

    [Fact]
    public void Bell_ShouldCountEachControlCharacter()
    {
        // Arrange
        var harness = new TerminalHarness();

        // Act
        harness.Feed([0x07, 0x07, 0x07]);

        // Assert
        harness.BellCount.Should().Be(3);
    }

    [Fact]
    public void PrintAndLineFeed_ShouldAllocateNothingAfterWarmup()
    {
        // Arrange
        var screen = new ScreenModel();
        var emulator = new VtEmulator(screen, NullEmulatorEvents.Instance);
        for (int index = 0; index < 5_000; index++)
        {
            emulator.Print((byte)'A');
            emulator.Execute(0x0A);
        }
        long before = GC.GetAllocatedBytesForCurrentThread();

        // Act
        for (int index = 0; index < 1000; index++)
        {
            emulator.Print((byte)'A');
            emulator.Execute(0x0A);
        }

        // Assert
        GC.GetAllocatedBytesForCurrentThread().Should().Be(before);
    }

    [Fact]
    public void RandomValidControlStream_ShouldKeepCursorAndMarginsInBounds()
    {
        // Arrange
        var random = new Random(0x05A);
        var harness = new TerminalHarness();
        byte[][] operations =
        [
            Encoding.ASCII.GetBytes("A"), [0x08], [0x09], [0x0A], [0x0D],
            Encoding.ASCII.GetBytes("\e[A"), Encoding.ASCII.GetBytes("\e[B"),
            Encoding.ASCII.GetBytes("\e[C"), Encoding.ASCII.GetBytes("\e[D"),
            Encoding.ASCII.GetBytes("\e[2;20H"), Encoding.ASCII.GetBytes("\eD"), Encoding.ASCII.GetBytes("\eM"),
            Encoding.ASCII.GetBytes("\e[2;20r"), Encoding.ASCII.GetBytes("\e[?6h"), Encoding.ASCII.GetBytes("\e[?6l"),
            Encoding.ASCII.GetBytes("\e[?7h"), Encoding.ASCII.GetBytes("\e[?7l")
        ];

        // Act / Assert
        for (int index = 0; index < 50_000; index++)
        {
            harness.Feed(operations[random.Next(operations.Length)]);
            harness.CursorRow.Should().BeInRange(1, 24);
            harness.CursorColumn.Should().BeInRange(1, harness.Columns);
            harness.Columns.Should().BeOneOf(80, 132);
            harness.TopMargin.Should().BeInRange(1, 23);
            harness.BottomMargin.Should().BeInRange(harness.TopMargin + 1, 24);
            if (harness.IsOriginMode) harness.CursorRow.Should().BeInRange(harness.TopMargin, harness.BottomMargin);
        }
    }

    private sealed class NullEmulatorEvents : IEmulatorEvents
    {
        internal static readonly NullEmulatorEvents Instance = new();
        public void Bell() { }
        public void HostOutput(ReadOnlySpan<byte> data) { }
        public void ModeChanged() { }
        public void Scrolled(int lines) { }
    }

    private static ScreenModel DoubleWidthScreen(byte hiddenCell)
    {
        var screen = new ScreenModel();
        screen.SetLineAttribute(0, LineAttribute.DoubleWidth);
        screen[0, 60] = new Cell(hiddenCell, CharSet.UsAscii, CellAttributes.Bold);
        return screen;
    }

    private sealed class ModeObserver : IEmulatorEvents
    {
        internal Func<bool>? ReadNewLineMode { get; set; }
        internal bool LastObservedMode { get; private set; }
        internal int ChangeCount { get; private set; }

        public void Bell() { }
        public void HostOutput(ReadOnlySpan<byte> data) { }
        public void ModeChanged()
        {
            ChangeCount++;
            LastObservedMode = ReadNewLineMode!();
        }
        public void Scrolled(int lines) { }
    }
}
