using System.Text;
using WpfApp4.Terminal.Parsing;

namespace WpfApp4.Terminal.Tests.Parsing;

public sealed class VtParserTests
{
    [Fact]
    public void Feed_ShouldDispatchGroundEscapeAndCsi_WhenInputIsWellFormed()
    {
        // Arrange
        var sink = new RecordingSink();
        var parser = new VtParser(sink);

        // Act
        parser.Feed("A\u001b7\u001b#8\u001b[1;2H"u8);

        // Assert
        sink.Events.Should().Equal("P:65", "E:ESC:7", "E:ESC:#8", "E:CSI:H:[1,2]:False");
    }

    [Fact]
    public void Feed_ShouldPreserveMissingParametersAndSaturate_WhenParsingCsi()
    {
        // Arrange
        var sink = new RecordingSink();
        var parser = new VtParser(sink);

        // Act
        parser.Feed("\u001b[;5;m\u001b[999999;0m\u001b[1;2;3;4;5;6;7;8;9;10;11;12;13;14;15;16;17;18m"u8);

        // Assert
        sink.Events.Should().Equal(
            "E:CSI:m:[-1,5,-1]:False",
            "E:CSI:m:[65535,0]:False",
            "E:CSI:m:[1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16]:False");
    }

    [Fact]
    public void Feed_ShouldDispatchOnlyQuestionPrivateMarker_WhenCsiMarkersAreUsed()
    {
        // Arrange
        var sink = new RecordingSink();
        var parser = new VtParser(sink);

        // Act
        parser.Feed("\u001b[?1h\u001b[<1h\u001b[=2h\u001b[>3h\u001b[1<2h\u001b[1 q"u8);

        // Assert
        sink.Events.Should().Equal("E:CSI:h:[1]:True");
    }

    [Fact]
    public void Feed_ShouldExecuteControlsAndCancelSequences_WhenControlsOccurInsideCsi()
    {
        // Arrange
        var sink = new RecordingSink();
        var parser = new VtParser(sink);

        // Act
        parser.Feed("\u001b[1\u0007;2h\u001b[3\u0018A\u001b[4\u001aB"u8);

        // Assert
        sink.Events.Should().Equal("C:7", "E:CSI:h:[1,2]:False", "C:24", "P:65", "C:26", "P:66");
    }

    [Fact]
    public void Feed_ShouldPrintEscapeStringContents_WhenEscapeIntroducerIsUnknown()
    {
        // Arrange
        var sink = new RecordingSink();
        var parser = new VtParser(sink);

        // Act
        parser.Feed("\u001b]0;title\u0007"u8);

        // Assert
        sink.Events.Should().Equal("E:ESC:]", "P:48", "P:59", "P:116", "P:105", "P:116", "P:108", "P:101", "C:7");
    }

    [Fact]
    public void Feed_ShouldNotDispatchTruncatedKnownEscSequence_WhenIntermediatesOverflow()
    {
        // Arrange
        var sink = new RecordingSink();
        var parser = new VtParser(sink);
        byte[] input = [0x1B, 0x23, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, (byte)'8'];

        // Act
        parser.Feed(input);

        // Assert
        sink.Events.Should().ContainSingle().Which.Should().Be("E:ESC://8");
    }

    [Fact]
    public void Feed_ShouldIgnoreCsiWithIntermediates_WhenFinalArrives()
    {
        // Arrange
        var sink = new RecordingSink();
        var parser = new VtParser(sink);

        // Act
        parser.Feed("\u001b[1 qA\u001b[1"u8);
        parser.Feed(" qB"u8);

        // Assert
        sink.Events.Should().Equal("P:65", "P:66");
    }

    [Fact]
    public void Feed_ShouldProduceSameEvents_WhenSequenceIsSplitAtEveryPosition()
    {
        // Arrange
        byte[] input = Encoding.ASCII.GetBytes("A\u001b#8\u001b[?7;65535h\u001b[;m\u001b]0;title\u0007\u001b[1 qZ");
        var baselineSink = new RecordingSink();
        new VtParser(baselineSink).Feed(input);

        // Act / Assert
        for (int split = 0; split <= input.Length; split++)
        {
            var sink = new RecordingSink();
            var parser = new VtParser(sink);
            parser.Feed(input.AsSpan(0, split));
            parser.Feed(input.AsSpan(split));
            sink.Events.Should().Equal(baselineSink.Events, $"split at {split}");
        }
    }

    [Fact]
    public void Reset_ShouldReturnParserToGround_WhenSequenceIsPartial()
    {
        // Arrange
        var sink = new RecordingSink();
        var parser = new VtParser(sink);
        parser.Feed("\u001b[12;"u8);

        // Act
        parser.Reset();
        parser.Feed("A"u8);

        // Assert
        sink.Events.Should().Equal("P:65");
    }

