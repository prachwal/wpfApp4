using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.Machines.Macintosh;

internal sealed class MacViaClock(Via6522 via, MacintoshBus bus) : IDevice
{
    public const int CyclesPerLine = 352;
    public const int LinesPerFrame = 370;
    public const int VisibleLines = 342;
    private const int HBlankStart = 348;
    private long _cpuRemainder;
    private int _line;
    private int _lineCycle;
    public string Name => "Macintosh VIA clock divider";
    public long CpuRemainder => _cpuRemainder;
    public void RestoreRemainder(long remainder)
    {
        if (remainder is < 0 or >= 10) throw new ArgumentOutOfRangeException(nameof(remainder));
        _cpuRemainder = remainder;
    }
    public int Line => _line;
    public int LineCycle => _lineCycle;
    public void RestoreRaster(int line, int lineCycle)
    {
        if (line is < 0 or >= LinesPerFrame) throw new ArgumentOutOfRangeException(nameof(line));
        if (lineCycle is < 0 or >= CyclesPerLine) throw new ArgumentOutOfRangeException(nameof(lineCycle));
        _line = line; _lineCycle = lineCycle;
        SetPb6(lineCycle >= HBlankStart);
        via.SetCa1(line >= VisibleLines ? false : true);
        bus.UpdateInterrupt();
    }
    public void Reset()
    {
        _cpuRemainder = 0; _line = 0; _lineCycle = 0; via.Reset();
        via.SetCa1(true); SetPb6(false); bus.UpdateInterrupt();
    }
    public void Advance(long cycles)
    {
        long ticks = (cycles + _cpuRemainder) / 10;
        _cpuRemainder = (cycles + _cpuRemainder) % 10;
        if (ticks > 0) via.Advance(ticks);
        while (cycles > 0)
        {
            int untilBlank = HBlankStart - _lineCycle;
            int untilLine = CyclesPerLine - _lineCycle;
            int step = (int)Math.Min(cycles, Math.Min(untilLine, _lineCycle < HBlankStart ? untilBlank : int.MaxValue));
            _lineCycle += step; cycles -= step;
            if (_lineCycle == HBlankStart) SetPb6(true);
            if (_lineCycle == CyclesPerLine)
            {
                _lineCycle = 0;
                _line++;
                if (_line == VisibleLines) via.SetCa1(false);
                if (_line == LinesPerFrame)
                {
                    _line = 0;
                    via.SetCa1(true);
                }
                SetPb6(false);
            }
        }
        bus.UpdateInterrupt();
    }

    private void SetPb6(bool high) => via.PortBInput = high
        ? (byte)(via.PortBInput | 0x40)
        : (byte)(via.PortBInput & ~0x40);
}
