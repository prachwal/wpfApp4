namespace WpfApp4.Emu.Machines.Console68000;

/// <summary>Host-facing queue and output event for the console MMIO registers.</summary>
public sealed class Console68000Console
{
    private Console68000Bus? _bus;
    public event Action<byte>? OutputByte;
    public bool HasInput => _bus?.InputAvailable == true;
    internal void Attach(Console68000Bus bus) => _bus = bus;
    internal void WriteOutput(byte value) => OutputByte?.Invoke(value);
    public bool TryEnqueueInput(byte value)
    {
        if (_bus is null) return false;
        _bus.EnqueueInput(value);
        return true;
    }
}
