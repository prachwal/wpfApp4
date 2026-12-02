namespace WpfApp4.Terminal.Parsing;

// perf-reviewed 2026-12-02: parser state is in fields and fixed arrays, no allocation per byte (test: Feed_ShouldAllocateNothing_*). Mixed screen traffic through VtParser + VtEmulator: 10.90 MiB/s, 0 bytes allocated (Release, best of 5, VtParserPerformanceTests). Per-byte IsVt52Mode call kept: the mode can switch mid-buffer (ESC <), so it cannot be hoisted out of the loop.
public sealed class VtParser
{
    private const int MaxParameters = 16;
    private const int MaxIntermediates = 16;

    private static ReadOnlySpan<byte> OverflowIntermediate => [0x2F, 0x2F];

    private readonly IVtSink _sink;
    private readonly Vt52Parser _vt52Parser;
    private readonly int[] _parameters = new int[MaxParameters];
    private readonly byte[] _intermediates = new byte[MaxIntermediates];

    private ParserState _state;
    private int _parameterCount;
    private int _currentParameter;
    private int _intermediateCount;
    private byte _marker;
    private bool _hasCurrentParameter;
    private bool _hasParameterSyntax;
    private bool _intermediatesOverflowed;

    public VtParser(IVtSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        _sink = sink;
        _vt52Parser = new Vt52Parser(sink);
    }

    internal ParserState State => _state;

    public void Feed(ReadOnlySpan<byte> data)
    {
        foreach (byte value in data)
        {
            byte masked = (byte)(value & 0x7F);
            if (_sink.IsVt52Mode) _vt52Parser.Process(masked);
            else Process(masked);
        }
    }

    public void Reset()
    {
        _state = ParserState.Ground;
        ClearSequence();
        _vt52Parser.Reset();
    }

    private void Process(byte value)
    {
        if (value is 0x18 or 0x1A)
        {
            _state = ParserState.Ground;
            ClearSequence();
            _sink.Execute(value);
            return;
        }

        if (value == 0x1B)
        {
            ClearSequence();
            _state = ParserState.Escape;
            return;
        }

        if (value is 0x00 or 0x7F)
        {
            return;
        }

        if (IsControl(value))
        {
            _sink.Execute(value);
            return;
        }

        switch (_state)
        {
            case ParserState.Ground:
                if (value is >= 0x20 and <= 0x7E)
                {
                    _sink.Print(value);
                }
                break;

            case ParserState.Escape:
                ProcessEscape(value);
                break;

            case ParserState.EscapeIntermediate:
                if (value is >= 0x20 and <= 0x2F)
                {
                    CollectIntermediate(value);
                }
                else if (value is >= 0x30 and <= 0x7E)
                {
                    DispatchEscape(value);
                }
                break;

            case ParserState.CsiEntry:
                ProcessCsiEntry(value);
                break;

            case ParserState.CsiParameter:
                ProcessCsiParameter(value);
                break;

            case ParserState.CsiIntermediate:
                ProcessCsiIntermediate(value);
                break;

            case ParserState.CsiIgnore:
                if (value is >= 0x40 and <= 0x7E)
                {
                    _state = ParserState.Ground;
                    ClearSequence();
                }
                break;
        }
    }

    private void ProcessEscape(byte value)
    {
        if (value is >= 0x20 and <= 0x2F)
        {
            CollectIntermediate(value);
            _state = ParserState.EscapeIntermediate;
        }
        else if (value == 0x5B)
        {
            ClearSequence();
            _state = ParserState.CsiEntry;
        }
        else if (value is >= 0x30 and <= 0x7E)
        {
            DispatchEscape(value);
        }
    }

