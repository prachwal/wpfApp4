namespace WpfApp4.Emu.ChipDemos.Tools;

public sealed class EventRecorder(int capacity = 512)
{
    private readonly int _capacity = capacity > 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity));
    private readonly Queue<DemoEvent> _events = new();
    public void Record(long cycle, string source, string text)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycle);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentNullException.ThrowIfNull(text);
        while (_events.Count >= _capacity) _events.Dequeue();
        _events.Enqueue(new(cycle, source, text));
    }
    public IReadOnlyList<DemoEvent> Last(int count) => _events.TakeLast(Math.Clamp(count, 0, _capacity)).ToArray();
    public IReadOnlyList<DemoEvent> All => _events.ToArray();
    public void Clear() => _events.Clear();
}
