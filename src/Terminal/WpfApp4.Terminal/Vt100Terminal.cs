using WpfApp4.Terminal.Parsing;
using WpfApp4.Terminal.Screen;
using WpfApp4.Terminal.SetUp;

namespace WpfApp4.Terminal;

/// <summary>
/// Public entry point of the VT100 library: host bytes go in with <see cref="Feed"/>, the screen comes out through
/// <see cref="CopyTo"/>, and the terminal's own replies (cursor report, device attributes) arrive on <see cref="HostOutput"/>.
/// Keys are not encoded here; see <see cref="Keyboard.VtKeyEncoder"/>.
/// </summary>
public sealed class Vt100Terminal : IEmulatorEvents
{
    private readonly ScreenModel _screen;
    private readonly VtEmulator _emulator;
    private readonly VtParser _parser;

    public Vt100Terminal(TerminalSettings? settings = null)
    {
        TerminalSettings effective = settings ?? TerminalSettings.FactoryDefaults;
        _screen = new ScreenModel(effective.Columns);
        _emulator = new VtEmulator(_screen, this, effective);
        _parser = new VtParser(_emulator);
    }

    /// <summary>Bytes the terminal sends back to the host.</summary>
    public event Action<byte[]>? HostOutput;

    public event Action? Bell;

    public int Columns => _screen.Columns;

    /// <summary>Changes on every visible change; a renderer compares it to skip unchanged frames.</summary>
    public long Version => _screen.Version;

    /// <summary>DECCKM: arrow keys send SS3 sequences (ESC O A..D) instead of CSI.</summary>
    public bool ApplicationCursorKeys => _emulator.ApplicationCursorKeys;

    /// <summary>DECKPAM: the numeric keypad sends SS3 sequences.</summary>
    public bool KeypadApplication => _emulator.KeypadApplication;

    /// <summary>LNM: Enter sends CR LF.</summary>
    public bool NewLineMode => _emulator.NewLineMode;

    public TerminalSettings Settings
    {
        get => _emulator.CurrentSettings;
        set => _emulator.ApplySettings(value);
    }

    // perf-reviewed 2026-12-03: pure delegation to VtParser.Feed; the parser allocates nothing per byte (test Feed_PlainText_AllocatesNothing, VtParserPerformanceTests). No new measurement: the facade adds one call per chunk.
    public void Feed(ReadOnlySpan<byte> data) => _parser.Feed(data);

    /// <summary>Copies the screen into <paramref name="snapshot"/>. Allocates only the settings copy, once per call.</summary>
    public void CopyTo(ScreenSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _screen.CopyTo(
            snapshot,
            new CursorState(_emulator.CursorRow, _emulator.CursorColumn, true, _emulator.CursorStyle),
            new ScreenFlags(_emulator.ReverseScreen, false, _emulator.CurrentSettings.Brightness));
    }

    /// <summary>The screen as text, one line per row, trailing spaces removed.</summary>
    public string ScreenText()
    {
        var snapshot = new ScreenSnapshot();
        CopyTo(snapshot);
        var text = new System.Text.StringBuilder(ScreenSnapshot.Rows * (snapshot.Columns + 1));
        for (var row = 0; row < ScreenSnapshot.Rows; row++)
        {
            var line = text.Length;
            for (var col = 0; col < snapshot.Columns; col++)
            {
                text.Append(VtEmulator.DisplayChar(snapshot.Cells[row * ScreenSnapshot.MaxColumns + col]));
            }

            while (text.Length > line && text[^1] == ' ')
            {
                text.Length--;
            }

            if (row < ScreenSnapshot.Rows - 1)
            {
                text.Append('\n');
            }
        }

        return text.ToString();
    }

    void IEmulatorEvents.Bell() => Bell?.Invoke();

    void IEmulatorEvents.HostOutput(ReadOnlySpan<byte> data) => HostOutput?.Invoke(data.ToArray());

    void IEmulatorEvents.ModeChanged()
    {
    }

    void IEmulatorEvents.Scrolled(int lines)
    {
    }
}
