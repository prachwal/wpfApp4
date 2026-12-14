using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;

namespace WpfApp4.Emu.Machines.Zx80;

/// <summary>
/// Save state of one ZX80 machine copy, in the GameBoySaveState shape: a versioned record holding
/// everything not fixed at construction (CPU, 1 KB RAM, keyboard matrix, ULA video state). The ROM
/// is not part of the state — it is loaded from the same image the machine was built from.
/// </summary>
public sealed record Zx80MachineState(
    int Version,
    long TotalCycles,
    CpuSnapshot Cpu,
    byte[] Ram,
    byte[] KeyRows,
    Zx80UlaState Ula)
{
    public const int CurrentVersion = 1;

    public bool IsValid =>
        Version == CurrentVersion
        && Ram is { Length: Zx80Bus.RamSize }
        && KeyRows is { Length: Zx80Keyboard.RowCount }
        && Ula is not null
        && Ula.Scanline.Length == Zx80Display.Width / 8;
}
