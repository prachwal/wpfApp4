using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;

namespace WpfApp4.Emu.Machines.Zx81;

/// <summary>
/// Save state of one ZX81 machine copy, in the GameBoySaveState shape: a versioned record holding
/// everything not fixed at construction (CPU, RAM — its size follows the memory profile, so the
/// length is checked by the bus on restore — keyboard matrix, NMI-tier cycle accumulator, ULA video
/// state including the NMI enable flag). The ROM is not part of the state — it is loaded from the
/// same image the machine was built from.
/// </summary>
public sealed record Zx81MachineState(
    int Version,
    long TotalCycles,
    CpuSnapshot Cpu,
    byte[] Ram,
    byte[] KeyRows,
    int NmiCycleAccumulator,
    Zx81UlaState Ula)
{
    public const int CurrentVersion = 1;

    public bool IsValid =>
        Version == CurrentVersion
        && Ram is { Length: > 0 }
        && KeyRows is { Length: Zx81Keyboard.RowCount }
        && NmiCycleAccumulator >= 0
        && Ula is not null
        && Ula.Scanline.Length == Zx81Display.Width / 8;
}
