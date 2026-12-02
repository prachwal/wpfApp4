namespace WpfApp4.Terminal.Parsing;

public interface IVtSink
{
    void Print(byte code);

    void Execute(byte control);

    void EscDispatch(ReadOnlySpan<byte> intermediates, byte final);

    void CsiDispatch(ReadOnlySpan<int> parameters, ReadOnlySpan<byte> intermediates, byte final, bool privateMarker);

    bool IsVt52Mode { get; }

    void Vt52Dispatch(byte final);

    void Vt52DirectCursor(int row, int column);
}
