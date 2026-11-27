namespace WpfApp4.Emu.Chips.C64.Contracts;

/// <summary>Niezmienny snapshot poziomów źródeł IRQ/NMI i pinu NMI.</summary>
/// <param name="Version">Wersja kontraktu.</param>
/// <param name="Vic">VIC ściąga IRQ.</param>
/// <param name="Cia1">CIA1 ściąga IRQ.</param>
/// <param name="Cia2">CIA2 ściąga IRQ i NMI.</param>
/// <param name="Restore">Wciśnięty RESTORE.</param>
/// <param name="NmiPinHigh">Poziom pinu NMI (wysoki = brak żądania).</param>
/// <param name="CartridgeIrq">Kartridż ściąga wspólną linię IRQ.</param>
/// <param name="CartridgeNmi">Kartridż ściąga wspólną linię NMI.</param>
public sealed record C64InterruptLinesState(int Version, bool Vic, bool Cia1, bool Cia2, bool Restore, bool NmiPinHigh, bool CartridgeIrq = false, bool CartridgeNmi = false)
{
    /// <summary>Bieżąca wersja kontraktu.</summary>
    public const int CurrentVersion = 1;
}
