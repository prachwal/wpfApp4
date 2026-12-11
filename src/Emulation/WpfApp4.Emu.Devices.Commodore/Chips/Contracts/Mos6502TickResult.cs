namespace WpfApp4.Emu.Chips.C64.Contracts;

/// <summary>Wynik sterowanego przez hosta taktu CPU (z Emulator.Core/Cpu/Mos6502/Cpu6502.BusControl.cs).</summary>
public enum Mos6502TickResult
{
    Advanced,
    ReadHeld,
    BusDenied,
    WriteConflict,
    UnsupportedPinCombination,
    Halted
}