    [Fact]
    public void Feed_ShouldHandleEveryByteInEveryAnsiState_WhenInputIsArbitrary()
    {
        // Arrange
        (ReadOnlyMemory<byte> Prefix, AnsiState State)[] states =
        [
            (ReadOnlyMemory<byte>.Empty, AnsiState.Ground),
            (new byte[] { 0x1B }, AnsiState.Escape),
            (new byte[] { 0x1B, 0x23 }, AnsiState.EscapeIntermediate),
            (new byte[] { 0x1B, 0x5B }, AnsiState.CsiEntry),
            (new byte[] { 0x1B, 0x5B, 0x31 }, AnsiState.CsiParameter),
            (new byte[] { 0x1B, 0x5B, 0x31, 0x20 }, AnsiState.CsiIntermediate),
            (new byte[] { 0x1B, 0x5B, 0x3A }, AnsiState.CsiIgnore)
        ];

        // Act / Assert
        foreach ((ReadOnlyMemory<byte> prefix, AnsiState state) in states)
        {
            for (int value = 0; value < 128; value++)
            {
                var sink = new RecordingSink();
                var parser = new VtParser(sink);
                parser.Feed(prefix.Span);
                parser.Feed([(byte)value]);
                sink.Events.Should().Equal(ExpectedEvents(state, (byte)value), $"state {state}, byte 0x{value:X2}");
                parser.State.Should().Be(ExpectedState(state, (byte)value), $"state {state}, byte 0x{value:X2}");
            }
        }
    }

    [Fact]
    public void Feed_ShouldMaskHighBitBeforeStateProcessing_WhenInputContainsHighBitBytes()
    {
        // Arrange
        var sink = new RecordingSink();
        var parser = new VtParser(sink);

        // Act
        parser.Feed([0xC1, 0x9B, (byte)'7']);

        // Assert
        sink.Events.Should().Equal("P:65", "E:ESC:7");
    }

    [Fact]
    public void Feed_ShouldNotThrow_WhenDeterministicFuzzInputIsUsed()
    {
        // Arrange
        var random = new Random(0x4A04);
        byte[] input = new byte[100_000];
        random.NextBytes(input);
        var parser = new VtParser(new RecordingSink());

        // Act
        Action feed = () => parser.Feed(input);

        // Assert
        feed.Should().NotThrow();
    }

    [Fact]
    public void Feed_ShouldAllocateNothing_WhenProcessingOneMegabyteOfGroundText()
    {
        // Arrange
        byte[] input = new byte[1_000_000];
        Array.Fill(input, (byte)'A');
        var sink = new CountingSink();
        var parser = new VtParser(sink);
        parser.Feed(input);
        long before = GC.GetAllocatedBytesForCurrentThread();

        // Act
        parser.Feed(input);
        long after = GC.GetAllocatedBytesForCurrentThread();

        // Assert
        sink.Printed.Should().Be(input.Length * 2);
        after.Should().Be(before);
    }

    [Fact]
    public void Feed_ShouldAllocateNothing_WhenProcessingMixedSequencesAndIntermediateOverflow()
    {
        // Arrange
        byte[] input =
        [
            0x1B, 0x5B, (byte)'1', 0x3B, (byte)'2', (byte)'H',
            0x1B, 0x23, (byte)'8',
            0x1B, 0x23, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, 0x20, (byte)'8',
            0x1B, 0x5B, (byte)'1', 0x20, (byte)'q',
            (byte)'A'
        ];
        var parser = new VtParser(new CountingSink());
        parser.Feed(input);
        long before = GC.GetAllocatedBytesForCurrentThread();

        // Act
        parser.Feed(input);

        // Assert
        GC.GetAllocatedBytesForCurrentThread().Should().Be(before);
    }

    internal sealed class RecordingSink : IVtSink
    {
        public List<string> Events { get; } = [];

        public bool IsVt52Mode => false;

        public void Print(byte code) => Events.Add($"P:{code}");

        public void Execute(byte control) => Events.Add($"C:{control}");

        public void EscDispatch(ReadOnlySpan<byte> intermediates, byte final) =>
            Events.Add($"E:ESC:{Encoding.ASCII.GetString(intermediates)}{(char)final}");

        public void CsiDispatch(ReadOnlySpan<int> parameters, ReadOnlySpan<byte> intermediates, byte final, bool privateMarker) =>
            Events.Add($"E:CSI:{(char)final}:[{string.Join(",", parameters.ToArray())}]:{privateMarker}");

        public void Vt52Dispatch(byte final) => Events.Add($"V52:{final}");

