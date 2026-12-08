using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.Machines.Macintosh;

internal sealed class MacViaClock(Via6522 via) : IDevice
{
    private long _cpuRemainder;
    public string Name => "Macintosh VIA clock divider";
    public long CpuRemainder => _cpuRemainder;
    public void RestoreRemainder(long remainder)
    {
        if (remainder is < 0 or >= 10) throw new ArgumentOutOfRangeException(nameof(remainder));
        _cpuRemainder = remainder;
    }
    public void Reset() { _cpuRemainder = 0; via.Reset(); }
    public void Advance(long cycles)
    {
        long ticks = (cycles + _cpuRemainder) / 10;
        _cpuRemainder = (cycles + _cpuRemainder) % 10;
        if (ticks > 0) via.Advance(ticks);
    }
}
