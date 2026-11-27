// Adapted from owner project E:\emulators\vibe-emulator-002, src/Mos6502/State/CpuState.cs.
namespace WpfApp4.Emu.Cpu.Mos6502.CycleExact;

/// <summary>
/// Stan procesora. Pola publiczne i struktura (nie klasa), żeby:
/// 1) dało się manipulować rejestrami z poziomu opkodu przez <c>ref</c>,
/// 2) nie alokować w pętli wykonawczej.
/// </summary>
internal struct CpuState
{
    internal byte A;
    internal byte X;
    internal byte Y;
    internal ushort PC;
    internal ushort SP;
    internal StatusFlags P;

    internal static CpuState Reset() => new()
    {
        A = 0,
        X = 0,
        Y = 0,
        PC = 0,
        SP = 0xFD,
        P = StatusFlags.Unused | StatusFlags.InterruptDisable,
    };
}
