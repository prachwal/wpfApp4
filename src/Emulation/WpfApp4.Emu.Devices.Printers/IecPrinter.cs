using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Serial;

namespace WpfApp4.Emu.Devices.Printers;

/// <summary>
/// A printer or plotter on the Commodore IEC bus (device 4 for the printers, 6 for the 1520). It only listens: the bytes of each
/// channel are kept, and <see cref="Render"/> turns everything received so far into pages. Rendering the whole job again each time
/// keeps the interpreters unchanged (they work on a finished stream) and costs nothing while the program is printing.
/// </summary>
public sealed class IecPrinter : ICbmIecDevice
{
    /// <summary>Largest job kept, so that a program that prints forever cannot use all memory.</summary>
    public const int DefaultMaxBytes = 4 * 1024 * 1024;

    private readonly Lock _sync = new();
    private readonly List<Plotter1520.InputEvent> _events = [];
    private readonly List<byte> _current = [];
    private readonly int _maxBytes;
    private readonly int _mps803LineSpacing;
    private readonly Nl10CharacterMode _nl10Mode;
    private byte _secondary;
    private byte? _firstSecondary;
    private bool _openCommand;
    private int _bytes;

    public IecPrinter(int primaryAddress, PrinterKind kind, int maxBytes = DefaultMaxBytes, int mps803LineSpacing = 6, Nl10CharacterMode nl10Mode = Nl10CharacterMode.Cbm)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(primaryAddress, 4);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(primaryAddress, 30);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1);
        if (kind is PrinterKind.Centronics or PrinterKind.Rs232) throw new ArgumentException("A transport profile does not print.", nameof(kind));
        PrimaryAddress = primaryAddress;
        Kind = kind;
        _maxBytes = maxBytes;
        _mps803LineSpacing = mps803LineSpacing;
        _nl10Mode = nl10Mode;
    }

    public int PrimaryAddress { get; }

    public PrinterKind Kind { get; }

    public bool DataAvailable => false;

    /// <summary>Bytes of the job kept so far (names sent with OPEN are not data and are not counted).</summary>
    public int BytesReceived
    {
        get { lock (_sync) return _bytes; }
    }

    /// <summary>True when the job passed the limit and the rest was dropped.</summary>
    public bool Overflowed { get; private set; }

    public void OpenForHostWrite(byte secondaryAddress, bool openCommand)
    {
        lock (_sync)
        {
            Flush();
            _secondary = secondaryAddress;
            _openCommand = openCommand;
            _firstSecondary ??= secondaryAddress;
        }
    }

    public void OpenForHostRead(byte secondaryAddress, bool openCommand)
    {
    }

    public void CloseChannel()
    {
        lock (_sync) Flush();
    }

    public void CloseSecondary(byte secondaryAddress)
    {
        lock (_sync) Flush();
    }

    public void Write(byte value)
    {
        lock (_sync)
        {
            if (_openCommand) return; // the name of OPEN: a printer has no use for it
            if (_bytes >= _maxBytes)
            {
                Overflowed = true;
                return;
            }
            _current.Add(value);
            _bytes++;
        }
    }

    public bool TryRead(out byte value)
    {
        value = 0;
        return false;
    }

    /// <summary>Forgets the job, as tearing off the paper and starting again.</summary>
    public void Clear()
    {
        lock (_sync)
        {
            _events.Clear();
            _current.Clear();
            _bytes = 0;
            _firstSecondary = null;
            Overflowed = false;
        }
    }

    /// <summary>Pages of everything received so far. The caller owns the result.</summary>
    public RenderResult Render(int dpi = 150, PaperKind paper = PaperKind.A4)
    {
        List<Plotter1520.InputEvent> events;
        byte first;
        lock (_sync)
        {
            Flush();
            events = [.. _events];
            first = _firstSecondary ?? 0;
        }
        // MPS and NL-10 know only the two character sets, selected by secondary address 0 and 7.
        int secondary = Kind == PrinterKind.Commodore1520 ? first : first == 7 ? 7 : 0;
        var options = new RenderOptions(Kind, paper, Dpi: dpi, SecondaryAddress: secondary, Mps803LineSpacing: _mps803LineSpacing, Nl10Mode: _nl10Mode);
        if (Kind == PrinterKind.Commodore1520) return Plotter1520.RenderEvents(events, options);
        using var stream = new MemoryStream();
        foreach (var item in events) stream.Write(item.Data);
        stream.Position = 0;
        return PrinterInterpreter.Render(stream, options);
    }

    /// <summary>The pages of everything received so far as PNG files, for a preview or an export.</summary>
    public IReadOnlyList<PrintoutPage> RenderPages(PaperKind paper = PaperKind.A4, int dpi = 150)
    {
        using RenderResult result = Render(dpi, paper);
        return PrintoutPages.From(result, dpi);
    }

    /// <summary>Every byte received, channel by channel in the order they arrived (names sent with OPEN are not data).</summary>
    public byte[] RawData()
    {
        lock (_sync)
        {
            Flush();
            return [.. _events.SelectMany(item => item.Data)];
        }
    }

    private void Flush()
    {
        if (_current.Count == 0) return;
        if (_events.Count > 0 && _events[^1].SecondaryAddress == _secondary)
            _events[^1] = _events[^1] with { Data = [.. _events[^1].Data, .. _current] };
        else _events.Add(new Plotter1520.InputEvent(_secondary, [.. _current]));
        _current.Clear();
    }
}