    private void ProcessCsiEntry(byte value)
    {
        if (value is >= 0x20 and <= 0x2F)
        {
            CollectIntermediate(value);
            _state = ParserState.CsiIntermediate;
        }
        else if (value is >= 0x30 and <= 0x39)
        {
            AddDigit(value);
            _state = ParserState.CsiParameter;
        }
        else if (value == 0x3B)
        {
            AddParameterSeparator();
            _state = ParserState.CsiParameter;
        }
        else if (value == 0x3A)
        {
            _state = ParserState.CsiIgnore;
        }
        else if (value is >= 0x3C and <= 0x3F)
        {
            _marker = value;
            _state = ParserState.CsiParameter;
        }
        else if (value is >= 0x40 and <= 0x7E)
        {
            DispatchCsi(value);
        }
    }

    private void ProcessCsiParameter(byte value)
    {
        if (value is >= 0x30 and <= 0x39)
        {
            AddDigit(value);
        }
        else if (value == 0x3B)
        {
            AddParameterSeparator();
        }
        else if (value is 0x3A or >= 0x3C and <= 0x3F)
        {
            _state = ParserState.CsiIgnore;
        }
        else if (value is >= 0x20 and <= 0x2F)
        {
            CollectIntermediate(value);
            _state = ParserState.CsiIntermediate;
        }
        else if (value is >= 0x40 and <= 0x7E)
        {
            DispatchCsi(value);
        }
    }

    private void ProcessCsiIntermediate(byte value)
    {
        if (value is >= 0x20 and <= 0x2F)
        {
            CollectIntermediate(value);
        }
        else if (value is >= 0x30 and <= 0x3F)
        {
            _state = ParserState.CsiIgnore;
        }
        else if (value is >= 0x40 and <= 0x7E)
        {
            _state = ParserState.Ground;
            ClearSequence();
        }
    }

    private void AddDigit(byte value)
    {
        _hasParameterSyntax = true;
        if (_parameterCount >= MaxParameters)
        {
            return;
        }

        int digit = value - 0x30;
        _currentParameter = Math.Min((_currentParameter * 10) + digit, 65535);
        _hasCurrentParameter = true;
    }

    private void AddParameterSeparator()
    {
        _hasParameterSyntax = true;
        if (_parameterCount < MaxParameters)
        {
            _parameters[_parameterCount++] = _hasCurrentParameter ? _currentParameter : -1;
        }

        _currentParameter = 0;
        _hasCurrentParameter = false;
    }

    private void CollectIntermediate(byte value)
    {
        if (_intermediateCount < MaxIntermediates)
        {
            _intermediates[_intermediateCount++] = value;
        }
        else
        {
            _intermediatesOverflowed = true;
        }
    }

    private void DispatchEscape(byte final)
    {
        _state = ParserState.Ground;
        ReadOnlySpan<byte> intermediates = _intermediatesOverflowed
            ? OverflowIntermediate
            : _intermediates.AsSpan(0, _intermediateCount);
        _sink.EscDispatch(intermediates, final);
        ClearSequence();
    }

    private void DispatchCsi(byte final)
    {
        _state = ParserState.Ground;
        if (_intermediateCount == 0 && !_intermediatesOverflowed && _marker is not (0x3C or 0x3D or 0x3E))
        {
            int count = _parameterCount;
            if (_hasParameterSyntax && count < MaxParameters)
            {
                _parameters[count++] = _hasCurrentParameter ? _currentParameter : -1;
            }

            _sink.CsiDispatch(_parameters.AsSpan(0, count), ReadOnlySpan<byte>.Empty, final, _marker == 0x3F);
        }

        ClearSequence();
    }

    private void ClearSequence()
    {
        _parameterCount = 0;
        _currentParameter = 0;
        _intermediateCount = 0;
        _marker = 0;
        _hasCurrentParameter = false;
        _hasParameterSyntax = false;
        _intermediatesOverflowed = false;
    }

    private static bool IsControl(byte value)
    {
        return value is >= 0x01 and <= 0x17 or 0x19 or >= 0x1C and <= 0x1F;
    }

    internal enum ParserState : byte
    {
        Ground,
        Escape,
        EscapeIntermediate,
        CsiEntry,
        CsiParameter,
        CsiIntermediate,
        CsiIgnore
    }
}