        public void Vt52DirectCursor(int row, int column) => Events.Add($"V52Y:{row}:{column}");
    }

    private static string[] ExpectedEvents(AnsiState state, byte value)
    {
        if (value is 0x18 or 0x1A || value is >= 0x01 and <= 0x17 or 0x19 or >= 0x1C and <= 0x1F)
        {
            return [$"C:{value}"];
        }

        if (value is 0x00 or 0x1B or 0x7F)
        {
            return [];
        }

        return state switch
        {
            AnsiState.Ground when value is >= 0x20 and <= 0x7E => [$"P:{value}"],
            AnsiState.Escape when value is >= 0x30 and <= 0x7E && value != 0x5B => [$"E:ESC:{(char)value}"],
            AnsiState.EscapeIntermediate when value is >= 0x30 and <= 0x7E => [$"E:ESC:#{(char)value}"],
            AnsiState.CsiEntry when value is >= 0x40 and <= 0x7E => [$"E:CSI:{(char)value}:[]:False"],
            AnsiState.CsiParameter when value is >= 0x40 and <= 0x7E => [$"E:CSI:{(char)value}:[1]:False"],
            _ => []
        };
    }

    private static VtParser.ParserState ExpectedState(AnsiState state, byte value)
    {
        if (value is 0x18 or 0x1A)
        {
            return VtParser.ParserState.Ground;
        }

        if (value == 0x1B)
        {
            return VtParser.ParserState.Escape;
        }

        if (value is 0x00 or 0x7F || value is >= 0x01 and <= 0x17 or 0x19 or >= 0x1C and <= 0x1F)
        {
            return (VtParser.ParserState)state;
        }

        return state switch
        {
            AnsiState.Ground => VtParser.ParserState.Ground,
            AnsiState.Escape when value is >= 0x20 and <= 0x2F => VtParser.ParserState.EscapeIntermediate,
            AnsiState.Escape when value == 0x5B => VtParser.ParserState.CsiEntry,
            AnsiState.Escape => VtParser.ParserState.Ground,
            AnsiState.EscapeIntermediate when value is >= 0x20 and <= 0x2F => VtParser.ParserState.EscapeIntermediate,
            AnsiState.EscapeIntermediate => VtParser.ParserState.Ground,
            AnsiState.CsiEntry when value is >= 0x20 and <= 0x2F => VtParser.ParserState.CsiIntermediate,
            AnsiState.CsiEntry when value is >= 0x30 and <= 0x39 || value == 0x3B => VtParser.ParserState.CsiParameter,
            AnsiState.CsiEntry when value is >= 0x3C and <= 0x3F => VtParser.ParserState.CsiParameter,
            AnsiState.CsiEntry when value == 0x3A => VtParser.ParserState.CsiIgnore,
            AnsiState.CsiEntry => VtParser.ParserState.Ground,
            AnsiState.CsiParameter when value is >= 0x30 and <= 0x39 || value == 0x3B => VtParser.ParserState.CsiParameter,
            AnsiState.CsiParameter when value == 0x3A || value is >= 0x3C and <= 0x3F => VtParser.ParserState.CsiIgnore,
            AnsiState.CsiParameter when value is >= 0x20 and <= 0x2F => VtParser.ParserState.CsiIntermediate,
            AnsiState.CsiParameter => VtParser.ParserState.Ground,
            AnsiState.CsiIntermediate when value is >= 0x20 and <= 0x2F => VtParser.ParserState.CsiIntermediate,
            AnsiState.CsiIntermediate when value is >= 0x30 and <= 0x3F => VtParser.ParserState.CsiIgnore,
            AnsiState.CsiIntermediate => VtParser.ParserState.Ground,
            AnsiState.CsiIgnore when value is >= 0x20 and <= 0x3F => VtParser.ParserState.CsiIgnore,
            AnsiState.CsiIgnore => VtParser.ParserState.Ground,
            _ => throw new InvalidOperationException("Unexpected oracle state.")
        };
    }

    private enum AnsiState
    {
        Ground,
        Escape,
        EscapeIntermediate,
        CsiEntry,
        CsiParameter,
        CsiIntermediate,
        CsiIgnore
    }

    private sealed class CountingSink : IVtSink
    {
        public int Printed { get; private set; }

        public bool IsVt52Mode => false;

        public void Print(byte code) => Printed++;

        public void Execute(byte control) { }

        public void EscDispatch(ReadOnlySpan<byte> intermediates, byte final) { }

        public void CsiDispatch(ReadOnlySpan<int> parameters, ReadOnlySpan<byte> intermediates, byte final, bool privateMarker) { }

        public void Vt52Dispatch(byte final) { }

        public void Vt52DirectCursor(int row, int column) { }
    }
}
