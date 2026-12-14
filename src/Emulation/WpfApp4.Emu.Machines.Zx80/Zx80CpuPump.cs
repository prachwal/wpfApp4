using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Zx80;

/// <summary>
/// CPU core handed to the generic <see cref="Machine"/> runner: a Z80 core wrapped with the
/// HALT-only interrupt pump. The line is asserted while the CPU sits in HALT and released on the
/// step that leaves it — the ROM's display routine ends every line with a real HALT (0x76), so
/// each line costs exactly one pumped interrupt, in rhythm with the ROM's own row counter.
/// </summary>
internal sealed class Zx80CpuPump : ICpuCore
{
    /// <summary>The vector the IM 1 interrupt reads on the data bus (ignored by IM 1 itself).</summary>
    private const byte HaltInterruptVector = 0xFF;

    private readonly CpuZ80 _cpu;
    private readonly Zx80Ula _ula;

    public Zx80CpuPump(CpuZ80 cpu, Zx80Ula ula)
    {
        _cpu = cpu;
        _ula = ula;
    }

    public string Name => _cpu.Name;

    public long TotalCycles => _cpu.TotalCycles;

    public bool Halted => _cpu.Halted;

    public uint ProgramCounter => _cpu.ProgramCounter;

    public void Reset() => _cpu.Reset();

    public CpuStepResult Step()
    {
        if (!_cpu.Halted)
        {
            return _cpu.Step();
        }

        // Sample the ROM's row counter before the step: the pump's own interrupt may run the ROM's
        // ISR inside this very step and advance B mid-step (see Zx80Ula.FlushScanline).
        byte rowBefore = (byte)_cpu.Registers[2].Value;
        _cpu.RaiseInterrupt(HaltInterruptVector);
        CpuStepResult result = _cpu.Step();
        if (!_cpu.Halted)
        {
            // The core treats the IRQ line as a level (it never clears it itself), so the pump is
            // the line's owner: assert while halted, release once the step left HALT — the
            // one-interrupt-per-line edge the ROM's own video loop is synchronised to.
            _cpu.SetIrq(false);
            _ula.FlushScanline(rowBefore);
        }

        return result;
    }

    public CpuSnapshot Capture() => _cpu.Capture();

    public void Restore(CpuSnapshot snapshot) => _cpu.Restore(snapshot);
}
