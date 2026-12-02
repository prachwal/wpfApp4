using System.Text;
using WpfApp4.Terminal.Parsing;
using WpfApp4.Terminal.Screen;
using WpfApp4.Terminal.SetUp;

namespace WpfApp4.Terminal.Tests.Vectors;

internal sealed class TerminalHarness
{
    private readonly ScreenModel _screen;
    private readonly HarnessEvents _events = new();
    private readonly VtEmulator _emulator;
    private readonly VtParser _parser;

    internal TerminalHarness() : this(new ScreenModel(), TerminalSettings.FactoryDefaults)
    {
    }

    internal TerminalHarness(ScreenModel screen) : this(screen, TerminalSettings.FactoryDefaults)
    {
    }

    internal TerminalHarness(ScreenModel screen, TerminalSettings settings)
    {
        ArgumentNullException.ThrowIfNull(screen);
        _screen = screen;
        _emulator = new VtEmulator(_screen, _events, settings);
        _parser = new VtParser(_emulator);
    }

    internal int Columns => _screen.Columns;
    internal int CursorRow => _emulator.CursorRow + 1;
    internal int CursorColumn => _emulator.CursorColumn + 1;
    internal bool PendingWrap => _emulator.PendingWrap;
    internal int TopMargin => _emulator.TopMargin + 1;
    internal int BottomMargin => _emulator.BottomMargin + 1;
    internal CellAttributes CurrentAttributes => _emulator.CurrentAttributes;
    internal int BellCount => _events.BellCount;
    internal int ScrolledLines => _events.ScrolledLines;
    internal ReadOnlySpan<byte> HostOutput => _events.HostOutputBytes;
    internal bool IsAutoWrap => _emulator.AutoWrap;
    internal bool IsOriginMode => _emulator.OriginMode;
    internal bool IsNewLineMode => _emulator.NewLineMode;
    internal ReadOnlySpan<bool> TabStops => _emulator.TabStops;
    internal bool ApplicationCursorKeys => _emulator.ApplicationCursorKeys;
    internal bool AnsiMode => _emulator.AnsiMode;
    internal bool SmoothScroll => _emulator.SmoothScroll;
    internal bool ReverseScreen => _emulator.ReverseScreen;
    internal bool AutoRepeat => _emulator.AutoRepeat;
    internal bool Interlace => _emulator.Interlace;
    internal bool PrinterFormFeed => _emulator.PrinterFormFeed;
    internal bool PrinterExtent => _emulator.PrinterExtent;
    internal bool KeypadApplication => _emulator.KeypadApplication;
    internal CharSet G0 => _emulator.G0;
    internal CharSet G1 => _emulator.G1;
    internal bool IsG1Active => _emulator.IsG1Active;
    internal bool Vt52Graphics => _emulator.Vt52Graphics;
    internal bool UnsolicitedReportsEnabled => _emulator.UnsolicitedReportsEnabled;
    internal LineAttribute LineAttribute(int row) => _screen.GetLineAttribute(row - 1);

    internal void Feed(ReadOnlySpan<byte> bytes) => _parser.Feed(bytes);

    internal char CellCharacter(int row, int column)
    {
        Cell cell = _screen[row - 1, column - 1];
        return VtEmulator.MapCharacter(cell.Set, cell.Code);
    }

    internal CellAttributes CellAttributes(int row, int column) => _screen[row - 1, column - 1].Attributes;

    internal string Line(int row)
    {
        int length = _screen.Columns;
        while (length > 0 && CellCharacter(row, length) == ' ') length--;
        var text = new StringBuilder(length);
        for (int column = 1; column <= length; column++) text.Append(CellCharacter(row, column));
        return text.ToString();
    }

    private sealed class HarnessEvents : IEmulatorEvents
    {
        private readonly List<byte> _hostOutput = [];

        internal int BellCount { get; private set; }
        internal int ScrolledLines { get; private set; }
        internal byte[] HostOutputBytes => _hostOutput.ToArray();

        public void Bell() => BellCount++;
        public void HostOutput(ReadOnlySpan<byte> data) => _hostOutput.AddRange(data.ToArray());
        public void ModeChanged() { }
        public void Scrolled(int lines) => ScrolledLines += lines;
    }
}

internal static class VectorFlagExtensions
{
    internal static string ToVectorCode(this LineAttribute attribute) => attribute switch
    {
        LineAttribute.SingleWidth => "S",
        LineAttribute.DoubleWidth => "DW",
        LineAttribute.DoubleHeightTop => "DHT",
        LineAttribute.DoubleHeightBottom => "DHB",
        _ => throw new ArgumentOutOfRangeException(nameof(attribute))
    };

    internal static string ToVectorCode(this CharSet characterSet) => characterSet switch
    {
        CharSet.UsAscii => "UsAscii",
        CharSet.Uk => "Uk",
        CharSet.DecSpecialGraphics => "SG",
        _ => throw new ArgumentOutOfRangeException(nameof(characterSet))
    };

    internal static string ToVectorFlags(this CellAttributes attributes)
    {
        if (attributes == CellAttributes.None) return "-";
        var result = new StringBuilder(7);
        if ((attributes & CellAttributes.Bold) != 0) AppendFlag(result, 'B');
        if ((attributes & CellAttributes.Underline) != 0) AppendFlag(result, 'U');
        if ((attributes & CellAttributes.Blink) != 0) AppendFlag(result, 'K');
        if ((attributes & CellAttributes.Reverse) != 0) AppendFlag(result, 'R');
        return result.ToString();
    }

    private static void AppendFlag(StringBuilder result, char flag)
    {
        if (result.Length > 0) result.Append('+');
        result.Append(flag);
    }
}
