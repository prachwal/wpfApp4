namespace WpfApp4.Emu.Abstractions.Debugging;

public sealed class TrapTable
{
    private readonly Dictionary<uint, TrapHandler> _handlers = [];

    public int Count => _handlers.Count;

    public void Add(uint pc, TrapHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _handlers.Add(pc, handler);
    }

    public bool Remove(uint pc) => _handlers.Remove(pc);

    public bool TryGet(uint pc, out TrapHandler? handler) => _handlers.TryGetValue(pc, out handler);
}
