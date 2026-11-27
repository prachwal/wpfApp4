namespace WpfApp4.Emu.Abstractions;

/// <summary>Jedno zdarzenie wejścia klawiatury: co dotarło z hosta i czy maszyna je przyjęła.</summary>
public sealed record KeyInputEvent(long Sequence, string Source, string Input, string Stage, bool Delivered, byte[] Bytes, string? Reason);

/// <summary>Ślad wejścia klawiatury maszyny (MCP/HTTP: co fizycznie trafiło do maszyny).</summary>
public interface IKeyInputTrace
{
    IReadOnlyList<KeyInputEvent> KeyInputSince(long sequence);
}

/// <summary>Ostatnie 256 zdarzeń wejścia klawiatury; wołane tylko przy wciśnięciu klawisza, nie na każdym kroku CPU.</summary>
public sealed class KeyInputLog : IKeyInputTrace
{
    private const int Capacity = 256;
    private readonly object _gate = new();
    private readonly Queue<KeyInputEvent> _events = new(Capacity);
    private long _sequence;

    public void Add(string source, string input, string stage, bool delivered, byte[] bytes, string? reason)
    {
        lock (_gate)
        {
            _events.Enqueue(new KeyInputEvent(++_sequence, source, input, stage, delivered, bytes, reason));
            if (_events.Count > Capacity) _events.Dequeue();
        }
    }

    public IReadOnlyList<KeyInputEvent> KeyInputSince(long sequence)
    {
        lock (_gate) return _events.Where(item => item.Sequence > sequence).ToList();
    }
}
