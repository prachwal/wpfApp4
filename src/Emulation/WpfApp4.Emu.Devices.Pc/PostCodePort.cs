using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Pc;

/// <summary>
/// Port diagnostyczny 80h („karta POST”): BIOS zapisuje tu kody postępu autotestu, żeby dało się zobaczyć, gdzie komputer się zatrzymał.
/// Zapis zapamiętuje kod i kilka poprzednich; odczyt portu zwraca 0xFF (wolna magistrala), jak w prawdziwym PC.
/// </summary>
public sealed class PostCodePort : IPortMapped, IPostCodeSource
{
    public const int HistoryLength = 16;
    private readonly object _gate = new();
    private readonly byte[] _history = new byte[HistoryLength];
    private int _next;
    private long _count;

    public string Name => "POST code port";

    public byte? LastCode
    {
        get
        {
            lock (_gate) return _count == 0 ? null : _history[(_next + HistoryLength - 1) % HistoryLength];
        }
    }

    public long WriteCount
    {
        get { lock (_gate) return _count; }
    }

    public IReadOnlyList<byte> Recent
    {
        get
        {
            lock (_gate)
            {
                var length = (int)Math.Min(_count, HistoryLength);
                var result = new byte[length];
                for (var i = 0; i < length; i++) result[i] = _history[(_next + HistoryLength - length + i) % HistoryLength];
                return result;
            }
        }
    }

    public byte In(ushort port) => 0xFF;

    public void Out(ushort port, byte value)
    {
        lock (_gate)
        {
            _history[_next] = value;
            _next = (_next + 1) % HistoryLength;
            _count++;
        }
    }

    /// <summary>Historia kodów POST do zapisu stanu.</summary>
    public PostCodePortState CaptureState()
    {
        lock (_gate) return new PostCodePortState((byte[])_history.Clone(), _next, _count);
    }

    /// <summary>Przywraca historię z <see cref="CaptureState"/>.</summary>
    public void RestoreState(PostCodePortState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        PcChipStateArrays.Copy(state.History, _history, nameof(state.History));
        lock (_gate)
        {
            _next = state.Next;
            _count = state.Count;
        }
    }

    public void Reset()
    {
        lock (_gate) { _next = 0; _count = 0; }
    }

    public void Advance(long cycles) { }
}
