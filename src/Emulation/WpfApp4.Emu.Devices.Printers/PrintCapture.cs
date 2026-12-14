using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Printers;

public sealed record PrintCaptureState(byte[] Bytes, int MaxBytes, bool Overflowed);

/// <summary>Thread-safe bounded capture of bytes sent to a printer.</summary>
public sealed class PrintCapture
{
    public const int DefaultMaxBytes = 4 * 1024 * 1024;

    private readonly Lock _sync = new();
    private readonly List<byte> _bytes = [];
    private int _maxBytes;
    private bool _overflowed;

    public PrintCapture(int maxBytes = DefaultMaxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1);
        _maxBytes = maxBytes;
    }

    public int MaxBytes
    {
        get { lock (_sync) return _maxBytes; }
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            lock (_sync) _maxBytes = value;
        }
    }

    public int Count { get { lock (_sync) return _bytes.Count; } }

    public bool Overflowed { get { lock (_sync) return _overflowed; } }

    public event Action? Changed;

    public PrintCaptureState CaptureState()
    {
        lock (_sync) return new PrintCaptureState([.. _bytes], _maxBytes, _overflowed);
    }

    public void RestoreState(PrintCaptureState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.MaxBytes < 1 || state.Bytes.Length > state.MaxBytes)
            throw new InvalidDataException("Stan przechwytywania drukarki ma nieprawidłowy limit lub rozmiar.");
        lock (_sync)
        {
            _maxBytes = state.MaxBytes;
            _bytes.Clear();
            _bytes.AddRange(state.Bytes);
            _overflowed = state.Overflowed;
        }
        Changed?.Invoke();
    }

    public bool Add(byte value)
    {
        bool accepted = false;
        bool changed;
        lock (_sync)
        {
            if (_bytes.Count >= _maxBytes)
            {
                changed = !_overflowed;
                _overflowed = true;
            }
            else
            {
                _bytes.Add(value);
                accepted = true;
                changed = true;
            }
        }
        if (changed) Changed?.Invoke();
        return accepted;
    }

    public void Add(ReadOnlySpan<byte> values)
    {
        bool changed;
        lock (_sync)
        {
            int count = Math.Min(values.Length, _maxBytes - _bytes.Count);
            for (int i = 0; i < count; i++) _bytes.Add(values[i]);
            changed = count > 0 || count < values.Length && !_overflowed;
            if (count < values.Length) _overflowed = true;
        }
        if (changed) Changed?.Invoke();
    }

    public byte[] ToArray()
    {
        lock (_sync) return [.. _bytes];
    }

    public IReadOnlyList<PrintoutPage> RenderPages(PrinterProfile profile, int dpi = 150, IPrintInputFilter? filter = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        byte[] bytes = ToArray();
        if (filter is not null) bytes = filter.Process(bytes);
        using var stream = new MemoryStream(bytes, writable: false);
        using RenderResult result = PrinterInterpreter.Render(stream,
            new RenderOptions(profile.Kind, profile.Paper, Dpi: dpi));
        return PrintoutPages.From(result, dpi);
    }

    public void Clear()
    {
        bool changed;
        lock (_sync)
        {
            changed = _bytes.Count > 0 || _overflowed;
            _bytes.Clear();
            _overflowed = false;
        }
        if (changed) Changed?.Invoke();
    }
}
