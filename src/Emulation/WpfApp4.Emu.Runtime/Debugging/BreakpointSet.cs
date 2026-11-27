namespace WpfApp4.Emu.Runtime.Debugging;

public sealed class BreakpointSet
{
    private readonly HashSet<uint> _addresses = [];

    public void Add(uint pc) => _addresses.Add(pc);

    public bool Remove(uint pc) => _addresses.Remove(pc);

    public bool Contains(uint pc) => _addresses.Contains(pc);
}
