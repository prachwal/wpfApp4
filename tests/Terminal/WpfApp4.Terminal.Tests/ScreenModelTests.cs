using WpfApp4.Terminal.Screen;

namespace WpfApp4.Terminal.Tests;

public sealed class ScreenModelTests
{
    [Fact]
    public void Constructor_ShouldFillAllCellsAndLinesWithBlankDefaults()
    {
        // Arrange
        var screen = new ScreenModel();

        // Act
        var firstCell = screen[0, 0];

        // Assert
        firstCell.Should().Be(Cell.Blank);
        screen[23, 131].Should().Be(Cell.Blank);
        screen.GetLineAttribute(0).Should().Be(LineAttribute.SingleWidth);
        screen.Columns.Should().Be(80);
    }

    [Fact]
    public void Indexer_ShouldReadAndWriteMaxColumnsInEitherMode()
    {
        // Arrange
        var screen = new ScreenModel();
        var value = new Cell((byte)'X', CharSet.UsAscii, CellAttributes.Bold);

        // Act
        screen[2, 131] = value;

        // Assert
        screen[2, 131].Should().Be(value);
        screen.SetColumns(132);
        screen[2, 131].Should().Be(value);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(24, 0)]
    [InlineData(0, -1)]
    [InlineData(0, 132)]
    public void Indexer_ShouldRejectOutOfBounds(int row, int col)
    {
        // Arrange
        var screen = new ScreenModel();

        // Act
        Action read = () => _ = screen[row, col];
        Action write = () => screen[row, col] = Cell.Blank;

        // Assert
        read.Should().Throw<ArgumentOutOfRangeException>();
        write.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Fill_ShouldClampColumnsAndIncrementVersionOnlyWhenChanged()
    {
        // Arrange
        var screen = new ScreenModel();
        var value = new Cell((byte)'A', CharSet.UsAscii, CellAttributes.None);

        // Act
        screen.Fill(0, -5, 1, value);

        // Assert
        screen.Version.Should().Be(1);

        // Act
        screen.Fill(0, -5, 1, value);

        // Assert
        screen.Version.Should().Be(1);
        screen[0, 0].Should().Be(value);
        screen[0, 2].Should().Be(Cell.Blank);
        screen.Fill(0, 90, 100, value);
        screen.Version.Should().Be(1);
    }

    [Fact]
    public void NoOpMutations_ShouldNotIncrementVersion()
    {
        // Arrange
        var screen = new ScreenModel();
        var initialVersion = screen.Version;

        // Act
        screen[0, 0] = Cell.Blank;
        screen.SetColumns(80);
        screen.SetLineAttribute(0, LineAttribute.SingleWidth);
        screen.FillRows(0, 0, Cell.Blank, LineAttribute.SingleWidth);
        screen.CopyRow(0, 0);

        // Assert
        screen.Version.Should().Be(initialVersion);
    }

    [Fact]
    public void FillRows_ShouldFillAll132ColumnsAndLineAttributes()
    {
        // Arrange
        var screen = new ScreenModel();
        var value = new Cell((byte)'R', CharSet.UsAscii, CellAttributes.None);

        // Act
        screen.FillRows(1, 2, value, LineAttribute.DoubleWidth);

        // Assert
        screen[1, 131].Should().Be(value);
        screen[2, 131].Should().Be(value);
        screen.GetLineAttribute(1).Should().Be(LineAttribute.DoubleWidth);
        screen[0, 131].Should().Be(Cell.Blank);
    }

    [Fact]
    public void ScrollUp_ShouldMoveRegionContentsAndLineAttributes()
    {
        // Arrange
        var screen = CreateNumberedScreen();

        // Act
        screen.ScrollUp(1, 3, 1, Cell.Blank);

        // Assert
        screen[1, 0].Code.Should().Be((byte)'2');
        screen.GetLineAttribute(1).Should().Be(LineAttribute.DoubleHeightTop);
        screen[2, 0].Code.Should().Be((byte)'3');
        screen.GetLineAttribute(2).Should().Be(LineAttribute.DoubleHeightBottom);
        screen[3, 0].Should().Be(Cell.Blank);
        screen.GetLineAttribute(3).Should().Be(LineAttribute.SingleWidth);
        screen[4, 0].Code.Should().Be((byte)'4');
    }

    [Fact]
    public void ScrollDown_ShouldMoveRegionContentsAndClearOversizedScroll()
    {
        // Arrange
        var screen = CreateNumberedScreen();

        // Act
        screen.ScrollDown(1, 3, 1, Cell.Blank);

        // Assert
        screen[1, 0].Should().Be(Cell.Blank);
        screen[2, 0].Code.Should().Be((byte)'1');
        screen.GetLineAttribute(2).Should().Be(LineAttribute.DoubleWidth);
        screen[3, 0].Code.Should().Be((byte)'2');
        screen.GetLineAttribute(3).Should().Be(LineAttribute.DoubleHeightTop);

        // Act
        screen.ScrollDown(1, 3, 10, Cell.Blank);

        // Assert
        for (var row = 1; row <= 3; row++)
        {
            screen[row, 131].Should().Be(Cell.Blank);
            screen.GetLineAttribute(row).Should().Be(LineAttribute.SingleWidth);
        }
    }

    [Theory]
    [InlineData(2, 1, 1)]
    [InlineData(-1, 1, 1)]
    [InlineData(0, 24, 1)]
    [InlineData(0, 1, 0)]
    public void Scroll_ShouldRejectInvalidArguments(int top, int bottom, int lines)
    {
        // Arrange
        var screen = new ScreenModel();

        // Act
        Action up = () => screen.ScrollUp(top, bottom, lines, Cell.Blank);
        Action down = () => screen.ScrollDown(top, bottom, lines, Cell.Blank);

        // Assert
        up.Should().Throw<ArgumentOutOfRangeException>();
        down.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void SetColumns_ShouldRejectUnsupportedWidthAndPreserveHiddenCells()
    {
        // Arrange
        var screen = new ScreenModel();
        var value = new Cell((byte)'W', CharSet.UsAscii, CellAttributes.None);
        screen[0, 100] = value;

        // Act
        Action invalid = () => screen.SetColumns(100);

        // Assert
        invalid.Should().Throw<ArgumentOutOfRangeException>();
        screen.SetColumns(132);
        screen[0, 100].Should().Be(value);
    }

    [Fact]
    public void CopyRow_ShouldCopyAllColumnsAndAttributeAndAvoidNoOpVersionBump()
    {
        // Arrange
        var screen = new ScreenModel();
        screen[1, 131] = new Cell((byte)'C', CharSet.UsAscii, CellAttributes.None);
        screen.SetLineAttribute(1, LineAttribute.DoubleHeightBottom);

        // Act
        screen.CopyRow(1, 2);
        var version = screen.Version;
        screen.CopyRow(1, 2);
        screen.CopyRow(2, 2);

        // Assert
        screen[2, 131].Code.Should().Be((byte)'C');
        screen.GetLineAttribute(2).Should().Be(LineAttribute.DoubleHeightBottom);
        screen.Version.Should().Be(version);
    }

    [Fact]
    public void CopyTo_ShouldCopyCellsFlagsCursorAndVisibleBlinkStateIntoReusableBuffers()
    {
        // Arrange
        var screen = new ScreenModel(132);
        screen[0, 0] = new Cell((byte)'B', CharSet.UsAscii, CellAttributes.Blink);
        screen[0, 131] = new Cell((byte)'H', CharSet.UsAscii, CellAttributes.None);
        var snapshot = new ScreenSnapshot();
        var cells = snapshot.Cells;
        var attributes = snapshot.LineAttributes;
        var cursor = new CursorState(4, 5, true, CursorStyle.Underline);
        var flags = new ScreenFlags(true, true, 12);

        // Act
        screen.CopyTo(snapshot, in cursor, in flags);

        // Assert
        snapshot.Cells[131].Code.Should().Be((byte)'H');
        snapshot.Columns.Should().Be(132);
        snapshot.CursorRow.Should().Be(4);
        snapshot.CursorColumn.Should().Be(5);
        snapshot.CursorVisible.Should().BeTrue();
        snapshot.CursorStyle.Should().Be(CursorStyle.Underline);
        snapshot.ReverseScreen.Should().BeTrue();
        snapshot.SetUpActive.Should().BeTrue();
        snapshot.Brightness.Should().Be(12);
        snapshot.HasBlinkingCells.Should().BeTrue();
        ReferenceEquals(snapshot.Cells, cells).Should().BeTrue();
        ReferenceEquals(snapshot.LineAttributes, attributes).Should().BeTrue();

        var version = screen.Version;
        cursor = new CursorState(5, 6, false, CursorStyle.Block);
        // Act
        screen.CopyTo(snapshot, in cursor, in flags);

        // Assert
        snapshot.Cells[132].Should().Be(Cell.Blank);
        snapshot.CursorRow.Should().Be(5);
        snapshot.CursorVisible.Should().BeFalse();
        screen.Version.Should().Be(version);
        ReferenceEquals(snapshot.Cells, cells).Should().BeTrue();
        screen[0, 0] = Cell.Blank;
        snapshot.Cells[0].Code.Should().Be((byte)'B');
    }

    [Fact]
    public void CopyTo_ShouldIgnoreBlinkingCellsOutsideDoubleWidthVisibleHalf()
    {
        // Arrange
        var screen = new ScreenModel();
        screen.SetLineAttribute(0, LineAttribute.DoubleWidth);
        screen[0, 50] = new Cell((byte)'B', CharSet.UsAscii, CellAttributes.Blink);
        var snapshot = new ScreenSnapshot();
        var cursor = new CursorState(0, 0, false, CursorStyle.Block);
        var flags = new ScreenFlags(false, false, 0);

        // Act
        screen.CopyTo(snapshot, in cursor, in flags);

        // Assert
        snapshot.HasBlinkingCells.Should().BeFalse();
    }

    [Fact]
    public void CopyTo_ShouldIgnoreCellsBeyondVisibleColumns()
    {
        // Arrange
        var screen = new ScreenModel(80);
        screen[0, 100] = new Cell((byte)'B', CharSet.UsAscii, CellAttributes.Blink);
        var snapshot = new ScreenSnapshot();
        var cursor = new CursorState(0, 0, false, CursorStyle.Block);
        var flags = new ScreenFlags(false, false, 0);

        // Act
        screen.CopyTo(snapshot, in cursor, in flags);

        // Assert
        snapshot.HasBlinkingCells.Should().BeFalse();
    }

    [Fact]
    public void CopyTo_ShouldAllocateNoMemoryAfterWarmup()
    {
        // Arrange
        var screen = new ScreenModel();
        var snapshot = new ScreenSnapshot();
        var cursor = new CursorState(0, 0, false, CursorStyle.Block);
        var flags = new ScreenFlags(false, false, 0);
        screen.CopyTo(snapshot, in cursor, in flags);
        var before = GC.GetAllocatedBytesForCurrentThread();

        // Act
        screen.CopyTo(snapshot, in cursor, in flags);

        // Assert
        (GC.GetAllocatedBytesForCurrentThread() - before).Should().Be(0);
    }

    [Fact]
    public void ScrollUp_ShouldAllocateNoMemoryAfterWarmup()
    {
        // Arrange
        var screen = CreateNumberedScreen();
        screen.ScrollUp(0, 23, 1, Cell.Blank);
        var before = GC.GetAllocatedBytesForCurrentThread();

        // Act
        screen.ScrollUp(0, 23, 1, Cell.Blank);

        // Assert
        (GC.GetAllocatedBytesForCurrentThread() - before).Should().Be(0);
    }

    [Fact]
    public void ScrollUp_ShouldNotIncrementVersionWhenBlankRegionDoesNotChange()
    {
        // Arrange
        var screen = new ScreenModel();

        // Act
        screen.ScrollUp(0, 23, 1, Cell.Blank);
        screen.ScrollDown(0, 23, 1, Cell.Blank);

        // Assert
        screen.Version.Should().Be(0);
    }

    [Fact]
    public void ScrollUp_ShouldIgnoreNonblankRowsOutsideScrolledRegion()
    {
        // Arrange
        var screen = new ScreenModel();
        screen[23, 0] = new Cell((byte)'X', CharSet.UsAscii, CellAttributes.None);
        var version = screen.Version;

        // Act
        screen.ScrollUp(0, 1, 1, Cell.Blank);

        // Assert
        screen.Version.Should().Be(version);
        screen[23, 0].Code.Should().Be((byte)'X');
    }

    private static ScreenModel CreateNumberedScreen()
    {
        var screen = new ScreenModel(132);
        for (var row = 0; row < 4; row++)
        {
            screen.Fill(row, 0, 131, new Cell((byte)('0' + row), CharSet.UsAscii, CellAttributes.None));
            screen.SetLineAttribute(row, (LineAttribute)row);
        }
        screen.Fill(4, 0, 131, new Cell((byte)'4', CharSet.UsAscii, CellAttributes.None));
        return screen;
    }
}
