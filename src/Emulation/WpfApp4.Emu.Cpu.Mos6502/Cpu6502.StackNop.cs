// Pochodzi z: E:\emulators\test-vibe-app-06\Emulator\Emulator.CPU6502\Cpu6502.StackNop.cs
// Port z projektu właściciela; adapter do kontraktów WpfApp.Emu dodany osobno.
namespace WpfApp4.Emu.Cpu.Mos6502;

/// <summary>
/// Reprezentacja procesora MOS 6502.
/// </summary>
public partial class Cpu6502Engine
{
    #region Instrukcje stosowe (PHA, PHP, PLA, PLP)

    /// <summary>
    /// Pha - Push Accumulator.
    /// Opcode: 0x48, Tryb: Implied, Cykle: 3
    /// </summary>
    private void Pha()
    {
        Push(_a);
    }

    /// <summary>
    /// Php - Push Processor Status.
    /// Opcode: 0x08, Tryb: Implied, Cykle: 3
    /// Pushes P with B=1 and bit5=1 (NMOS behavior).
    /// </summary>
    private void Php()
    {
        // PHP pushes P with B=1 and bit5=1
        byte pWithFlags = (byte)(_p | 0x30); // B=1 (bit4), bit5=1
        Push(pWithFlags);
    }

    /// <summary>
    /// Pla - Pull Accumulator.
    /// Opcode: 0x68, Tryb: Implied, Cykle: 4
    /// </summary>
    private void Pla()
    {
        _a = Pop();
        SetNZ(_a);
    }

    /// <summary>
    /// Plp - Pull Processor Status.
    /// Opcode: 0x28, Tryb: Implied, Cykle: 4
    /// </summary>
    private void Plp()
    {
        _p = (byte)((Pop() & ~FlagB) | FlagU);
    }

    #endregion

    #region Instrukcja NOP

    /// <summary>
    /// Nop - No Operation.
    /// Opcode: 0xEA, Tryb: Implied, Cykle: 2
    /// </summary>
    private static void Nop()
    {
        // No operation - just waste cycles
    }

    #endregion
}
