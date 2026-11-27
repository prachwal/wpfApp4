using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.Mos6502;

public readonly record struct BusCycle(uint Address, byte Value, bool IsWrite);

public interface ICycleSteppedCpu : ICpuCore
{
    BusCycle Tick();

    bool InstructionBoundary { get; }

    bool Rdy { get; set; }
}
