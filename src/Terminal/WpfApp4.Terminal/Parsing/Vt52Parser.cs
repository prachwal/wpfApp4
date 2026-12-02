namespace WpfApp4.Terminal.Parsing;

internal sealed class Vt52Parser
{
    private readonly IVtSink _sink;
    private State _state;
    private int _row;

    internal Vt52Parser(IVtSink sink) => _sink = sink;

    internal void Reset()
    {
        _state = State.Ground;
        _row = 0;
    }

    internal void Process(byte value)
    {
        if (value is 0x18 or 0x1A)
        {
            Reset();
            _sink.Execute(value);
            return;
        }

        if (value == 0x1B)
        {
            _state = State.Escape;
            return;
        }

        if (value is 0x00 or 0x7F) return;
        if (IsControl(value))
        {
            _sink.Execute(value);
            return;
        }

        switch (_state)
        {
            case State.Ground:
                _sink.Print(value);
                break;
            case State.Escape:
                if (value == (byte)'Y') _state = State.DirectCursorRow;
                else
                {
                    _state = State.Ground;
                    _sink.Vt52Dispatch(value);
                }
                break;
            case State.DirectCursorRow:
                _row = value - 0x1F;
                _state = State.DirectCursorColumn;
                break;
            case State.DirectCursorColumn:
                _sink.Vt52DirectCursor(_row, value - 0x1F);
                _state = State.Ground;
                break;
        }
    }

    private static bool IsControl(byte value) => value is >= 0x01 and <= 0x17 or 0x19 or >= 0x1C and <= 0x1F;

    private enum State : byte
    {
        Ground,
        Escape,
        DirectCursorRow,
        DirectCursorColumn
    }
}
